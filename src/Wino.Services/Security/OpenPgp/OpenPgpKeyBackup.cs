#nullable enable
using System;
using System.IO;
using System.Security.Cryptography;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

namespace Wino.Services.Security.OpenPgp;

/// <summary>
/// Writes private keys protected with a new passphrase. BouncyCastle always hashes a passphrase over 65,536 bytes, which
/// is quick to guess offline, so the key material is encrypted here with the highest count that OpenPGP allows.
/// </summary>
internal static class OpenPgpKeyBackup
{
    private const int HighestEncodedCount = 0xFF;
    private const int LegacyChecksumLength = 2;
    private const int BlockLength = 16;

    public static void Write(PgpSecretKey key, byte[] currentPassphrase, byte[] newPassphrase, Stream output)
    {
        var random = new SecureRandom();
        using var clear = new MemoryStream();
        PgpSecretKey.CopyWithNewPasswordRaw(key, currentPassphrase, null, SymmetricKeyAlgorithmTag.Null, random).Encode(clear);

        try
        {
            clear.Position = 0;
            var input = new BcpgInputStream(clear);
            var packets = new BcpgOutputStream(output);

            while (input.ReadPacket() is { } packet)
            {
                if (packet is SecretKeyPacket secret)
                    packet = Protect(secret, newPassphrase, random);

                ((ContainedPacket)packet).Encode(packets);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear.GetBuffer());
        }
    }

    private static SecretKeyPacket Protect(SecretKeyPacket clear, byte[] passphrase, SecureRandom random)
    {
        if (clear.S2kUsage != SecretKeyPacket.UsageNone)
            throw new CryptographicException("The OpenPGP private key could not be opened for the backup.");

        var material = clear.GetSecretKeyData();
        var length = material.Length - LegacyChecksumLength;
        var data = new byte[length + SHA1.HashSizeInBytes];
        var s2k = S2k.GenerateSaltedAndIterated(random, HashAlgorithmTag.Sha256, HighestEncodedCount);
        var key = DeriveKey(s2k, passphrase);

        try
        {
            material.AsSpan(0, length).CopyTo(data);
            SHA1.HashData(data.AsSpan(0, length), data.AsSpan(length));

            var iv = RandomNumberGenerator.GetBytes(BlockLength);
            var cipher = CipherUtilities.GetCipher("AES/CFB/NoPadding");
            cipher.Init(true, new ParametersWithIV(new KeyParameter(key), iv));
            var encrypted = cipher.DoFinal(data);

            return clear is SecretSubkeyPacket
                ? new SecretSubkeyPacket(clear.PublicKeyPacket, SymmetricKeyAlgorithmTag.Aes256, SecretKeyPacket.UsageSha1, s2k, iv, encrypted)
                : new SecretKeyPacket(clear.PublicKeyPacket, SymmetricKeyAlgorithmTag.Aes256, SecretKeyPacket.UsageSha1, s2k, iv, encrypted);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(material);
            CryptographicOperations.ZeroMemory(data);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>RFC 4880, 3.7.1.3: one SHA-256 over the salt and the passphrase, repeated up to the count in bytes.</summary>
    private static byte[] DeriveKey(S2k s2k, byte[] passphrase)
    {
        byte[] block = [.. s2k.GetIV(), .. passphrase];
        var remaining = Math.Max(s2k.IterationCount, block.Length);
        var chunk = new byte[block.Length * Math.Max(1, 8192 / block.Length)];
        for (var i = 0; i < chunk.Length; i += block.Length) block.CopyTo(chunk, i);

        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            while (remaining > 0)
            {
                var count = (int)Math.Min(remaining, chunk.Length);
                hash.AppendData(chunk, 0, count);
                remaining -= count;
            }

            return hash.GetHashAndReset();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(block);
            CryptographicOperations.ZeroMemory(chunk);
        }
    }
}
