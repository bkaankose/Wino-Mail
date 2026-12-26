#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using MimeKit;
using MimeKit.Cryptography;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Security;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Services.Security.OpenPgp;

public sealed class OpenPgpService(IApplicationConfiguration configuration, ISecretProtector protector) : IOpenPgpService
{
    private const string AutocryptHeader = "Autocrypt";
    private const int MaximumAutocryptKeyBytes = 10 * 1024;

    private readonly OpenPgpKeyStore _store = new(configuration, protector);

    public IReadOnlyList<OpenPgpKeyInfo> GetKeys()
        => _store.GetCertificates().Select(ToInfo).OrderBy(static key => key.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToArray();

    public OpenPgpKeyInfo? FindOwnKey(string? address)
        => FindOwn(address) is { } certificate ? ToInfo(certificate) : null;

    public OpenPgpImportResult Import(byte[] data, string? passphrase = null)
    {
        var publicRings = new List<PgpPublicKeyRing>();
        var secretRings = new List<PgpSecretKeyRing>();

        foreach (var block in ReadBlocks(data))
            ReadRings(block, publicRings, secretRings);

        secretRings.RemoveAll(static ring => ring.GetSecretKeys().All(static key => key.IsPrivateKeyEmpty));

        var rawPassphrase = Encoding.UTF8.GetBytes(passphrase ?? string.Empty);

        if (secretRings.Any(ring => !Opens(ring, rawPassphrase)))
            return new OpenPgpImportResult(OpenPgpImportStatus.PassphraseRequired, []);

        var keys = new Dictionary<string, OpenPgpKeyInfo>();

        void Add(PgpPublicKeyRing ring, OpenPgpSecret? secret)
        {
            if (OpenPgpCertificate.Create(ring) is not { } certificate)
                return;

            certificate = _store.Save(certificate, secret);
            keys[certificate.Fingerprint] = ToInfo(certificate);
        }

        foreach (var ring in secretRings)
            Add(GetPublicRing(ring), new OpenPgpSecret(ring, rawPassphrase));

        foreach (var ring in publicRings)
            Add(ring, null);

        return new OpenPgpImportResult(keys.Count > 0 ? OpenPgpImportStatus.Imported : OpenPgpImportStatus.NoUsableKey, [.. keys.Values]);
    }

    public IReadOnlyList<OpenPgpKeyInfo> ReadPublicKeys(byte[] data)
        => ReadPublicCertificates(data).Select(static certificate => certificate.ToInfo(null)).ToArray();

    public bool ImportPublicKey(byte[] data, string fingerprint)
    {
        if (ReadPublicCertificates(data).FirstOrDefault(item => item.Fingerprint == fingerprint) is not { } certificate)
            return false;

        _store.Save(certificate, null);
        return true;
    }

    public OpenPgpKeyInfo CreateKey(string? name, string address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);

        var random = new SecureRandom();
        // The passphrase only locks the stored ring. An export asks the user for one of their own.
        var passphrase = Encoding.ASCII.GetBytes(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
        var created = DateTime.UtcNow;

        var signingGenerator = new Ed25519KeyPairGenerator();
        signingGenerator.Init(new Ed25519KeyGenerationParameters(random));
        var signing = new PgpKeyPair(PublicKeyAlgorithmTag.EdDsa_Legacy, signingGenerator.GenerateKeyPair(), created);

        var encryptionGenerator = new X25519KeyPairGenerator();
        encryptionGenerator.Init(new X25519KeyGenerationParameters(random));
        var encryption = new PgpKeyPair(PublicKeyAlgorithmTag.ECDH, encryptionGenerator.GenerateKeyPair(), created);

        var primaryPackets = new PgpSignatureSubpacketGenerator();
        primaryPackets.SetKeyFlags(false, PgpKeyFlags.CanCertify | PgpKeyFlags.CanSign);
        primaryPackets.SetPrimaryUserId(false, true);
        primaryPackets.SetPreferredSymmetricAlgorithms(false, [(int)SymmetricKeyAlgorithmTag.Aes256, (int)SymmetricKeyAlgorithmTag.Aes128]);
        primaryPackets.SetPreferredHashAlgorithms(false, [(int)HashAlgorithmTag.Sha512, (int)HashAlgorithmTag.Sha256]);
        primaryPackets.SetFeature(false, Org.BouncyCastle.Bcpg.Sig.Features.FEATURE_MODIFICATION_DETECTION);
        primaryPackets.SetIssuerFingerprint(false, signing.PublicKey);

        var encryptionPackets = new PgpSignatureSubpacketGenerator();
        encryptionPackets.SetKeyFlags(false, PgpKeyFlags.CanEncryptCommunications | PgpKeyFlags.CanEncryptStorage);
        encryptionPackets.SetIssuerFingerprint(false, signing.PublicKey);

        var cleanName = new string((name ?? string.Empty).Where(static c => !char.IsControl(c) && c is not ('<' or '>')).ToArray()).Trim();
        var userId = cleanName.Length == 0 ? $"<{address.Trim()}>" : $"{cleanName} <{address.Trim()}>";

        var generator = new PgpKeyRingGenerator(PgpSignature.PositiveCertification, signing, userId, SymmetricKeyAlgorithmTag.Aes256,
            HashAlgorithmTag.Sha512, passphrase, true, primaryPackets.Generate(), null, random);
        generator.AddSubKey(encryption, encryptionPackets.Generate(), null, HashAlgorithmTag.Sha512);

        var certificate = OpenPgpCertificate.Create(generator.GeneratePublicKeyRing())
            ?? throw new InvalidOperationException("The new OpenPGP key is not valid.");

        return ToInfo(_store.Save(certificate, new OpenPgpSecret(generator.GenerateSecretKeyRing(), passphrase)));
    }

    public void Remove(string fingerprint) => _store.Remove(fingerprint);

    public byte[] ExportPublicKey(string fingerprint)
        => Armor(_store.Find(fingerprint)?.Ring.GetEncoded() ?? throw new KeyNotFoundException());

    public byte[] ExportPrivateKey(string fingerprint, string passphrase)
    {
        ArgumentException.ThrowIfNullOrEmpty(passphrase);

        var secret = _store.GetSecret(fingerprint) ?? throw new KeyNotFoundException();
        var newPassphrase = Encoding.UTF8.GetBytes(passphrase);
        using var buffer = new MemoryStream();

        foreach (var key in secret.Ring.GetSecretKeys())
        {
            var exported = key.IsPrivateKeyEmpty
                ? key
                : PgpSecretKey.CopyWithNewPasswordRaw(key, secret.Passphrase, newPassphrase, SymmetricKeyAlgorithmTag.Aes256, new SecureRandom());
            exported.Encode(buffer);
        }

        return Armor(buffer.ToArray());
    }

    public OpenPgpMessage Open(MimeMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.Body is not { } received || OpenPgpMessageParts.FindEncrypted(received) is not { } encrypted)
        {
            var signed = OpenPgpMessageParts.AsSigned(message.Body);

            return new OpenPgpMessage(message, false, OpenPgpOpenFailure.None, signed is null ? [] : CheckDetached(signed, message))
            {
                CarriedKeys = signed is null ? [] : FindCarriedKeys(message)
            };
        }

        cancellationToken.ThrowIfCancellationRequested();
        OpenPgpDecrypted decrypted;
        var secrets = new Dictionary<string, OpenPgpSecret?>();

        try
        {
            decrypted = OpenPgpDecryptor.Decrypt(encrypted.Data, keyId => FindPrivateKeys(keyId, secrets));
        }
        catch (OpenPgpDecryptException ex)
        {
            var failure = ex.Error switch
            {
                OpenPgpDecryptError.NoPrivateKey => OpenPgpOpenFailure.NoPrivateKey,
                OpenPgpDecryptError.NotSupported => OpenPgpOpenFailure.NotSupported,
                _ => OpenPgpOpenFailure.Damaged
            };
            Log.Information("An OpenPGP message was not decrypted: {Failure}.", failure);

            var explanation = new TextPart("plain") { Text = GetFailureText(failure) };
            return new OpenPgpMessage(OpenPgpMessageParts.WithBody(message, explanation, null), true, failure, []);
        }

        cancellationToken.ThrowIfCancellationRequested();

        MimeEntity body;
        string? protectedSubject = null;

        if (encrypted.IsInline)
        {
            body = OpenPgpMessageParts.CreateInlineBody(received, encrypted, decrypted.Content);
        }
        else
        {
            using var stream = new MemoryStream(decrypted.Content, writable: false);
            body = MimeEntity.Load(stream, cancellationToken);
            protectedSubject = OpenPgpMessageParts.GetProtectedSubject(body);
        }

        var readable = OpenPgpMessageParts.WithBody(message, body, protectedSubject);
        var signatures = Check(decrypted.Signatures, decrypted.Content, message);

        // Some clients sign the message first and encrypt the signed message.
        if (signatures.Count == 0 && OpenPgpMessageParts.AsSigned(body) is { } inner)
            signatures = CheckDetached(inner, message);

        return new OpenPgpMessage(readable, true, OpenPgpOpenFailure.None, signatures) { CarriedKeys = FindCarriedKeys(readable) };
    }

    public IReadOnlyList<string> GetAddressesWithoutKey(IEnumerable<string> addresses)
        => addresses.Distinct(StringComparer.OrdinalIgnoreCase).Where(address => FindRecipientKey(address) is null).ToArray();

    public void Protect(MimeMessage message, bool sign, bool encrypt, CancellationToken cancellationToken = default)
    {
        if (!sign && !encrypt)
            return;

        var sender = message.From.Mailboxes.FirstOrDefault()?.Address;
        var own = FindOwn(sender) ?? throw new InvalidOperationException(string.Format(Translator.OpenPgp_NoOwnKey, sender));
        var secret = _store.GetSecret(own.Fingerprint) ?? throw new InvalidOperationException(string.Format(Translator.OpenPgp_NoOwnKey, sender));
        using var context = new OpenPgpSigningContext(secret.Passphrase);
        var body = message.Body ?? new TextPart("plain");

        PgpSecretKey GetSigner() => own.GetSigningKey(secret.Ring)
            ?? throw new InvalidOperationException(string.Format(Translator.OpenPgp_NoOwnKey, sender));

        if (!encrypt)
        {
            message.Body = MultipartSigned.Create(context, GetSigner(), DigestAlgorithm.Sha512, body, cancellationToken);
        }
        else
        {
            // Every recipient key is named in the message, so a Bcc recipient would be visible to the others.
            if (message.Bcc.Count > 0)
                throw new InvalidOperationException(Translator.OpenPgp_BccNotSupported);

            var addresses = message.To.Mailboxes.Concat(message.Cc.Mailboxes).Select(static mailbox => mailbox.Address).ToArray();

            if (GetAddressesWithoutKey(addresses) is { Count: > 0 } missing)
                throw new InvalidOperationException(string.Format(Translator.OpenPgp_MissingKeys_Message, string.Join(", ", missing)));

            var keys = addresses.Select(FindRecipientKey).OfType<PgpPublicKey>().Append(GetOwnEncryptionKey(own)).ToArray();

            message.Body = sign
                ? MultipartEncrypted.SignAndEncrypt(context, GetSigner(), DigestAlgorithm.Sha512, EncryptionAlgorithm.Aes256, keys, body, cancellationToken)
                : MultipartEncrypted.Encrypt(context, EncryptionAlgorithm.Aes256, keys, body, cancellationToken);
        }

        message.Headers.Remove(Constants.OpenPgpDraftHeader);

        var ring = own.Ring.GetEncoded();
        message.Headers.Remove(AutocryptHeader);

        if (ring.Length <= MaximumAutocryptKeyBytes)
        {
            var keyData = string.Join(' ', Convert.ToBase64String(ring).Chunk(72).Select(static chunk => new string(chunk)));
            message.Headers.Add(AutocryptHeader, $"addr={sender}; keydata={keyData}");
        }
    }

    public MimeMessage? EncryptDraft(MimeMessage draft, CancellationToken cancellationToken = default)
    {
        if (FindOwn(draft.From.Mailboxes.FirstOrDefault()?.Address)?.GetEncryptionKey() is not { } key)
            return null;

        using var context = new OpenPgpSigningContext();
        var body = MultipartEncrypted.Encrypt(context, EncryptionAlgorithm.Aes256, [key], draft.Body ?? new TextPart("plain"), cancellationToken);
        return OpenPgpMessageParts.WithBody(draft, body, null);
    }

    private static PgpPublicKey GetOwnEncryptionKey(OpenPgpCertificate own)
        => own.GetEncryptionKey() ?? throw new InvalidOperationException(Translator.OpenPgp_OwnKeyCannotEncrypt);

    private OpenPgpKeyInfo ToInfo(OpenPgpCertificate certificate)
    {
        PgpSecretKeyRing? secret = null;

        try
        {
            secret = _store.GetSecret(certificate.Fingerprint)?.Ring;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "An OpenPGP private key could not be read.");
        }

        return certificate.ToInfo(secret);
    }

    private OpenPgpCertificate? FindOwn(string? address)
        => string.IsNullOrWhiteSpace(address) ? null : _store.GetCertificates()
            .Where(certificate => _store.HasSecret(certificate.Fingerprint) && certificate.GetEncryptionKey() is not null
                && certificate.ToInfo(null).IsFor(address))
            .MaxBy(static certificate => certificate.Primary.CreationTime);

    private PgpPublicKey? FindRecipientKey(string address)
        => _store.GetCertificates()
            .Where(certificate => certificate.ToInfo(null).IsFor(address))
            .OrderByDescending(certificate => _store.HasSecret(certificate.Fingerprint))
            .ThenByDescending(static certificate => certificate.Primary.CreationTime)
            .Select(static certificate => certificate.GetEncryptionKey())
            .FirstOrDefault(static key => key is not null);

    // An expired or revoked key still opens the mail that was sent to it.
    private IEnumerable<PgpPrivateKey> FindPrivateKeys(long keyId, Dictionary<string, OpenPgpSecret?> secrets)
    {
        foreach (var certificate in _store.GetCertificates())
        {
            if (!_store.HasSecret(certificate.Fingerprint) || (keyId != 0 && certificate.Ring.GetPublicKey(keyId) is null))
                continue;

            if (!secrets.TryGetValue(certificate.Fingerprint, out var secret))
                secrets[certificate.Fingerprint] = secret = _store.GetSecret(certificate.Fingerprint);

            if (secret is null)
                continue;

            foreach (var key in secret.Ring.GetSecretKeys())
            {
                if (key.IsPrivateKeyEmpty || (keyId == 0 ? !key.PublicKey.IsEncryptionKey : key.KeyId != keyId))
                    continue;

                if (key.ExtractPrivateKeyRaw(secret.Passphrase) is { } privateKey)
                    yield return privateKey;
            }
        }
    }

    private IReadOnlyList<OpenPgpSignatureInfo> CheckDetached(MultipartSigned signed, MimeMessage message)
    {
        try
        {
            using var context = new OpenPgpSigningContext();
            signed.Verify(context);

            var factory = new PgpObjectFactory(new MemoryStream(OpenPgpArmor.Decode(context.SignatureData)));
            var item = factory.NextPgpObject();

            if (item is PgpCompressedData compressed)
                item = new PgpObjectFactory(compressed.GetDataStream()).NextPgpObject();

            if (item is PgpSignatureList list)
                return Check(Enumerable.Range(0, list.Count).Select(index => list[index]), context.SignedContent, message);
        }
        catch (Exception ex) when (ex is PgpException or IOException or FormatException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            Log.Information(ex, "An OpenPGP signature could not be read.");
        }

        return [new OpenPgpSignatureInfo(OpenPgpSignatureStatus.Invalid, string.Empty, DateTime.UtcNow, null)];
    }

    private IReadOnlyList<OpenPgpSignatureInfo> Check(IEnumerable<PgpSignature> signatures, byte[] content, MimeMessage message)
    {
        var results = new List<OpenPgpSignatureInfo>();
        // The reader shows the first sender, so only that address counts.
        var sender = message.From.Mailboxes.FirstOrDefault()?.Address;

        foreach (var signature in signatures)
        {
            var created = signature.CreationTime.ToUniversalTime();
            var certificate = _store.GetCertificates().FirstOrDefault(item => item.GetVerificationKey(signature.KeyId) is not null);
            var info = certificate is null ? null : ToInfo(certificate);
            var status = OpenPgpSignatureStatus.UnknownKey;

            if (certificate?.GetVerificationKey(signature.KeyId) is { } key)
            {
                status = !Verifies(signature, key, content) ? OpenPgpSignatureStatus.Invalid
                    : !certificate.WasValidAt(signature.KeyId, created) ? OpenPgpSignatureStatus.KeyNotValid
                    : info!.IsFor(sender ?? string.Empty) ? OpenPgpSignatureStatus.Valid
                    : OpenPgpSignatureStatus.DifferentSender;
            }

            results.Add(new OpenPgpSignatureInfo(status, signature.KeyId.ToString("X16"), created, info));
        }

        return results;
    }

    private static bool Verifies(PgpSignature signature, PgpPublicKey key, byte[] content)
    {
        // Two different texts with one MD5, SHA-1 or RIPEMD-160 hash can be made.
        if (signature.SignatureType is not (PgpSignature.BinaryDocument or PgpSignature.CanonicalTextDocument)
            || signature.HashAlgorithm is HashAlgorithmTag.MD5 or HashAlgorithmTag.Sha1 or HashAlgorithmTag.RipeMD160)
        {
            return false;
        }

        try
        {
            signature.InitVerify(key);
            signature.Update(content, 0, content.Length);
            return signature.Verify();
        }
        catch (Exception ex) when (ex is PgpException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static List<byte[]> FindCarriedKeys(MimeMessage message)
    {
        var keys = new List<byte[]>();

        foreach (var part in message.BodyParts.OfType<MimePart>().Where(static part => part.ContentType.IsMimeType("application", "pgp-keys")))
        {
            if (part.Content is not null)
                keys.Add(OpenPgpMessageParts.Decode(part));
        }

        if (message.Headers[AutocryptHeader] is { } header)
        {
            const string attribute = "keydata=";
            var start = header.IndexOf(attribute, StringComparison.OrdinalIgnoreCase);
            var value = start < 0 ? string.Empty : new string(header[(start + attribute.Length)..].Where(static c => !char.IsWhiteSpace(c)).ToArray());
            var buffer = new byte[value.Length];

            if (value.Length > 0 && Convert.TryFromBase64String(value, buffer, out var length))
                keys.Add(buffer[..length]);
        }

        return keys;
    }

    private static string GetFailureText(OpenPgpOpenFailure failure) => failure switch
    {
        OpenPgpOpenFailure.NoPrivateKey => Translator.OpenPgp_OpenFailed_NoPrivateKey,
        OpenPgpOpenFailure.NotSupported => Translator.OpenPgp_OpenFailed_NotSupported,
        _ => Translator.OpenPgp_OpenFailed_Damaged
    };

    private static IEnumerable<OpenPgpCertificate> ReadPublicCertificates(byte[] data)
    {
        var rings = new List<PgpPublicKeyRing>();

        foreach (var block in ReadBlocks(data))
            ReadRings(block, rings, []);

        return rings.Select(OpenPgpCertificate.Create).OfType<OpenPgpCertificate>();
    }

    private static IEnumerable<byte[]> ReadBlocks(byte[] data)
    {
        var blocks = OpenPgpArmor.Read(Encoding.Latin1.GetString(data));
        return blocks.Count > 0 ? blocks.Select(static block => block.Data) : [data];
    }

    private static void ReadRings(byte[] data, List<PgpPublicKeyRing> publicRings, List<PgpSecretKeyRing> secretRings)
    {
        try
        {
            var factory = new PgpObjectFactory(new MemoryStream(data, writable: false));

            while (factory.NextPgpObject() is { } item)
            {
                if (item is PgpPublicKeyRing publicRing)
                    publicRings.Add(publicRing);
                else if (item is PgpSecretKeyRing secretRing)
                    secretRings.Add(secretRing);
            }
        }
        catch (Exception ex) when (ex is PgpException or IOException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            Log.Information(ex, "OpenPGP key data could not be read to its end.");
        }
    }

    private static bool Opens(PgpSecretKeyRing ring, byte[] passphrase)
    {
        try
        {
            return ring.GetSecretKeys().Where(static key => !key.IsPrivateKeyEmpty).All(key => key.ExtractPrivateKeyRaw(passphrase) is not null);
        }
        catch (PgpException)
        {
            return false;
        }
    }

    private static PgpPublicKeyRing GetPublicRing(PgpSecretKeyRing ring)
    {
        using var buffer = new MemoryStream();

        foreach (var key in ring.GetPublicKeys().Concat(ring.GetExtraPublicKeys()).DistinctBy(static key => key.KeyId))
            key.Encode(buffer);

        return new PgpPublicKeyRing(buffer.ToArray());
    }

    private static byte[] Armor(byte[] data)
    {
        using var buffer = new MemoryStream();
        using (var armored = new ArmoredOutputStream(buffer, addVersionHeader: false))
            armored.Write(data, 0, data.Length);

        return buffer.ToArray();
    }
}
