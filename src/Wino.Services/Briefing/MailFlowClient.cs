#nullable enable
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Intelligence.Keys;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Api.Contracts.Common;
using Wino.Mail.Contracts.Envelope;
using Wino.Mail.Contracts.Flow;

namespace Wino.Services.Briefing;

/// <summary>
/// One mail flow request: the input is encrypted to the server transport key and bound to the request route, the answer
/// is opened with the device result key under the result route and checked by <see cref="MailFlowResultValidator"/>
/// before the caller sees it.
/// </summary>
public sealed class MailFlowClient(
    IWinoAccountApiClient api,
    IIntelligenceResultKeyStore resultKeys,
    IntelligenceTransportKeyProvider transportKeys)
{
    public async Task<MailFlowCheckedResult> SendAsync(Guid winoUserId, Guid mailboxId, MailFlowInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        var resultKey = await resultKeys.GetActiveKeyAsync(winoUserId, cancellationToken).ConfigureAwait(false)
            ?? await resultKeys.GetOrCreateAsync(winoUserId, cancellationToken).ConfigureAwait(false);
        var context = new MailFlowCheckContext(
            (input.Links ?? []).Select(static link => link.Number).ToHashSet(),
            (input.OpenItems ?? []).Select(static item => item.Id).ToHashSet(StringComparer.Ordinal),
            input.Folder,
            input.Mail.IsOutgoing);

        try
        {
            return await SendWithKeyAsync(await transportKeys.GetAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (InvalidOperationException exception) when (exception.Message == ApiErrorCodes.IntelligenceEnvelopeKeyUnknown)
        {
            transportKeys.Invalidate();
            return await SendWithKeyAsync(await transportKeys.GetAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (WinoAccountApiException exception) when (exception.ErrorCode == ApiErrorCodes.IntelligenceEnvelopeKeyUnknown)
        {
            transportKeys.Invalidate();
            return await SendWithKeyAsync(await transportKeys.GetAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }

        async Task<MailFlowCheckedResult> SendWithKeyAsync(ContentEncryptionPublicKey transportKey)
        {
            var plaintext = JsonSerializer.SerializeToUtf8Bytes(input, MailFlowJsonContext.Default.MailFlowInput);
            EncryptedContentEnvelope? envelope = null;
            byte[] encoded;
            try
            {
                envelope = new PemContentEnvelopeEncryptor(transportKey).Encrypt(
                    plaintext,
                    new ContentEnvelopeContext(winoUserId, mailboxId, MailFlowRoutes.Request(mailboxId)),
                    Guid.NewGuid(),
                    DateTimeOffset.UtcNow);
                encoded = ContentEnvelopeBinaryCodec.Encode(envelope);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
                if (envelope is not null)
                {
                    CryptographicOperations.ZeroMemory(envelope.WrappedKey);
                    CryptographicOperations.ZeroMemory(envelope.Nonce);
                    CryptographicOperations.ZeroMemory(envelope.Tag);
                    CryptographicOperations.ZeroMemory(envelope.Ciphertext);
                }
            }

            MailFlowResponseDto response;
            try
            {
                response = await api.SendMailFlowAsync(
                    mailboxId,
                    new MailFlowRequest(resultKey.KeyId, resultKey.PublicKeyPem, encoded),
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encoded);
            }

            var bytes = await resultKeys.DecryptAsync(
                resultKey.KeyId, response.Envelope, mailboxId, MailFlowRoutes.Result(mailboxId, response.RequestId), cancellationToken).ConfigureAwait(false);
            try
            {
                return MailFlowResultValidator.Check(bytes, context);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
    }
}
