#nullable enable
using System;
using System.Collections.Generic;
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

/// <summary>One mail of a batch: its input and the chain and thread numbers the server orders and carries it by.</summary>
public sealed record MailFlowBatchMailInput(MailFlowInput Input, int Chain, int Thread);

/// <summary>One mail's answer, in the order the server sent it.</summary>
/// <param name="Index">The mail's position in the batch.</param>
/// <param name="Status">One of <see cref="MailFlowBatchStatuses"/>.</param>
/// <param name="Checked">Done only: the checked result.</param>
/// <param name="OpenedItemIds">Done only: the server's id of each item the kept result opens, by action id.</param>
/// <param name="ChainItemIds">The ids the answer was allowed to name: the ones sent with the mail and those opened earlier in its chain.</param>
public sealed record MailFlowBatchMailResult(
    int Index,
    string Status,
    string? ErrorCode,
    MailFlowCheckedResult? Checked,
    IReadOnlyDictionary<string, string> OpenedItemIds,
    IReadOnlySet<string> ChainItemIds);

public enum MailFlowBatchEnd
{
    /// <summary>The done frame arrived and its count matched the result frames received.</summary>
    Done,

    /// <summary>The server stopped the batch with an error frame.</summary>
    Error,

    /// <summary>The response ended without a done or error frame: the connection dropped.</summary>
    Truncated,

    /// <summary>A frame was out of sequence, did not decrypt, was not an item or named a wrong mail. The rest is not read.</summary>
    Refused,
}

public sealed record MailFlowBatchOutcome(MailFlowBatchEnd End, int Results, string? ErrorCode = null);

/// <summary>
/// One mail flow batch: each mail's input is encrypted to the server transport key and bound to the batch route; the
/// streamed answers are opened with the device result key under their frame route, and each result is checked by
/// <see cref="MailFlowResultValidator"/> before the caller sees it.
/// </summary>
public sealed class MailFlowClient(
    IWinoAccountApiClient api,
    IIntelligenceResultKeyStore resultKeys,
    IntelligenceTransportKeyProvider transportKeys)
{
    /// <param name="onMail">Called once per mail, in frame order, before the next frame is read.</param>
    public async Task<MailFlowBatchOutcome> SendBatchAsync(
        Guid winoUserId,
        Guid mailboxId,
        IReadOnlyList<MailFlowBatchMailInput> mails,
        Func<MailFlowBatchMailResult, CancellationToken, Task> onMail,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mails);
        if (mails.Count == 0)
            return new MailFlowBatchOutcome(MailFlowBatchEnd.Done, 0);

        var resultKey = await resultKeys.GetActiveKeyAsync(winoUserId, cancellationToken).ConfigureAwait(false)
            ?? await resultKeys.GetOrCreateAsync(winoUserId, cancellationToken).ConfigureAwait(false);

        try
        {
            return await SendWithKeyAsync(await transportKeys.GetAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsKeyUnknown(exception))
        {
            transportKeys.Invalidate();
            return await SendWithKeyAsync(await transportKeys.GetAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }

        async Task<MailFlowBatchOutcome> SendWithKeyAsync(ContentEncryptionPublicKey transportKey)
        {
            var batchId = Guid.NewGuid();
            var encoded = new List<MailFlowBatchMail>(mails.Count);
            try
            {
                foreach (var mail in mails)
                    encoded.Add(new MailFlowBatchMail(mail.Chain, mail.Thread, Encrypt(transportKey, mail.Input)));

                var frames = api.StreamMailFlowBatchAsync(
                    mailboxId,
                    new MailFlowBatchRequest(batchId, resultKey.KeyId, resultKey.PublicKeyPem, encoded),
                    cancellationToken);
                return await ConsumeAsync(frames, batchId, resultKey.KeyId).ConfigureAwait(false);
            }
            finally
            {
                foreach (var mail in encoded)
                    CryptographicOperations.ZeroMemory(mail.Envelope);
            }
        }

        byte[] Encrypt(ContentEncryptionPublicKey transportKey, MailFlowInput input)
        {
            var plaintext = JsonSerializer.SerializeToUtf8Bytes(input, MailFlowJsonContext.Default.MailFlowInput);
            EncryptedContentEnvelope? envelope = null;
            try
            {
                envelope = new PemContentEnvelopeEncryptor(transportKey).Encrypt(
                    plaintext,
                    new ContentEnvelopeContext(winoUserId, mailboxId, MailFlowBatchRoutes.Request(mailboxId)),
                    Guid.NewGuid(),
                    DateTimeOffset.UtcNow);
                return ContentEnvelopeBinaryCodec.Encode(envelope);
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
        }

        async Task<MailFlowBatchOutcome> ConsumeAsync(IAsyncEnumerable<MailFlowBatchFrameDto> frames, Guid batchId, string keyId)
        {
            var expected = 0;
            var answered = new HashSet<int>();
            var chainOpened = new Dictionary<int, HashSet<string>>();
            try
            {
                await foreach (var frame in frames.WithCancellation(cancellationToken).ConfigureAwait(false))
                {
                    switch (frame.Type)
                    {
                        case MailFlowBatchFrameTypes.Heartbeat:
                            continue;
                        case MailFlowBatchFrameTypes.Done:
                            return new MailFlowBatchOutcome(frame.Sequence == expected ? MailFlowBatchEnd.Done : MailFlowBatchEnd.Refused, expected);
                        case MailFlowBatchFrameTypes.Error:
                            return new MailFlowBatchOutcome(MailFlowBatchEnd.Error, expected, frame.ErrorCode);
                        case MailFlowBatchFrameTypes.Result:
                            break;
                        default:
                            continue;
                    }

                    if (frame.Sequence != expected || frame.Envelope is not { Length: > 0 } envelope)
                        return new MailFlowBatchOutcome(MailFlowBatchEnd.Refused, expected);

                    byte[] plaintext;
                    try
                    {
                        plaintext = await resultKeys.DecryptAsync(
                            keyId, envelope, mailboxId, MailFlowBatchRoutes.Result(mailboxId, batchId, frame.Sequence), cancellationToken).ConfigureAwait(false);
                    }
                    catch (IntelligenceResultKeyLostException) when (expected > 0)
                    {
                        return new MailFlowBatchOutcome(MailFlowBatchEnd.Refused, expected);
                    }

                    MailFlowBatchMailResult? result;
                    try
                    {
                        result = Read(plaintext, answered, chainOpened);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(plaintext);
                    }

                    if (result is null)
                        return new MailFlowBatchOutcome(MailFlowBatchEnd.Refused, expected);

                    expected++;
                    await onMail(result, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (WinoAccountApiException exception) when (exception.IsServiceUnavailable && expected > 0)
            {
                // The connection dropped mid-stream; what was applied stays.
            }

            return new MailFlowBatchOutcome(MailFlowBatchEnd.Truncated, expected);
        }

        MailFlowBatchMailResult? Read(byte[] plaintext, HashSet<int> answered, Dictionary<int, HashSet<string>> chainOpened)
        {
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(plaintext);
            }
            catch (JsonException)
            {
                return null;
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("index", out var indexElement) || !indexElement.TryGetInt32(out var index)
                    || index < 0 || index >= mails.Count || !answered.Add(index)
                    || !root.TryGetProperty("status", out var statusElement) || statusElement.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                var status = statusElement.GetString();
                var errorCode = root.TryGetProperty("errorCode", out var codeElement) && codeElement.ValueKind == JsonValueKind.String ? codeElement.GetString() : null;
                var mail = mails[index];
                if (!chainOpened.TryGetValue(mail.Chain, out var opened))
                    chainOpened[mail.Chain] = opened = new HashSet<string>(StringComparer.Ordinal);

                var allowed = new HashSet<string>((mail.Input.OpenItems ?? []).Select(static item => item.Id), StringComparer.Ordinal);
                allowed.UnionWith(opened);
                var none = new Dictionary<string, string>(StringComparer.Ordinal);

                if (status is MailFlowBatchStatuses.NotProcessed or MailFlowBatchStatuses.Failed)
                    return new MailFlowBatchMailResult(index, status, errorCode, null, none, allowed);

                if (status != MailFlowBatchStatuses.Done || !root.TryGetProperty("result", out var resultElement))
                    return null;

                var context = new MailFlowCheckContext(
                    (mail.Input.Links ?? []).Select(static link => link.Number).ToHashSet(),
                    allowed,
                    mail.Input.Folder,
                    mail.Input.Mail.IsOutgoing);
                var checkedResult = MailFlowResultValidator.Check(resultElement, context);

                var ids = new Dictionary<string, string>(StringComparer.Ordinal);
                var opens = checkedResult.Result?.Items.OfType<MailFlowOpenItemOperation>().Select(static open => open.ActionId).ToHashSet(StringComparer.Ordinal)
                    ?? [];
                if (root.TryGetProperty("opened", out var openedElement) && openedElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var entry in openedElement.EnumerateArray())
                    {
                        if (entry.ValueKind == JsonValueKind.Object
                            && entry.TryGetProperty("actionId", out var actionElement) && actionElement.ValueKind == JsonValueKind.String
                            && entry.TryGetProperty("itemId", out var itemElement) && itemElement.ValueKind == JsonValueKind.String
                            && actionElement.GetString() is { } actionId && itemElement.GetString() is { } itemId
                            && opens.Contains(actionId) && IsItemId(itemId) && !allowed.Contains(itemId) && !ids.ContainsValue(itemId))
                        {
                            ids.TryAdd(actionId, itemId);
                        }
                    }
                }

                opened.UnionWith(ids.Values);
                return new MailFlowBatchMailResult(index, status, null, checkedResult, ids, allowed);
            }
        }
    }

    private static bool IsItemId(string value)
        => value.Length == 32 && value.All(static c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool IsKeyUnknown(Exception exception)
        => exception is InvalidOperationException { Message: ApiErrorCodes.IntelligenceEnvelopeKeyUnknown }
           || exception is WinoAccountApiException { ErrorCode: ApiErrorCodes.IntelligenceEnvelopeKeyUnknown };
}
