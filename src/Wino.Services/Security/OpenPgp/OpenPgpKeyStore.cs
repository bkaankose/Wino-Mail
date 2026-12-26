#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Serilog;
using Wino.Core.Domain.Interfaces;

namespace Wino.Services.Security.OpenPgp;

/// <summary>A private key ring and the raw passphrase that opens it.</summary>
internal sealed record OpenPgpSecret(PgpSecretKeyRing Ring, byte[] Passphrase);

/// <summary>
/// One file per key under the application data folder. A private key keeps the passphrase it was imported with; both
/// are in one envelope of <see cref="ISecretProtector"/>, so the user types the passphrase once.
/// </summary>
internal sealed class OpenPgpKeyStore(IApplicationConfiguration configuration, ISecretProtector protector)
{
    private readonly object _lock = new();
    private Dictionary<string, OpenPgpCertificate>? _certificates;

    private string Root => Path.Combine(configuration.ApplicationDataFolderPath, "openpgp");

    public IReadOnlyList<OpenPgpCertificate> GetCertificates()
    {
        lock (_lock)
            return Load().Values.ToArray();
    }

    public OpenPgpCertificate? Find(string fingerprint)
    {
        lock (_lock)
            return Load().GetValueOrDefault(fingerprint);
    }

    public bool HasSecret(string fingerprint) => File.Exists(SecretPath(fingerprint));

    public OpenPgpSecret? GetSecret(string fingerprint)
    {
        var path = SecretPath(fingerprint);
        if (!File.Exists(path))
            return null;

        var context = Context(fingerprint);
        var clear = protector.Unprotect(File.ReadAllBytes(path), context);

        try
        {
            using var reader = new BinaryReader(new MemoryStream(clear));
            var passphrase = reader.ReadBytes(reader.ReadInt32());
            var ring = reader.ReadBytes(reader.ReadInt32());
            return new OpenPgpSecret(new PgpSecretKeyRing(ring), passphrase);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    public OpenPgpCertificate Save(OpenPgpCertificate certificate, OpenPgpSecret? secret)
    {
        lock (_lock)
        {
            var certificates = Load();
            Directory.CreateDirectory(Root);

            // An import can only add to a known key: a copy without its revocation must not make it good again.
            if (certificates.TryGetValue(certificate.Fingerprint, out var known))
                certificate = OpenPgpCertificate.Create(PgpPublicKeyRing.Join(known.Ring, certificate.Ring)) ?? certificate;

            if (secret is not null)
                WriteSecret(certificate.Fingerprint, secret);

            Write(PublicPath(certificate.Fingerprint), certificate.Ring.GetEncoded());
            certificates[certificate.Fingerprint] = certificate;
            return certificate;
        }
    }

    public void Remove(string fingerprint)
    {
        lock (_lock)
        {
            File.Delete(SecretPath(fingerprint));
            File.Delete(PublicPath(fingerprint));
            Load().Remove(fingerprint);
        }
    }

    private void WriteSecret(string fingerprint, OpenPgpSecret secret)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true))
        {
            var ring = secret.Ring.GetEncoded();
            writer.Write(secret.Passphrase.Length);
            writer.Write(secret.Passphrase);
            writer.Write(ring.Length);
            writer.Write(ring);
        }

        var clear = buffer.ToArray();

        try
        {
            Write(SecretPath(fingerprint), protector.Protect(clear, Context(fingerprint)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
            CryptographicOperations.ZeroMemory(buffer.GetBuffer());
        }
    }

    private Dictionary<string, OpenPgpCertificate> Load()
    {
        if (_certificates is not null)
            return _certificates;

        var certificates = new Dictionary<string, OpenPgpCertificate>(StringComparer.OrdinalIgnoreCase);

        if (Directory.Exists(Root))
        {
            foreach (var path in Directory.EnumerateFiles(Root, "*.pub"))
            {
                try
                {
                    if (OpenPgpCertificate.Create(new PgpPublicKeyRing(File.ReadAllBytes(path))) is { } certificate)
                        certificates[certificate.Fingerprint] = certificate;
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "An OpenPGP public key could not be read.");
                }
            }
        }

        return _certificates = certificates;
    }

    private static void Write(string path, byte[] data)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";

        try
        {
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private string PublicPath(string fingerprint) => Path.Combine(Root, fingerprint.ToUpperInvariant() + ".pub");
    private string SecretPath(string fingerprint) => Path.Combine(Root, fingerprint.ToUpperInvariant() + ".sec");
    private static byte[] Context(string fingerprint) => SHA256.HashData(Encoding.UTF8.GetBytes("Wino.OpenPgp." + fingerprint.ToUpperInvariant()));
}
