#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Org.BouncyCastle.Asn1.Cryptlib;
using Org.BouncyCastle.Asn1.EdEC;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Utilities;

namespace Wino.Services.Security.OpenPgp;

internal enum OpenPgpDecryptError { NoPrivateKey, Damaged, NotSupported }

internal sealed class OpenPgpDecryptException(OpenPgpDecryptError error, Exception? inner = null) : Exception(error.ToString(), inner)
{
    public OpenPgpDecryptError Error { get; } = error;
}

internal sealed record OpenPgpDecrypted(byte[] Content, IReadOnlyList<PgpSignature> Signatures);

/// <summary>
/// Decrypts one OpenPGP message and refuses it unless its integrity check passes, which BouncyCastle leaves to the
/// caller. It also reads the OCB packets GnuPG 2.3 and later writes, which BouncyCastle parses but does not decrypt.
/// </summary>
internal static class OpenPgpDecryptor
{
    // A small message can decompress to any size.
    private const string LegacyCurve25519Oid = "1.3.6.1.4.1.3029.1.5.1";

    private const int MaximumContentBytes = 256 * 1024 * 1024;

    public static OpenPgpDecrypted Decrypt(byte[] data, Func<long, IEnumerable<PgpPrivateKey>> findPrivateKeys)
    {
        try
        {
            var clear = DecryptPackets(data, findPrivateKeys);
            return ReadContent(clear);
        }
        catch (OpenPgpDecryptException)
        {
            throw;
        }
        catch (UnsupportedPacketVersionException ex)
        {
            throw new OpenPgpDecryptException(OpenPgpDecryptError.NotSupported, ex);
        }
        catch (Exception ex) when (ex is PgpException or IOException or CryptoException or GeneralSecurityException
            or ArgumentException or InvalidOperationException or InvalidCastException or IndexOutOfRangeException or NotSupportedException)
        {
            throw new OpenPgpDecryptException(OpenPgpDecryptError.Damaged, ex);
        }
    }

    private static byte[] DecryptPackets(byte[] data, Func<long, IEnumerable<PgpPrivateKey>> findPrivateKeys)
    {
        var input = new BcpgInputStream(new MemoryStream(data, writable: false));
        var sessions = new List<PublicKeyEncSessionPacket>();
        Packet? body = null;

        while (body is null)
        {
            switch (input.ReadPacket())
            {
                case PublicKeyEncSessionPacket session:
                    sessions.Add(session);
                    break;
                case InputStreamPacket stream:
                    body = stream;
                    break;
                case null:
                    throw new OpenPgpDecryptException(OpenPgpDecryptError.Damaged);
            }
        }

        // A packet without any integrity protection can be changed on the way to leak its text, so it is refused.
        if (body is not (SymmetricEncIntegrityPacket or AeadEncDataPacket))
            throw new OpenPgpDecryptException(body is SymmetricEncDataPacket ? OpenPgpDecryptError.Damaged : OpenPgpDecryptError.NotSupported);

        if (body is SymmetricEncIntegrityPacket { Version: not 1 })
            throw new OpenPgpDecryptException(OpenPgpDecryptError.NotSupported);

        var encrypted = ((InputStreamPacket)body).GetInputStream().ReadAll();
        Exception? lastError = null;

        foreach (var session in sessions)
        {
            foreach (var privateKey in findPrivateKeys(session.KeyId))
            {
                try
                {
                    var sessionKey = RecoverSessionKey(session, privateKey, out var algorithm);

                    return body is AeadEncDataPacket aead
                        ? DecryptOcb(aead, encrypted, sessionKey)
                        : DecryptWithIntegrityCheck(encrypted, sessionKey, algorithm);
                }
                catch (Exception ex) when (session.KeyId == 0 || ex is not OpenPgpDecryptException)
                {
                    // A hidden recipient names no key, so each key is tried.
                    lastError = ex;
                }
            }
        }

        throw lastError is null || sessions.TrueForAll(static session => session.KeyId == 0)
            ? new OpenPgpDecryptException(OpenPgpDecryptError.NoPrivateKey, lastError)
            : new OpenPgpDecryptException(OpenPgpDecryptError.Damaged, lastError);
    }

    private static byte[] RecoverSessionKey(PublicKeyEncSessionPacket session, PgpPrivateKey privateKey, out SymmetricKeyAlgorithmTag algorithm)
    {
        var data = session.Algorithm switch
        {
            PublicKeyAlgorithmTag.RsaEncrypt or PublicKeyAlgorithmTag.RsaGeneral => RecoverRsa(session.GetEncSessionKey()[0], privateKey),
            PublicKeyAlgorithmTag.ElGamalEncrypt or PublicKeyAlgorithmTag.ElGamalGeneral => RecoverElGamal(session.GetEncSessionKey(), privateKey),
            PublicKeyAlgorithmTag.ECDH => RecoverEcdh(session.GetEncSessionKey()[0], privateKey),
            _ => throw new OpenPgpDecryptException(OpenPgpDecryptError.NotSupported)
        };

        var sum = 0;
        for (var index = 1; index < data.Length - 2; index++)
            sum += data[index];

        if (data.Length < 19 || BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(data.Length - 2)) != (ushort)sum)
            throw new PgpException("The session key is not valid.");

        algorithm = (SymmetricKeyAlgorithmTag)data[0];
        return data[1..^2];
    }

    private static byte[] RecoverRsa(byte[] mpi, PgpPrivateKey privateKey)
    {
        var cipher = CipherUtilities.GetCipher("RSA//PKCS1Padding");
        cipher.Init(false, privateKey.Key);
        return cipher.DoFinal(mpi, 2, mpi.Length - 2);
    }

    private static byte[] RecoverElGamal(byte[][] mpis, PgpPrivateKey privateKey)
    {
        var cipher = CipherUtilities.GetCipher("ElGamal/ECB/PKCS1Padding");
        cipher.Init(false, privateKey.Key);

        var size = (((ElGamalPrivateKeyParameters)privateKey.Key).Parameters.P.BitLength + 7) / 8;
        var block = new byte[size * 2];

        for (var index = 0; index < 2; index++)
        {
            var value = mpis[index].AsSpan(2);
            value.CopyTo(block.AsSpan(size * (index + 1) - value.Length));
        }

        return cipher.DoFinal(block);
    }

    private static byte[] RecoverEcdh(byte[] data, PgpPrivateKey privateKey)
    {
        var publicKey = (ECDHPublicBcpgKey)privateKey.PublicKeyPacket.Key;
        var pointLength = (BinaryPrimitives.ReadUInt16BigEndian(data) + 7) / 8;
        var point = data.AsSpan(2, pointLength).ToArray();
        var wrapped = data.AsSpan(3 + pointLength, data[2 + pointLength]).ToArray();
        byte[] secret;

        if (EdECObjectIdentifiers.id_X25519.Equals(publicKey.CurveOid) || publicKey.CurveOid.Id == LegacyCurve25519Oid)
        {
            if (point.Length != 1 + X25519PublicKeyParameters.KeySize || point[0] != 0x40)
                throw new PgpException("The session key point is not valid.");

            var agreement = new X25519Agreement();
            agreement.Init(privateKey.Key);
            secret = new byte[agreement.AgreementSize];
            agreement.CalculateAgreement(new X25519PublicKeyParameters(point, 1), secret, 0);
        }
        else if (EdECObjectIdentifiers.id_X448.Equals(publicKey.CurveOid))
        {
            throw new OpenPgpDecryptException(OpenPgpDecryptError.NotSupported);
        }
        else
        {
            var parameters = ((ECPrivateKeyParameters)privateKey.Key).Parameters;
            var agreement = new ECDHBasicAgreement();
            agreement.Init(privateKey.Key);
            var shared = agreement.CalculateAgreement(new ECPublicKeyParameters(parameters.Curve.DecodePoint(point), parameters));
            secret = BigIntegers.AsUnsignedByteArray(agreement.GetFieldSize(), shared);
        }

        var wrapper = new AesWrapEngine();
        wrapper.Init(false, new KeyParameter(Rfc6637Utilities.CreateKey(privateKey.PublicKeyPacket, secret)));
        return PgpPad.UnpadSessionData(wrapper.Unwrap(wrapped, 0, wrapped.Length));
    }

    private static byte[] DecryptWithIntegrityCheck(byte[] encrypted, byte[] sessionKey, SymmetricKeyAlgorithmTag algorithm)
    {
        var name = PgpUtilities.GetSymmetricCipherName(algorithm);
        var cipher = CipherUtilities.GetCipher(name + "/CFB/NoPadding");
        var blockSize = cipher.GetBlockSize();
        cipher.Init(false, new ParametersWithIV(ParameterUtilities.CreateKeyParameter(name, sessionKey), new byte[blockSize]));
        var clear = cipher.DoFinal(encrypted);

        // The packet ends with 0xD3 0x14 and the SHA-1 of everything before it (RFC 9580, section 5.13.1).
        var prefix = blockSize + 2;
        var hashStart = clear.Length - 20;

        if (hashStart - 2 < prefix || clear[hashStart - 2] != 0xD3 || clear[hashStart - 1] != 0x14
            || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Security.Cryptography.SHA1.HashData(clear.AsSpan(0, hashStart)), clear.AsSpan(hashStart)))
        {
            throw new OpenPgpDecryptException(OpenPgpDecryptError.Damaged);
        }

        return clear[prefix..(hashStart - 2)];
    }

    // draft-koch-librepgp, section 5.16: chunks of 2^(size+6) bytes, each with its own tag, and one tag over the total length.
    private static byte[] DecryptOcb(AeadEncDataPacket packet, byte[] encrypted, byte[] sessionKey)
    {
        const int tagLength = 16;

        if (packet.AeadAlgorithm != AeadAlgorithmTag.Ocb
            || packet.Algorithm is not (SymmetricKeyAlgorithmTag.Aes128 or SymmetricKeyAlgorithmTag.Aes192 or SymmetricKeyAlgorithmTag.Aes256))
        {
            throw new OpenPgpDecryptException(OpenPgpDecryptError.NotSupported);
        }

        var chunkLength = 1L << (packet.ChunkSize + 6);
        var key = new KeyParameter(sessionKey);
        var remaining = encrypted.Length - tagLength;

        if (remaining < 0)
            throw new OpenPgpDecryptException(OpenPgpDecryptError.Damaged);

        using var clear = new MemoryStream(encrypted.Length);
        long index = 0;
        var offset = 0;

        while (remaining > 0)
        {
            var length = (int)Math.Min(remaining, chunkLength + tagLength);
            var chunk = Open(index, encrypted, offset, length, null);
            clear.Write(chunk);
            offset += length;
            remaining -= length;
            index++;
        }

        Open(index, encrypted, offset, tagLength, clear.Length);
        return clear.ToArray();

        byte[] Open(long chunkIndex, byte[] source, int start, int length, long? total)
        {
            var header = packet.GetAAData();
            var associated = new byte[header.Length + 8 + (total is null ? 0 : 8)];
            header.CopyTo(associated, 0);
            BinaryPrimitives.WriteInt64BigEndian(associated.AsSpan(header.Length), chunkIndex);
            if (total is { } totalLength)
                BinaryPrimitives.WriteInt64BigEndian(associated.AsSpan(header.Length + 8), totalLength);

            var nonce = (byte[])packet.GetIV().Clone();
            for (var i = 0; i < 8; i++)
                nonce[nonce.Length - 1 - i] ^= (byte)(chunkIndex >> (8 * i));

            var cipher = new OcbBlockCipher(new AesEngine(), new AesEngine());
            cipher.Init(false, new AeadParameters(key, tagLength * 8, nonce, associated));
            var output = new byte[cipher.GetOutputSize(length)];

            try
            {
                var written = cipher.ProcessBytes(source, start, length, output, 0);
                written += cipher.DoFinal(output, written);
                return written == output.Length ? output : output[..written];
            }
            catch (InvalidCipherTextException ex)
            {
                throw new OpenPgpDecryptException(OpenPgpDecryptError.Damaged, ex);
            }
        }
    }

    private static OpenPgpDecrypted ReadContent(byte[] packets)
    {
        var factory = new PgpObjectFactory(new MemoryStream(packets, writable: false));
        var signatures = new List<PgpSignature>();
        byte[]? content = null;
        var isCompressed = false;

        while (factory.NextPgpObject() is { } item)
        {
            switch (item)
            {
                case PgpCompressedData compressed when !isCompressed && content is null:
                    isCompressed = true;
                    factory = new PgpObjectFactory(compressed.GetDataStream());
                    break;
                case PgpLiteralData literal when content is null:
                    content = ReadLimited(literal.GetDataStream());
                    break;
                case PgpSignatureList list:
                    for (var index = 0; index < list.Count; index++)
                        signatures.Add(list[index]);
                    break;
                case PgpOnePassSignatureList or PgpMarker:
                    break;
                default:
                    throw new OpenPgpDecryptException(OpenPgpDecryptError.NotSupported);
            }
        }

        return new OpenPgpDecrypted(content ?? throw new OpenPgpDecryptException(OpenPgpDecryptError.Damaged), signatures);
    }

    private static byte[] ReadLimited(Stream stream)
    {
        using var buffer = new MemoryStream();
        var block = new byte[81920];
        int read;

        while ((read = stream.Read(block, 0, block.Length)) > 0)
        {
            if (buffer.Length + read > MaximumContentBytes)
                throw new OpenPgpDecryptException(OpenPgpDecryptError.NotSupported);

            buffer.Write(block, 0, read);
        }

        return buffer.ToArray();
    }
}
