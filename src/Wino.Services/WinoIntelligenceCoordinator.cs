#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Ai;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Organizations;
using Wino.Core.Domain.Models.SemanticIndexing;
using Wino.Mail.Api.Contracts.Ai;
using Wino.Mail.Api.Contracts.Common;
using Wino.Mail.Contracts.Intelligence;
using Wino.Services.Extensions;
using Wino.Core.Domain.Messaging.UI;
using Wino.Services.Interfaces;
using Wino.Mail.Contracts.Content;
using Wino.Services.ContentProcessing;

namespace Wino.Services;

public sealed partial class WinoIntelligenceCoordinator : IWinoIntelligenceCoordinator, IDisposable
{
    private readonly IWinoAccountProfileService _profileService;
    private readonly IMessenger _messenger;
    private readonly IWinoAccountApiClient _apiClient;
    private readonly IMailIntelligenceCoordinator _mailIntelligenceCoordinator;
    private readonly IIntelligenceMessageContextResolver _messageResolver;
    private readonly IMailIntelligenceStore _localStore;
    private readonly IMimeFileService _mimeFileService;
    private readonly IMailService _mailService;
    private readonly IAccountService _accountService;
    private readonly IWinoRequestDelegator _requestDelegator;
    private readonly ITranslationService _translationService;
    private readonly IPreferencesService _preferencesService;
    private readonly IWinoLogger _logger;
    private readonly IMailContentProjector _contentProjector;
    private readonly IWinoAccountIntelligenceSnapshotService? _accountSnapshotService;
    private readonly IOrganizationPolicyProvider? _organizationPolicy;
    private readonly ConcurrentDictionary<Guid, PendingRequest> _requests = new();

    public WinoIntelligenceCoordinator(
        IWinoAccountProfileService profileService,
        IWinoAccountApiClient apiClient,
        IMailIntelligenceCoordinator mailIntelligenceCoordinator,
        IIntelligenceMessageContextResolver messageResolver,
        IMailIntelligenceStore localStore,
        IMimeFileService mimeFileService,
        IMailService mailService,
        IAccountService accountService,
        IWinoRequestDelegator requestDelegator,
        ITranslationService translationService,
        IPreferencesService preferencesService,
        IWinoLogger logger,
        IMailContentProjector contentProjector,
        IMessenger messenger,
        IWinoAccountIntelligenceSnapshotService? accountSnapshotService = null,
        IOrganizationPolicyProvider? organizationPolicy = null)
    {
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
        _profileService = profileService;
        _apiClient = apiClient;
        _mailIntelligenceCoordinator = mailIntelligenceCoordinator;
        _messageResolver = messageResolver;
        _localStore = localStore;
        _mimeFileService = mimeFileService;
        _mailService = mailService;
        _accountService = accountService;
        _requestDelegator = requestDelegator;
        _translationService = translationService;
        _preferencesService = preferencesService;
        _logger = logger;
        _contentProjector = contentProjector;
        _accountSnapshotService = accountSnapshotService;
        _organizationPolicy = organizationPolicy;

        _messenger.Register<WinoIntelligenceAccessChanged>(this, static (recipient, _) =>
            ((WinoIntelligenceCoordinator)recipient).InvalidateAccess());
        _messenger.Register<WinoAccountSignedInMessage>(this, static (recipient, _) =>
            ((WinoIntelligenceCoordinator)recipient).InvalidateAccessAndNotify());
        _messenger.Register<WinoAccountSignedOutMessage>(this, static (recipient, _) =>
            ((WinoIntelligenceCoordinator)recipient).InvalidateAccessAndNotify());
        _messenger.Register<WinoAccountProfileUpdatedMessage>(this, static (recipient, _) =>
            ((WinoIntelligenceCoordinator)recipient).InvalidateAccessAndNotify());
    }

    public async Task<WinoIntelligenceSnapshot> GetSnapshotAsync(
        WinoIntelligenceContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var metadata = context.IntelligenceMetadata;

            AccessSnapshot access;
            try
            {
                access = await GetAccessAsync(context, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.CaptureException(exception, "LoadWinoIntelligenceAccess");
                access = AccessSnapshot.None;
            }

            if (!access.HasAiPack)
            {
                return WinoIntelligenceSnapshot.Hidden;
            }

            var isSupportedProvider = context.ProviderType is MailProviderType.Outlook or MailProviderType.Gmail or MailProviderType.IMAP4 or MailProviderType.POP3;
            var candidate = access.HasIntelligenceConsent && isSupportedProvider
                ? await _messageResolver.FindCandidateAsync(context.LocalAccountId, context.MessageId, cancellationToken).ConfigureAwait(false)
                : null;
            var processingAvailable = access.CanConsumeQuota &&
                                      access.HasIntelligenceConsent &&
                                      context.IsSemanticIndexingEnabled &&
                                      candidate is not null &&
                                      isSupportedProvider;
            var state = processingAvailable
                ? await _mailIntelligenceCoordinator.GetMessageStateAsync(context.LocalAccountId, context.MessageId, cancellationToken).ConfigureAwait(false)
                : MailMessageIntelligenceState.Unsupported;

            var language = ResolveSummaryLanguage();
            var inference = context.InferenceProjection ??
                            _contentProjector.Project(context.Html, MailContentProjectionProfile.Inference).Projection;
            var cachedSummary = access.HasIntelligenceConsent
                ? await _mimeFileService.GetSummaryTextAsync(
                    context.LocalAccountId,
                    context.FileId,
                    CreateSummaryCacheKey(inference, language),
                    cancellationToken).ConfigureAwait(false)
                : string.Empty;
            // The header is the entry point for consent, processing, and on-demand actions. An
            // account that owns the add-on must retain that entry point even before consent or
            // semantic indexing is enabled.
            var visible = access.HasAiPack;
            return new WinoIntelligenceSnapshot(
                visible,
                access.CanConsumeQuota && access.HasIntelligenceConsent,
                access.CanConsumeQuota && access.HasIntelligenceConsent,
                processingAvailable,
                state,
                access.MailboxId,
                candidate?.RemoteMessageId,
                metadata,
                string.IsNullOrWhiteSpace(cachedSummary) ? null : cachedSummary);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "LoadWinoIntelligenceSnapshot");
            return WinoIntelligenceSnapshot.Hidden;
        }
    }

    public async Task RequestProcessingAsync(WinoIntelligenceContext context, CancellationToken cancellationToken = default)
    {
        var snapshot = await GetSnapshotAsync(context, cancellationToken).ConfigureAwait(false);
        if (!snapshot.IsProcessingAvailable)
            throw new InvalidOperationException(WinoAccountApiErrorTranslator.IntelligenceConsentRequiredCode);
        await _mailIntelligenceCoordinator.ProcessMessageAsync(context.LocalAccountId, context.MessageId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Summaries follow the language chosen in Wino Intelligence settings. When the user has not
    /// chosen one, they follow the app display language.
    /// </summary>
    private string ResolveSummaryLanguage()
    {
        var preferredLanguage = _preferencesService.AiSummarizeLanguageCode;

        return !string.IsNullOrWhiteSpace(preferredLanguage)
            ? preferredLanguage
            : _translationService.CurrentLanguageModel?.Code ?? "en-US";
    }

    public Task<WinoIntelligenceOperationResult<string>> SummarizeAsync(
        WinoIntelligenceContext context,
        Guid requestId,
        CancellationToken cancellationToken = default)
        => RunAsync(context, requestId, async token =>
        {
            var snapshot = await GetSnapshotAsync(context, token).ConfigureAwait(false);
            if (!snapshot.IsSummaryAvailable)
                throw new InvalidOperationException(WinoAccountApiErrorTranslator.IntelligenceConsentRequiredCode);
            var language = ResolveSummaryLanguage();
            var projection = context.InferenceProjection ??
                             _contentProjector.Project(context.Html, MailContentProjectionProfile.Inference).Projection;
            var cacheKey = CreateSummaryCacheKey(projection, language);
            var cached = await _mimeFileService.GetSummaryTextAsync(context.LocalAccountId, context.FileId, cacheKey, token).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(cached))
                return cached;
            var summarySegments = CreateSummarySegments(projection.Segments);
            if (summarySegments.Count == 0)
                throw new InvalidOperationException(ApiErrorCodes.AiHtmlEmpty);
            var response = await _profileService.SummarizeAsync(summarySegments, language, token).ConfigureAwait(false);
            var summary = RequireSummary(response, "Summary request failed.");
            await _mimeFileService.SaveSummaryTextAsync(context.LocalAccountId, context.FileId, cacheKey, summary, token).ConfigureAwait(false);
            return summary;
        }, cancellationToken);

    public Task<WinoIntelligenceOperationResult<MailTranslationResult>> TranslateAsync(
        WinoIntelligenceContext context,
        Guid requestId,
        string? sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken = default)
        => RunAsync(context, requestId, async token =>
        {
            var snapshot = await GetSnapshotAsync(context, token).ConfigureAwait(false);
            if (!snapshot.IsTranslateAvailable)
                throw new InvalidOperationException(WinoAccountApiErrorTranslator.IntelligenceConsentRequiredCode);
            var projection = context.TranslationProjection ??
                             _contentProjector.Project(context.Html, MailContentProjectionProfile.Translation).Projection;
            var cacheKey = CreateTranslationCacheKey(projection, sourceLanguage, targetLanguage);
            var cached = await _mimeFileService.GetTranslationMapJsonAsync(context.LocalAccountId, context.FileId, cacheKey, token).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(cached))
            {
                var cachedResult = JsonSerializer.Deserialize(cached, WinoIntelligenceJsonContext.Default.MailTranslationResult);
                if (cachedResult is not null)
                    return cachedResult;
            }
            var response = await _profileService.TranslateAsync(projection.Segments, sourceLanguage, targetLanguage, token).ConfigureAwait(false);
            var translated = RequireTranslation(response, "Translation request failed.");
            await _mimeFileService.SaveTranslationMapJsonAsync(
                context.LocalAccountId,
                context.FileId,
                cacheKey,
                JsonSerializer.Serialize(translated, WinoIntelligenceJsonContext.Default.MailTranslationResult),
                token).ConfigureAwait(false);
            return translated;
        }, cancellationToken);

    public async Task<bool> IsDraftRewriteAvailableAsync(Guid localAccountId, CancellationToken cancellationToken = default)
    {
        try
        {
            return IsRewriteEligible(await GetAccessAsync(localAccountId, cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "LoadDraftRewriteAccess");
            return false;
        }
    }

    public Task<WinoIntelligenceOperationResult<string>> RewriteDraftAsync(
        Guid localAccountId,
        Guid requestId,
        string html,
        string mode,
        CancellationToken cancellationToken = default)
        => RunAsync(CreateDraftContentKey(localAccountId), requestId, async token =>
        {
            if (!IsRewriteEligible(await GetAccessAsync(localAccountId, token).ConfigureAwait(false)))
                throw new InvalidOperationException(WinoAccountApiErrorTranslator.IntelligenceConsentRequiredCode);
            if (string.IsNullOrWhiteSpace(mode))
                throw new InvalidOperationException(ApiErrorCodes.ValidationFailed);
            if (string.IsNullOrWhiteSpace(html))
                throw new InvalidOperationException(ApiErrorCodes.AiHtmlEmpty);

            // The API rewrites text and drops images, so inline image data would only count
            // against the size limit.
            html = MailContentProjectorExtensions.RemoveEmbeddedImageData(html);

            // A draft is sent whole, quoted history included, so the model can leave that history
            // alone. Cutting it to fit would silently drop part of the user's message.
            if (html.Length > DraftRewriteLimits.MaximumHtmlLength)
                throw new InvalidOperationException(ApiErrorCodes.AiHtmlTooLarge);

            var response = await _profileService.RewriteAsync(html, mode, RewriteContexts.Composing, token).ConfigureAwait(false);
            return RequireRewrite(response, "Rewrite request failed.");
        }, cancellationToken);

    /// <summary>Content key used to correlate and cancel draft rewrites for one account.</summary>
    public static string CreateDraftContentKey(Guid localAccountId) => $"draft:{localAccountId:N}";

    /// <summary>The same gate summarize and translate use.</summary>
    private static bool IsRewriteEligible(AccessSnapshot access)
        => access.HasAiPack && access.CanConsumeQuota && access.HasIntelligenceConsent;

    public void CancelRequest(Guid requestId)
    {
        if (_requests.TryGetValue(requestId, out var pending))
            pending.Cancellation.Cancel();
    }

    public void CancelContext(string contentKey)
    {
        foreach (var request in _requests.Where(x => string.Equals(x.Value.ContentKey, contentKey, StringComparison.Ordinal)).ToArray())
            request.Value.Cancellation.Cancel();
    }

    public void InvalidateAccess()
    {
        _ = Task.CompletedTask;
    }

    private void InvalidateAccessAndNotify()
    {
        InvalidateAccess();
        _messenger.Send(new WinoIntelligenceAccessChanged());
    }

    public void Dispose()
    {
        _messenger.UnregisterAll(this);
        foreach (var request in _requests.Values)
            request.Cancellation.Cancel();
    }

    private Task<AccessSnapshot> GetAccessAsync(WinoIntelligenceContext context, CancellationToken cancellationToken)
        => GetAccessAsync(context.LocalAccountId, cancellationToken);

    private async Task<AccessSnapshot> GetAccessAsync(Guid localAccountId, CancellationToken cancellationToken)
    {
        // Reader initialization must stay local. Authentication refreshes and entitlement API calls
        // are explicit account/intelligence-management operations, never a side effect of opening mail.
        var winoAccount = await _profileService.GetActiveAccountAsync().ConfigureAwait(false);
        if (winoAccount is null)
            return AccessSnapshot.None;

        var entitlement = _accountSnapshotService is null
            ? null
            : await _accountSnapshotService.GetEntitlementAsync(cancellationToken).ConfigureAwait(false);
        if (entitlement is not null && !entitlement.CanAccessSurfaces)
            return AccessSnapshot.None;

        if (_accountSnapshotService is not null)
        {
            var accountSnapshot = await _accountSnapshotService.GetCachedAsync(winoAccount.Id, cancellationToken).ConfigureAwait(false);
            if (accountSnapshot is not null)
            {
                if (accountSnapshot.Billing?.AiPack.HasAccess != true)
                    return AccessSnapshot.None;

                // The mailbox id comes from the local access record now, because the
                // account snapshot no longer caches a server-side mailbox list.
                var localAccess = await LoadAccessSnapshotAsync(localAccountId, cancellationToken).ConfigureAwait(false);
                var hasConsent = accountSnapshot.Consent is { } consent && IsCurrent(consent);
                return new(true, hasConsent, localAccess?.MailboxId, entitlement?.CanConsumeQuota ?? true);
            }
        }

        // A cache miss intentionally means no access.
        var persisted = await LoadAccessSnapshotAsync(localAccountId, cancellationToken).ConfigureAwait(false);
        if (persisted is not null && persisted.WinoAccountId == winoAccount.Id)
            return new(persisted.HasAiPack, persisted.HasIntelligenceConsent, persisted.MailboxId,
                entitlement?.CanConsumeQuota ?? persisted.HasAiPack);

        return AccessSnapshot.None;
    }

    private Task<WinoIntelligenceOperationResult<T>> RunAsync<T>(
        WinoIntelligenceContext context,
        Guid requestId,
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
        => RunAsync(context.ContentKey, requestId, action, cancellationToken);

    private async Task<WinoIntelligenceOperationResult<T>> RunAsync<T>(
        string contentKey,
        Guid requestId,
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        CancelRequest(requestId);
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pending = new PendingRequest(contentKey, linked);
        _requests[requestId] = pending;
        try
        {
            var value = await action(linked.Token).ConfigureAwait(false);
            return new(requestId, contentKey, value, false, null);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            return new(requestId, contentKey, default, true, null);
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "ExecuteWinoIntelligenceAction");
            if (exception is WinoAccountApiException limit && OrganizationIntelligenceTexts.IsLimitReached(limit.ErrorCode))
                _accountSnapshotService?.ReportOrganizationLimit(limit.ErrorReason);
            return new(requestId, contentKey, default, false, exception is WinoAccountApiException apiException
                ? WinoAccountApiErrorTranslator.Translate(apiException.ErrorCode, _organizationPolicy?.Current.IntelligenceAllowanceResetsUtc)
                : WinoAccountApiErrorTranslator.Translate(exception.Message));
        }
        finally
        {
            if (_requests.TryGetValue(requestId, out var current) && ReferenceEquals(current, pending))
                _requests.TryRemove(requestId, out _);
            linked.Dispose();
        }
    }

    private static string RequireSummary(ApiEnvelope<AiSummaryResultDto> response, string fallback)
        => response.IsSuccess && response.Result is not null && !string.IsNullOrWhiteSpace(response.Result.Text)
            ? response.Result.Text
            : throw Failure(response.ErrorCode, response.Message, fallback);

    private static MailTranslationResult RequireTranslation(ApiEnvelope<AiTranslationResultDto> response, string fallback)
        => response.IsSuccess && response.Result is not null &&
           !string.IsNullOrWhiteSpace(response.Result.DetectedSourceLanguage) &&
           response.Result.Translations.Count > 0
            ? new MailTranslationResult(response.Result.DetectedSourceLanguage, response.Result.Translations)
            : throw Failure(response.ErrorCode, response.Message, fallback);

    private static string RequireRewrite(ApiEnvelope<AiTextResultDto> response, string fallback)
        => response.IsSuccess && response.Result is not null && !string.IsNullOrWhiteSpace(response.Result.Html)
            ? response.Result.Html
            : throw Failure(response.ErrorCode, response.Message, fallback);

    /// <summary>The envelope has no reason header; an organization limit names its reason in the message.</summary>
    private static InvalidOperationException Failure(string? errorCode, string? message, string fallback)
        => errorCode is { } code && OrganizationIntelligenceTexts.IsLimitReached(code)
            ? new WinoAccountApiException(code) { ErrorReason = OrganizationIntelligenceTexts.ParseReason(message) }
            : new InvalidOperationException(errorCode ?? fallback);

    private static string CreateSummaryCacheKey(MailContentProjection projection, string language)
        => $"{projection.Version}-{projection.ContentHash}-{language}";

    private static IReadOnlyList<MailContentSegment> CreateSummarySegments(IReadOnlyList<MailContentSegment> segments)
    {
        const int maximumSegmentLength = 10_000;
        const int maximumTotalLength = 120_000;
        var output = new List<MailContentSegment>();
        var remaining = maximumTotalLength;
        foreach (var segment in segments)
        {
            var text = ProtectedProjectionMarker().Replace(segment.Text, string.Empty).Trim();
            while (text.Length > 0 && remaining > 0 && output.Count < 500)
            {
                var length = Math.Min(Math.Min(text.Length, maximumSegmentLength), remaining);
                if (length < text.Length)
                {
                    var split = text.LastIndexOfAny(['\r', '\n', ' '], length - 1, length);
                    if (split >= length / 2)
                        length = split + 1;
                }
                var chunk = text[..length].Trim();
                text = text[length..].TrimStart();
                if (chunk.Length == 0)
                    continue;
                output.Add(new MailContentSegment(
                    $"s{output.Count + 1:000000}",
                    MailContentSection.CurrentMessage,
                    segment.Kind,
                    chunk));
                remaining -= chunk.Length;
            }
            if (remaining == 0 || output.Count == 500)
                break;
        }
        return output;
    }

    [GeneratedRegex(@"⟦/?[ip]\d+⟧", RegexOptions.CultureInvariant)]
    private static partial Regex ProtectedProjectionMarker();

    private static string CreateTranslationCacheKey(MailContentProjection projection, string? sourceLanguage, string targetLanguage)
        => $"{projection.Version}-{projection.ContentHash}-{sourceLanguage ?? "detect"}-{targetLanguage}-gpt5mini-v1";

    private static bool IsCurrent(IntelligenceConsentDto consent)
        => consent.Status == ConsentStatuses.Active && consent.AcceptedPolicyVersion == consent.CurrentPolicyVersion;

    private static DateTimeOffset ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => new DateTimeOffset(value),
        DateTimeKind.Local => new DateTimeOffset(value.ToUniversalTime()),
        _ => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)),
    };

    private async Task<LocalIntelligenceAccessSnapshot?> LoadAccessSnapshotAsync(
        Guid localAccountId, CancellationToken cancellationToken)
    {
        var access = await _localStore.GetAccessAsync(localAccountId, cancellationToken).ConfigureAwait(false);
        if (access is not { } value)
        {
            return null;
        }

        return new LocalIntelligenceAccessSnapshot(
            localAccountId,
            Guid.Empty,
            value.HasAiPack,
            value.HasConsent,
            value.MailboxId == Guid.Empty ? null : value.MailboxId,
            DateTimeOffset.UtcNow);
    }

    private sealed record PendingRequest(string ContentKey, CancellationTokenSource Cancellation);
    private sealed record AccessSnapshot(bool HasAiPack, bool HasIntelligenceConsent, Guid? MailboxId, bool CanConsumeQuota)
    {
        public static AccessSnapshot None { get; } = new(false, false, null, false);
    }
}
