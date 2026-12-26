#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using MimeKit;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Wino.Core.Domain.Models.Security;

namespace Wino.Services.Security.OpenPgp;

/// <summary>
/// A public key ring reduced to what its primary key signed. BouncyCastle parses names and subkeys without checking
/// who added them, so anyone could append their own encryption subkey or address to another person's key.
/// </summary>
internal sealed class OpenPgpCertificate
{
    private const int FlagSign = 0x02;
    private const int FlagEncrypt = 0x04 | 0x08;

    private readonly List<Subkey> _keys = [];

    private OpenPgpCertificate(PgpPublicKeyRing ring)
    {
        Ring = ring;
        Primary = ring.GetPublicKey();
        Fingerprint = Convert.ToHexString(Primary.GetFingerprint());
    }

    public PgpPublicKeyRing Ring { get; }
    public PgpPublicKey Primary { get; }
    public string Fingerprint { get; }
    public IReadOnlyList<string> UserIds { get; private set; } = [];
    public bool IsRevoked { get; private set; }
    public DateTime? ExpiresUtc { get; private set; }

    private sealed record Subkey(PgpPublicKey Key, bool CanSign, bool CanEncrypt, DateTime? ExpiresUtc, bool IsRevoked);

    /// <summary>Null when no name of the key has a valid signature of the key itself.</summary>
    public static OpenPgpCertificate? Create(PgpPublicKeyRing ring)
    {
        var certificate = new OpenPgpCertificate(ring);
        return certificate.Read() ? certificate : null;
    }

    public bool Contains(long keyId) => _keys.Any(key => key.Key.KeyId == keyId);

    public PgpPublicKey? GetVerificationKey(long keyId)
        => _keys.FirstOrDefault(key => key.Key.KeyId == keyId && key.CanSign)?.Key;

    /// <summary>Whether the key was good for a signature made at the given time.</summary>
    public bool WasValidAt(long keyId, DateTime signedUtc)
    {
        var key = _keys.FirstOrDefault(item => item.Key.KeyId == keyId);

        return key is { IsRevoked: false } && !IsRevoked
            && signedUtc >= key.Key.CreationTime.ToUniversalTime()
            && !IsPast(ExpiresUtc, signedUtc) && !IsPast(key.ExpiresUtc, signedUtc);
    }

    public PgpPublicKey? GetEncryptionKey()
        => Usable(static key => key.CanEncrypt && key.Key.IsEncryptionKey).FirstOrDefault();

    public PgpSecretKey? GetSigningKey(PgpSecretKeyRing secretRing)
        => Usable(static key => key.CanSign)
            .Select(key => secretRing.GetSecretKey(key.KeyId))
            .FirstOrDefault(static key => key is { IsPrivateKeyEmpty: false, IsSigningKey: true });

    public OpenPgpKeyInfo ToInfo(PgpSecretKeyRing? secretRing) => new(
        Fingerprint,
        UserIds,
        UserIds.Select(GetAddress).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
        Primary.CreationTime.ToUniversalTime(),
        ExpiresUtc,
        IsRevoked,
        secretRing is not null,
        secretRing is not null && GetSigningKey(secretRing) is not null,
        GetEncryptionKey() is not null);

    // A subkey made for one purpose is preferred over the primary key, and a newer one over an older one.
    private IEnumerable<PgpPublicKey> Usable(Func<Subkey, bool> filter)
        => IsRevoked || IsPast(ExpiresUtc, DateTime.UtcNow)
            ? []
            : _keys.Where(key => !key.IsRevoked && !IsPast(key.ExpiresUtc, DateTime.UtcNow) && filter(key))
                .OrderBy(static key => key.Key.IsMasterKey)
                .ThenByDescending(static key => key.Key.CreationTime)
                .Select(static key => key.Key);

    private bool Read()
    {
        IsRevoked = Primary.GetSignaturesOfType(PgpSignature.KeyRevocation).Any(signature => Certifies(signature, item => item.VerifyCertification(Primary)));

        var names = new List<(string Id, PgpSignature Signature)>();

        foreach (var rawId in Primary.GetRawUserIds())
        {
            var latest = Latest(Primary.GetSignaturesForId(rawId) ?? [],
                signature => (signature.IsCertification() || signature.SignatureType == PgpSignature.CertificationRevocation)
                    && Certifies(signature, item => item.VerifyCertification(System.Text.Encoding.UTF8.GetString(rawId), Primary)));

            if (latest is not null && latest.SignatureType != PgpSignature.CertificationRevocation)
                names.Add((System.Text.Encoding.UTF8.GetString(rawId), latest));
        }

        if (names.Count == 0)
            return false;

        var direct = Latest(Primary.GetSignaturesOfType(PgpSignature.DirectKey), signature => Certifies(signature, item => item.VerifyCertification(Primary)));
        var main = names.OrderByDescending(static name => name.Signature.GetHashedSubPackets()?.IsPrimaryUserId() == true)
            .ThenByDescending(static name => name.Signature.CreationTime).First();

        UserIds = names.OrderByDescending(name => name.Id == main.Id).Select(static name => name.Id).ToArray();
        ExpiresUtc = GetExpiry(Primary, main.Signature) ?? (direct is null ? null : GetExpiry(Primary, direct));

        var primaryFlags = GetFlags(main.Signature, Primary);
        _keys.Add(new Subkey(Primary, (primaryFlags & FlagSign) != 0, (primaryFlags & FlagEncrypt) != 0, ExpiresUtc, IsRevoked));

        foreach (var key in Ring.GetPublicKeys().Where(static key => !key.IsMasterKey))
        {
            var binding = Latest(key.GetSignaturesOfType(PgpSignature.SubkeyBinding), signature => Certifies(signature, item => item.VerifyCertification(Primary, key)));

            if (binding is null)
                continue;

            var flags = GetFlags(binding, key);
            var isRevoked = key.GetSignaturesOfType(PgpSignature.SubkeyRevocation)
                .Any(signature => Certifies(signature, item => item.VerifyCertification(Primary, key)));

            _keys.Add(new Subkey(key, (flags & FlagSign) != 0 && HasBackSignature(binding, key), (flags & FlagEncrypt) != 0, GetExpiry(key, binding), isRevoked));
        }

        return true;
    }

    private bool Certifies(PgpSignature signature, Func<PgpSignature, bool> verify)
    {
        if (signature.KeyId != Primary.KeyId)
            return false;

        try
        {
            signature.InitVerify(Primary);
            return verify(signature);
        }
        catch (Exception ex) when (ex is PgpException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    // Without it a key could claim another person's signing key as its own subkey.
    private bool HasBackSignature(PgpSignature binding, PgpPublicKey key)
    {
        foreach (var packets in new[] { binding.GetHashedSubPackets(), binding.GetUnhashedSubPackets() })
        {
            if (packets?.GetEmbeddedSignatures() is not { } embedded)
                continue;

            for (var index = 0; index < embedded.Count; index++)
            {
                var signature = embedded[index];

                if (signature.SignatureType != PgpSignature.PrimaryKeyBinding || signature.KeyId != key.KeyId)
                    continue;

                try
                {
                    signature.InitVerify(key);
                    if (signature.VerifyCertification(Primary, key))
                        return true;
                }
                catch (Exception ex) when (ex is PgpException or ArgumentException or InvalidOperationException)
                {
                }
            }
        }

        return false;
    }

    private static PgpSignature? Latest(IEnumerable<PgpSignature> signatures, Func<PgpSignature, bool> isValid)
        => signatures.OrderByDescending(static signature => signature.CreationTime).FirstOrDefault(isValid);

    // Old keys carry no flags; their algorithm says what they can do.
    private static int GetFlags(PgpSignature signature, PgpPublicKey key)
    {
        if (signature.GetHashedSubPackets() is { } packets && packets.HasSubpacket(SignatureSubpacketTag.KeyFlags))
            return packets.GetKeyFlags();

        return (key.IsMasterKey ? FlagSign : 0) | (key.IsEncryptionKey ? FlagEncrypt : 0);
    }

    private static DateTime? GetExpiry(PgpPublicKey key, PgpSignature signature)
        => signature.GetHashedSubPackets()?.GetKeyExpirationTime() is { } seconds and > 0
            ? key.CreationTime.ToUniversalTime().AddSeconds(seconds)
            : null;

    private static bool IsPast(DateTime? expiresUtc, DateTime momentUtc) => expiresUtc is { } expires && expires <= momentUtc;

    private static string? GetAddress(string userId)
        => MailboxAddress.TryParse(userId, out var mailbox) && mailbox.Address.Contains('@') ? mailbox.Address : null;
}
