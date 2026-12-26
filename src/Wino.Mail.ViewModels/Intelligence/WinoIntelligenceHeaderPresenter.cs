#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Ai;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.Reader;
using Wino.Core.Domain.Models.SemanticIndexing;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using Wino.Mail.Controls.Core.IntelligenceTileBar;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Services.Extensions;
using Wino.Core.Domain.Messaging.UI;
using Wino.Services.Interfaces;
using Wino.Mail.Contracts.Content;
using Wino.Services.ContentProcessing;
using Wino.Services.LocalAi;

namespace Wino.Mail.ViewModels.Intelligence;

/// <summary>
/// Orchestrates the Wino Intelligence header of the reading pane: the intelligence context of the
/// rendered message, the coordinator snapshot, summary, processing and translation requests.
/// The platform header binds to the state below and forwards user actions to the commands.
/// </summary>
/// <remarks>
/// Every asynchronous result is checked against the current content key, so a late response for
/// a previous message never reaches the header. Call <see cref="Attach"/> while the reader is on
/// screen and <see cref="Detach"/> when it leaves.
/// </remarks>
public sealed partial class WinoIntelligenceHeaderPresenter : ObservableObject, IDisposable,
    IRecipient<MailIntelligenceJobChanged>,
    IRecipient<WinoIntelligenceAccessChanged>,
    IRecipient<WinoIntelligenceEntitlementChanged>,
    IRecipient<IntelligenceMetadataChanged>,
    IRecipient<IntelligenceVisibilityChanged>
{
    private readonly IWinoIntelligenceCoordinator _intelligenceCoordinator;
    private readonly IMailService _mailService;
    private readonly IClipboardService _clipboardService;
    private readonly IPreferencesService _preferencesService;
    private readonly IMailDialogService _dialogService;
    private readonly IMailContentProjector _contentProjector;
    private readonly IDispatcher _dispatcher;
    private readonly IDeviceAiService _deviceAi;
    private readonly IExternalLauncher _externalLauncher;
    private readonly HashSet<Guid> _liveFeatureRequestIds = [];

    private string _currentRenderedHtml = string.Empty;
    private string _subject = string.Empty;
    private string _sender = string.Empty;
    private DateTime _creationDate;
    private MailContentProjectionResult? _translationProjection;
    private MailContentProjection? _inferenceProjection;
    private IReadOnlyDictionary<string, string>? _translationMap;
    private string? _translationMapLanguagePair;
    private string? _translationLanguage;
    private string? _readerCode;
    private MailItemViewModel? _currentMailItem;
    private WinoIntelligenceContext? _intelligenceContext;
    private WinoIntelligenceSnapshot? _intelligenceSnapshot;
    private CancellationTokenSource? _intelligenceContextCancellation;
    private Guid? _translationRequestId;
    private Guid? _summaryRequestId;
    private bool _isAttached;
    private bool _isDisposed;

    private readonly IMessenger _messenger;

    public WinoIntelligenceHeaderPresenter(IWinoIntelligenceCoordinator intelligenceCoordinator,
                                           IMailService mailService,
                                           IClipboardService clipboardService,
                                           IPreferencesService preferencesService,
                                           IMailDialogService dialogService,
                                           IMailContentProjector contentProjector,
                                           IDispatcher dispatcher,
                                           IMessenger messenger,
                                           IDeviceAiService deviceAi,
                                           IExternalLauncher externalLauncher)
    {
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
        _intelligenceCoordinator = intelligenceCoordinator;
        _mailService = mailService;
        _clipboardService = clipboardService;
        _preferencesService = preferencesService;
        _dialogService = dialogService;
        _contentProjector = contentProjector;
        _dispatcher = dispatcher;
        _deviceAi = deviceAi;
        _externalLauncher = externalLauncher;

        TranslationLanguages = new[]
        {
            new WinoIntelligenceLanguageOption(string.Empty, Translator.WinoIntelligence_DetectLanguage),
        }.Concat(AiActionCatalog.GetTranslateLanguageOptions()
            .Select(x => new WinoIntelligenceLanguageOption(x.Code, x.Label))).ToArray();
        SelectedSourceLanguage = string.Empty;
        SelectedTargetLanguage = _preferencesService.AiDefaultTranslationLanguageCode;
    }

    #region State

    /// <summary>Whether the header is shown. Starts hidden until the access snapshot allows it.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    /// <summary>Identifies the message the header state belongs to. A new key resets feature state.</summary>
    [ObservableProperty]
    public partial string ContentKey { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRequestProcessing))]
    public partial WinoIntelligenceProcessingState ProcessingState { get; set; } = WinoIntelligenceProcessingState.NotProcessed;

    [ObservableProperty]
    public partial bool IsSummaryAvailable { get; set; }

    [ObservableProperty]
    public partial bool IsTranslateAvailable { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRequestProcessing))]
    public partial bool IsProcessingAvailable { get; set; }

    /// <summary>Briefing headline of the message, empty when hidden by the indicator settings.</summary>
    [ObservableProperty]
    public partial string BriefingFactText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DeadlineText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DeadlineDetailText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VerificationCode { get; set; } = string.Empty;

    /// <summary>False on a head that shows the on-device model's code in its suggestion strip, apart from this header.</summary>
    public bool OffersLocalCode { get; set; } = true;

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial WinoIntelligenceFeatureState SummaryState { get; set; } = WinoIntelligenceFeatureState.Idle;

    /// <summary>Localized passive metadata tiles of the current message.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<WinoIntelligenceTile>? IntelligenceTiles { get; set; }

    /// <summary>"Detect" followed by the supported translation languages.</summary>
    public IReadOnlyList<WinoIntelligenceLanguageOption> TranslationLanguages { get; }

    /// <summary>Source language code; empty means detect.</summary>
    [ObservableProperty]
    public partial string SelectedSourceLanguage { get; set; }

    [ObservableProperty]
    public partial string SelectedTargetLanguage { get; set; }

    [ObservableProperty]
    public partial bool IsTranslationBusy { get; set; }

    [ObservableProperty]
    public partial bool HasTranslationResult { get; set; }

    [ObservableProperty]
    public partial bool IsTranslationApplied { get; set; }

    [ObservableProperty]
    public partial string TranslationStatusText { get; set; } = string.Empty;

    /// <summary>Whether the reader shows the translated body rather than the original.</summary>
    [ObservableProperty]
    public partial bool IsShowingTranslation { get; set; }

    /// <summary>The name of the language the shown translation was made from, such as "German".</summary>
    [ObservableProperty]
    public partial string TranslatedFromLanguage { get; set; } = string.Empty;

    /// <summary>Why the last translation failed, while <see cref="ReportsErrorsInline"/> is set; empty otherwise.</summary>
    [ObservableProperty]
    public partial string TranslationErrorText { get; set; } = string.Empty;

    /// <summary>Why the last summary failed, read when <see cref="SummaryFailed"/> is raised while <see cref="ReportsErrorsInline"/> is set.</summary>
    public string LastSummaryError { get; private set; } = string.Empty;

    /// <summary>
    /// The host's header shows failures of translation, summary and processing in place, so no info bar is shown for them.
    /// Off by default: the other heads keep the info bar.
    /// </summary>
    public bool ReportsErrorsInline { get; set; }

    /// <summary>Mirrors the header's process button: processing can be requested now.</summary>
    public bool CanRequestProcessing => IsProcessingAvailable
        && ProcessingState is WinoIntelligenceProcessingState.NotProcessed or WinoIntelligenceProcessingState.Failed;

    #endregion

    #region Events

    /// <summary>
    /// Raised when the body must be rendered again, for example after a translation is applied or
    /// removed. The host renders <see cref="ResolveActiveHtml"/> and the returned task completes
    /// once the body is shown.
    /// </summary>
    public event Func<Task>? RerenderRequested;

    /// <summary>Raised when the summary request with the given id produced its text.</summary>
    public event Action<Guid, string>? SummaryCompleted;

    /// <summary>Raised when the summary request with the given id failed or was abandoned.</summary>
    public event Action<Guid>? SummaryFailed;

    #endregion

    #region Lifetime

    /// <summary>Starts receiving intelligence messages.</summary>
    public void Attach()
    {
        if (_isAttached || _isDisposed)
            return;

        _isAttached = true;
        _messenger.Register<MailIntelligenceJobChanged>(this);
        _messenger.Register<WinoIntelligenceAccessChanged>(this);
        _messenger.Register<WinoIntelligenceEntitlementChanged>(this);
        _messenger.Register<IntelligenceMetadataChanged>(this);
        _messenger.Register<IntelligenceVisibilityChanged>(this);
    }

    /// <summary>Stops receiving intelligence messages.</summary>
    public void Detach()
    {
        if (!_isAttached)
            return;

        _isAttached = false;
        _messenger.Unregister<MailIntelligenceJobChanged>(this);
        _messenger.Unregister<WinoIntelligenceAccessChanged>(this);
        _messenger.Unregister<WinoIntelligenceEntitlementChanged>(this);
        _messenger.Unregister<IntelligenceMetadataChanged>(this);
        _messenger.Unregister<IntelligenceVisibilityChanged>(this);
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;

        Detach();
        ClearContext();
        _currentMailItem = null;
        _isDisposed = true;
    }

    #endregion

    #region Inputs

    /// <summary>
    /// Starts a new message: abandons the previous context and shows the passive state of
    /// <paramref name="mailItem"/> while its access snapshot loads.
    /// </summary>
    public void BeginMailItem(MailItemViewModel? mailItem)
    {
        ClearContext();
        _readerCode = null;
        _currentMailItem = mailItem;
        ShowIntelligenceHeaderImmediately(mailItem);
    }

    /// <summary>Forgets the current message without touching the header, for example when the reader goes idle.</summary>
    public void ForgetMailItem()
    {
        _currentMailItem = null;
        _readerCode = null;
    }

    /// <summary>
    /// Takes the one-time code from the reader's own analysis of the shown message, for mail the device has not
    /// labelled yet. A code stored with the local verdict wins.
    /// </summary>
    public void SetReaderInsights(MailReaderInsights? insights)
    {
        _readerCode = LocalMailAction.FindOneTimeCode((insights as AnalyzedReaderInsights)?.Analysis);
        VerificationCode = ResolveVerificationCode(_currentMailItem?.MailCopy?.IntelligenceMetadata);
    }

    /// <summary>
    /// Records the HTML that is about to be rendered and prepares its projections. Any previous
    /// translation belongs to other content and is dropped. HTML too large to project still
    /// renders; it only goes without projections.
    /// </summary>
    public void SetRenderedContent(string? html)
    {
        _currentRenderedHtml = html ?? string.Empty;
        var canProject = MailContentProjectorExtensions.CanProjectRenderedHtml(_currentRenderedHtml);
        _translationProjection = canProject
            ? _contentProjector.Project(_currentRenderedHtml, MailContentProjectionProfile.Translation)
            : null;
        _inferenceProjection = canProject
            ? _contentProjector.Project(_currentRenderedHtml, MailContentProjectionProfile.Inference).Projection
            : null;
        _translationMap = null;
        IsShowingTranslation = false;
    }

    /// <summary>
    /// Builds the intelligence context of the rendered message and loads its snapshot. Calls
    /// <see cref="SetRenderedContent"/> first when <paramref name="html"/> was not recorded yet.
    /// </summary>
    /// <param name="isEncrypted">An encrypted message gets no on-device line, because the line is stored as plain text.</param>
    public Task OnHtmlRendered(string? html, string? subject, string? from, DateTime created, bool isEncrypted = false)
    {
        _isEncrypted = isEncrypted;
        if (!string.Equals(html ?? string.Empty, _currentRenderedHtml, StringComparison.Ordinal))
            SetRenderedContent(html);

        _subject = subject ?? string.Empty;
        _sender = from ?? string.Empty;
        _creationDate = created;
        return LoadIntelligenceContextAsync();
    }

    /// <summary>Drops the rendered content and any translation of it.</summary>
    public void ResetContent()
    {
        _currentRenderedHtml = string.Empty;
        _translationProjection = null;
        _inferenceProjection = null;
        _translationMap = null;
        IsShowingTranslation = false;
    }

    /// <summary>Returns the translated body while a translation is shown, otherwise <paramref name="html"/>.</summary>
    public string ResolveActiveHtml(string html)
        => IsShowingTranslation && _translationProjection is not null && _translationMap is not null
            ? _translationProjection.ApplyTranslations(_translationMap, _translationLanguage)
            : html;

    /// <summary>Loads the coordinator snapshot of the current context again.</summary>
    public async Task RefreshSnapshotAsync()
    {
        var context = _intelligenceContext;
        var cancellation = _intelligenceContextCancellation;
        if (context is null || cancellation is null || cancellation.IsCancellationRequested)
            return;
        try
        {
            var snapshot = await _intelligenceCoordinator.GetSnapshotAsync(context, cancellation.Token);
            if (cancellation.IsCancellationRequested || !ReferenceEquals(context, _intelligenceContext))
                return;
            _intelligenceSnapshot = snapshot;
            ApplyIntelligenceSnapshot(snapshot);
            await UpdateDeviceSummaryAsync(context, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Rebuilds localized tiles and reloads the snapshot after the app language changed.</summary>
    public void OnLanguageChanged()
    {
        _ = _dispatcher.ExecuteOnUIThread(async () =>
        {
            _currentMailItem?.RefreshIntelligenceTiles();
            IntelligenceTiles = _currentMailItem?.IntelligenceTiles;
            await RefreshSnapshotAsync();
        });
    }

    #endregion

    #region Commands

    /// <summary>Requests a summary with a new request id.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task RequestSummaryAsync() => RunSummaryAsync(Guid.NewGuid());

    /// <summary>Cancels the active summary request.</summary>
    [RelayCommand]
    public void CancelSummary()
    {
        if (_summaryRequestId is { } requestId)
            CancelSummaryRequest(requestId);
    }

    /// <summary>
    /// Runs the summary request <paramref name="requestId"/>. Hosts whose header correlates its own
    /// request ids call this directly and complete the header from <see cref="SummaryCompleted"/>
    /// and <see cref="SummaryFailed"/>.
    /// </summary>
    public async Task RunSummaryAsync(Guid requestId)
    {
        _summaryRequestId = requestId;
        SummaryState = WinoIntelligenceFeatureState.Busy;
        SummaryText = string.Empty;

        var context = _intelligenceContext;
        if (context is null)
        {
            FailSummaryRequest(requestId);
            return;
        }
        _liveFeatureRequestIds.Add(requestId);
        var result = await _intelligenceCoordinator.SummarizeAsync(context, requestId);

        _liveFeatureRequestIds.Remove(requestId);
        if (result is null || !IsCurrent(result.ContentKey) || result.IsCanceled)
            return;
        if (!result.IsSuccess)
        {
            ReportFeatureFailure(requestId, result.Error);
            return;
        }
        CompleteSummary(requestId, result.Value ?? string.Empty);
    }

    /// <summary>Cancels the summary request <paramref name="requestId"/>; the summary returns to idle.</summary>
    public void CancelSummaryRequest(Guid requestId)
    {
        if (_summaryRequestId == requestId)
        {
            _summaryRequestId = null;
            SummaryState = WinoIntelligenceFeatureState.Idle;
        }
        _liveFeatureRequestIds.Remove(requestId);
        _intelligenceCoordinator.CancelRequest(requestId);
    }

    /// <summary>Queues the current message for processing.</summary>
    [RelayCommand]
    public async Task RequestProcessingAsync()
    {
        var context = _intelligenceContext;
        if (context is null || !CanRequestProcessing)
            return;
        try
        {
            ProcessingState = WinoIntelligenceProcessingState.Processing;
            await _intelligenceCoordinator.RequestProcessingAsync(context);
            if (!IsCurrent(context.ContentKey))
                return;
            ProcessingState = WinoIntelligenceProcessingState.Processed;
            await RefreshSnapshotAsync();
        }
        catch (Exception exception)
        {
            if (!IsCurrent(context.ContentKey))
                return;
            ProcessingState = WinoIntelligenceProcessingState.Failed;
            if (!ReportsErrorsInline)
                _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, WinoAccountApiErrorTranslator.Translate(exception.Message), InfoBarMessageType.Error);
        }
    }

    /// <summary>
    /// Translates the message into <see cref="SelectedTargetLanguage"/>. With a translation
    /// available this toggles between the original and the translated body instead.
    /// </summary>
    [RelayCommand]
    public async Task TranslateAsync()
    {
        var context = _intelligenceContext;
        if (context is null)
            return;
        TranslationErrorText = string.Empty;
        try
        {
            await TranslateCurrentMessageAsync(context);
        }
        catch (Exception exception)
        {
            if (IsCurrent(context.ContentKey))
                ReportTranslationError(WinoAccountApiErrorTranslator.Translate(exception.Message));
        }
    }

    /// <summary>
    /// Shows the message in <see cref="SelectedTargetLanguage"/>, translating it when needed. Unlike
    /// <see cref="TranslateAsync"/> it never switches back to the original, so it suits a Translate button with new languages.
    /// </summary>
    public async Task ShowSelectedTranslationAsync()
    {
        var context = _intelligenceContext;
        if (context is null)
            return;

        var languagePair = $"{SelectedSourceLanguage}>{SelectedTargetLanguage}";
        var wasShowing = IsShowingTranslation;
        if (wasShowing && string.Equals(_translationMapLanguagePair, languagePair, StringComparison.Ordinal))
            return;

        IsShowingTranslation = false;
        IsTranslationApplied = false;
        TranslationErrorText = string.Empty;
        try
        {
            await TranslateCurrentMessageAsync(context);
        }
        catch (Exception exception)
        {
            if (!IsCurrent(context.ContentKey))
                return;
            ReportTranslationError(WinoAccountApiErrorTranslator.Translate(exception.Message));
        }

        // Failed or canceled: the body still shows the old translation, so show the original.
        if (wasShowing && !IsShowingTranslation && IsCurrent(context.ContentKey))
            await RequestRerenderAsync();
    }

    /// <summary>Shows the original again and forgets that a translation was shown.</summary>
    public async Task RemoveTranslationAsync()
    {
        var wasShowing = IsShowingTranslation;
        IsShowingTranslation = false;
        HasTranslationResult = false;
        IsTranslationApplied = false;
        TranslationStatusText = string.Empty;
        TranslatedFromLanguage = string.Empty;
        TranslationErrorText = string.Empty;
        if (wasShowing)
            await RequestRerenderAsync();
    }

    private void ReportTranslationError(string message)
    {
        if (ReportsErrorsInline)
            TranslationErrorText = string.IsNullOrWhiteSpace(message) ? Translator.WinoIntelligence_ActionFailed : message;
        else
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, message, InfoBarMessageType.Error);
    }

    /// <summary>Cancels a running translation.</summary>
    [RelayCommand]
    public void CancelTranslation()
    {
        if (_translationRequestId is not { } requestId)
            return;
        _intelligenceCoordinator.CancelRequest(requestId);
        _translationRequestId = null;
        IsTranslationBusy = false;
        TranslationStatusText = Translator.WinoIntelligence_TranslationCanceled;
    }

    /// <summary>Copies the verification code of the message, when there is one.</summary>
    [RelayCommand]
    public async Task CopyVerificationCodeAsync()
    {
        if (!string.IsNullOrWhiteSpace(VerificationCode))
            (await _clipboardService.CopyTextAsync(VerificationCode)).ThrowIfNotSucceeded();
    }

    #endregion

    #region Context

    private async Task LoadIntelligenceContextAsync()
    {
        var mailCopy = _currentMailItem?.MailCopy;
        var account = mailCopy?.AssignedAccount;
        if (mailCopy is null || account is null || mailCopy.IsDraft || string.IsNullOrWhiteSpace(_currentRenderedHtml))
        {
            IsVisible = false;
            return;
        }

        ShowIntelligenceHeaderImmediately(_currentMailItem);

        var contentKey = $"{account.Id:N}:{mailCopy.UniqueId:N}";
        if (_intelligenceContext is null || !string.Equals(_intelligenceContext.ContentKey, contentKey, StringComparison.Ordinal))
        {
            ClearContext();
            ContentKey = contentKey;
            _intelligenceContextCancellation = new CancellationTokenSource();
            _intelligenceContext = new WinoIntelligenceContext(
                contentKey,
                account.Id,
                mailCopy.UniqueId,
                mailCopy.FileId,
                mailCopy.Id,
                account.Address,
                account.ProviderType,
                account.Preferences?.IsSemanticIndexingEnabled == true,
                _subject,
                _sender,
                ToUtc(_creationDate),
                _currentRenderedHtml,
                _inferenceProjection,
                _translationProjection?.Projection,
                mailCopy.IntelligenceMetadata);
        }
        else
        {
            // Metadata can arrive after the reader context was created. Keep the same cancellation
            // scope, but refresh the immutable context so the snapshot sees imported artifacts.
            _intelligenceContext = _intelligenceContext with
            {
                IsSemanticIndexingEnabled = account.Preferences?.IsSemanticIndexingEnabled == true,
                Html = _currentRenderedHtml,
                InferenceProjection = _inferenceProjection,
                TranslationProjection = _translationProjection?.Projection,
                IntelligenceMetadata = mailCopy.IntelligenceMetadata,
            };
        }

        await RefreshSnapshotAsync();
    }

    private void ShowIntelligenceHeaderImmediately(MailItemViewModel? mailItem)
    {
        // Eligibility is resolved asynchronously. Start hidden so ineligible accounts never
        // see an Intelligence header flash while the shared access snapshot is loading.
        IsVisible = false;
        IntelligenceTiles = mailItem?.IntelligenceTiles;
        if (mailItem?.MailCopy is not { IsDraft: false } mailCopy)
            return;

        if (mailCopy.IntelligenceMetadata is { } metadata)
            ApplyPassiveIntelligenceMetadata(metadata);
        else
            ClearPassiveIntelligenceMetadata();

        IsSummaryAvailable = false;
        IsTranslateAvailable = false;
        IsProcessingAvailable = false;
        ProcessingState = WinoIntelligenceProcessingState.NotProcessed;
    }

    private void ApplyIntelligenceSnapshot(WinoIntelligenceSnapshot snapshot)
    {
        IsSummaryAvailable = snapshot.IsSummaryAvailable;
        IsTranslateAvailable = snapshot.IsTranslateAvailable;
        IsProcessingAvailable = snapshot.IsProcessingAvailable;
        ProcessingState = MapProcessingState(snapshot.ProcessingState);
        if (_currentMailItem?.MailCopy.IntelligenceMetadata is { } metadata)
            ApplyPassiveIntelligenceMetadata(metadata);
        else
        {
            BriefingFactText = string.Empty;
            DeadlineText = string.Empty;
            DeadlineDetailText = string.Empty;
            VerificationCode = ResolveVerificationCode(null);
        }
        if (!string.IsNullOrWhiteSpace(snapshot.CachedSummary))
            SummaryText = snapshot.CachedSummary;
        IntelligenceTiles = _currentMailItem?.IntelligenceTiles;
        IsVisible = snapshot.IsVisible;
    }

    private void ApplyPassiveIntelligenceMetadata(MailIntelligenceMetadata metadata)
    {
        var excludedIndicators = _currentMailItem?.MailCopy?.AssignedAccount?.Preferences?
            .ExcludedIntelligenceIndicatorIds;
        var showBriefing = IntelligenceVisibilityPolicy.IsVisible(excludedIndicators, IntelligenceFactKind.Briefing);

        BriefingFactText = showBriefing ? metadata.Headline : string.Empty;
        DeadlineText = string.Empty;
        DeadlineDetailText = string.Empty;
        VerificationCode = ResolveVerificationCode(metadata);
    }

    private void ClearPassiveIntelligenceMetadata()
    {
        BriefingFactText = string.Empty;
        DeadlineText = string.Empty;
        DeadlineDetailText = string.Empty;
        VerificationCode = ResolveVerificationCode(null);
    }

    private string ResolveVerificationCode(MailIntelligenceMetadata? metadata)
    {
        if (!OffersLocalCode)
            return string.Empty;

        var stored = LocalMailAction.Parse(metadata?.LocalAction);
        return stored is { HasCode: true, Code: { } code } ? code : _readerCode ?? string.Empty;
    }

    /// <summary>Cancels every request of the current context and hides the header.</summary>
    public void ClearContext()
    {
        if (_translationRequestId is { } translationRequestId)
            _intelligenceCoordinator.CancelRequest(translationRequestId);
        _translationRequestId = null;
        IsTranslationBusy = false;
        HasTranslationResult = false;
        IsTranslationApplied = false;
        TranslationStatusText = string.Empty;
        TranslatedFromLanguage = string.Empty;
        TranslationErrorText = string.Empty;
        _intelligenceContextCancellation?.Cancel();
        _intelligenceContextCancellation?.Dispose();
        _intelligenceContextCancellation = null;
        if (_intelligenceContext is { } context)
            _intelligenceCoordinator.CancelContext(context.ContentKey);
        foreach (var requestId in _liveFeatureRequestIds.ToArray())
        {
            _intelligenceCoordinator.CancelRequest(requestId);
            FailSummaryRequest(requestId);
        }
        _liveFeatureRequestIds.Clear();
        _intelligenceContext = null;
        _intelligenceSnapshot = null;
        IsVisible = false;
        VerificationCode = string.Empty;
        ClearDeviceSummary();
    }

    #endregion

    #region Features

    private async Task TranslateCurrentMessageAsync(WinoIntelligenceContext context)
    {
        if (IsShowingTranslation)
        {
            IsShowingTranslation = false;
            IsTranslationApplied = false;
            await RequestRerenderAsync();
            return;
        }

        var languagePair = $"{SelectedSourceLanguage}>{SelectedTargetLanguage}";
        if (_translationMap is not null && string.Equals(_translationMapLanguagePair, languagePair, StringComparison.Ordinal))
        {
            IsShowingTranslation = true;
            IsTranslationApplied = true;
            await RequestRerenderAsync();
            return;
        }

        var requestId = Guid.NewGuid();
        _translationRequestId = requestId;
        IsTranslationBusy = true;
        TranslationStatusText = Translator.WinoIntelligence_Translating;
        var sourceLanguage = string.IsNullOrWhiteSpace(SelectedSourceLanguage)
            ? null
            : SelectedSourceLanguage;
        var targetLanguage = SelectedTargetLanguage;
        _preferencesService.AiDefaultTranslationLanguageCode = targetLanguage;
        WinoIntelligenceOperationResult<MailTranslationResult> result;
        try
        {
            result = await _intelligenceCoordinator.TranslateAsync(
                context,
                requestId,
                sourceLanguage,
                targetLanguage);
        }
        finally
        {
            if (_translationRequestId == requestId)
            {
                _translationRequestId = null;
                IsTranslationBusy = false;
            }
        }
        if (!IsCurrent(result.ContentKey) || result.IsCanceled)
            return;
        if (!result.IsSuccess)
            throw new InvalidOperationException(result.Error);
        if (result.Value is null)
            throw new InvalidOperationException("Translation response was empty.");
        _translationMap = result.Value.Translations.ToDictionary(x => x.Id, x => x.Text, StringComparer.Ordinal);
        _translationMapLanguagePair = languagePair;
        _translationLanguage = targetLanguage;
        IsShowingTranslation = true;
        HasTranslationResult = true;
        IsTranslationApplied = true;
        TranslationStatusText = $"{result.Value.DetectedSourceLanguage} → {targetLanguage}";
        TranslatedFromLanguage = LanguageName(string.IsNullOrWhiteSpace(sourceLanguage) ? result.Value.DetectedSourceLanguage : sourceLanguage);
        await RequestRerenderAsync();
    }

    private string LanguageName(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return string.Empty;
        var name = code.Trim();
        var primary = name.Split('-', '_')[0];
        var match = TranslationLanguages.FirstOrDefault(x => x.Code.Length > 0 && string.Equals(x.Code, name, StringComparison.OrdinalIgnoreCase))
            ?? TranslationLanguages.FirstOrDefault(x => x.Code.Length > 0 && string.Equals(x.Code.Split('-')[0], primary, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
            return match.Label;

        // A detected language outside the list is named by the system, in the app's language.
        try
        {
            return System.Globalization.CultureInfo.GetCultureInfo(name).DisplayName;
        }
        catch (System.Globalization.CultureNotFoundException)
        {
            return name;
        }
    }

    private async Task RequestRerenderAsync()
    {
        if (RerenderRequested is { } rerender)
            await rerender();
    }

    private void CompleteSummary(Guid requestId, string summaryText)
    {
        if (_summaryRequestId == requestId)
        {
            _summaryRequestId = null;
            SummaryText = summaryText;
            SummaryState = string.IsNullOrWhiteSpace(SummaryText) ? WinoIntelligenceFeatureState.Idle : WinoIntelligenceFeatureState.Done;
        }
        SummaryCompleted?.Invoke(requestId, summaryText);
    }

    /// <returns><see langword="true"/> when <paramref name="requestId"/> was the active summary request.</returns>
    private bool FailSummaryRequest(Guid requestId)
    {
        var wasActive = _summaryRequestId == requestId;
        if (wasActive)
        {
            _summaryRequestId = null;
            SummaryState = WinoIntelligenceFeatureState.Idle;
        }
        SummaryFailed?.Invoke(requestId);
        return wasActive;
    }

    private void ReportFeatureFailure(Guid requestId, string? error)
    {
        var message = string.IsNullOrWhiteSpace(error) ? Translator.WinoIntelligence_ActionFailed : WinoAccountApiErrorTranslator.Translate(error);
        LastSummaryError = ReportsErrorsInline ? message : string.Empty;
        if (FailSummaryRequest(requestId) && !ReportsErrorsInline)
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, error ?? Translator.WinoIntelligence_ActionFailed, InfoBarMessageType.Error);
        LastSummaryError = string.Empty;
    }

    private bool IsCurrent(string contentKey)
        => _intelligenceContext is { } context && string.Equals(context.ContentKey, contentKey, StringComparison.Ordinal);

    private static WinoIntelligenceProcessingState MapProcessingState(MailMessageIntelligenceState state) => state switch
    {
        MailMessageIntelligenceState.NotProcessed => WinoIntelligenceProcessingState.NotProcessed,
        MailMessageIntelligenceState.Queued => WinoIntelligenceProcessingState.Queued,
        MailMessageIntelligenceState.Processing => WinoIntelligenceProcessingState.Processing,
        MailMessageIntelligenceState.Processed => WinoIntelligenceProcessingState.Processed,
        MailMessageIntelligenceState.Failed => WinoIntelligenceProcessingState.Failed,
        _ => WinoIntelligenceProcessingState.Unavailable,
    };

    private static DateTimeOffset ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => new DateTimeOffset(value),
        DateTimeKind.Local => new DateTimeOffset(value.ToUniversalTime()),
        _ => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)),
    };

    // A new content key belongs to another message: the header returns to its initial feature
    // state, like the Windows header control does when its ContentKey changes.
    partial void OnContentKeyChanged(string value)
    {
        _summaryRequestId = null;
        SummaryState = WinoIntelligenceFeatureState.Idle;
        SummaryText = string.Empty;
        IsTranslationBusy = false;
        HasTranslationResult = false;
        IsTranslationApplied = false;
        TranslationStatusText = string.Empty;
        TranslatedFromLanguage = string.Empty;
        TranslationErrorText = string.Empty;
    }

    // A summary text set outside a request (a cached summary) is a finished summary.
    partial void OnSummaryTextChanged(string value)
    {
        if (_summaryRequestId is null)
            SummaryState = string.IsNullOrWhiteSpace(value) ? WinoIntelligenceFeatureState.Idle : WinoIntelligenceFeatureState.Done;
    }

    #endregion

    #region Messages

    void IRecipient<MailIntelligenceJobChanged>.Receive(MailIntelligenceJobChanged message)
    {
        if (_intelligenceContext?.LocalAccountId != message.AccountId)
            return;

        _ = _dispatcher.ExecuteOnUIThread(async () => await RefreshSnapshotAsync());
    }

    void IRecipient<WinoIntelligenceAccessChanged>.Receive(WinoIntelligenceAccessChanged message)
    {
        _intelligenceCoordinator.InvalidateAccess();
        _ = _dispatcher.ExecuteOnUIThread(async () => await RefreshSnapshotAsync());
    }

    void IRecipient<WinoIntelligenceEntitlementChanged>.Receive(WinoIntelligenceEntitlementChanged message)
    {
        _ = _dispatcher.ExecuteOnUIThread(async () =>
        {
            if (!message.Entitlement.CanAccessSurfaces)
            {
                _intelligenceCoordinator.CancelContext(_intelligenceContext?.ContentKey ?? string.Empty);
                IsVisible = false;
                return;
            }

            await RefreshSnapshotAsync();
        });
    }

    void IRecipient<IntelligenceMetadataChanged>.Receive(IntelligenceMetadataChanged message)
    {
        var mail = _currentMailItem?.MailCopy;
        if (mail?.AssignedAccount is null)
            return;

        var remoteId = RemoteMessageIdentity.TryCreate(mail);
        var matches = message.Scope == IntelligenceMetadataChangeScope.DatabaseReset ||
            (message.LocalAccountId == mail.AssignedAccount.Id &&
             (message.Scope == IntelligenceMetadataChangeScope.MailboxReset ||
              (remoteId is not null && message.RemoteMessageIds.Contains(remoteId))));
        if (matches)
            _ = _dispatcher.ExecuteOnUIThread(async () => await RefreshCurrentIntelligenceMetadataAsync(message.Scope));
    }

    void IRecipient<IntelligenceVisibilityChanged>.Receive(IntelligenceVisibilityChanged message)
    {
        var mailItem = _currentMailItem;
        if (mailItem is null || mailItem.MailCopy?.AssignedAccount?.Id != message.LocalAccountId)
            return;

        _ = _dispatcher.ExecuteOnUIThread(() =>
        {
            mailItem.ApplyIntelligenceVisibility(message.ExcludedIndicatorIds);
            if (!ReferenceEquals(_currentMailItem, mailItem))
                return;

            IntelligenceTiles = mailItem.IntelligenceTiles;
            if (mailItem.MailCopy.IntelligenceMetadata is { } metadata)
                ApplyPassiveIntelligenceMetadata(metadata);
        });
    }

    private async Task RefreshCurrentIntelligenceMetadataAsync(IntelligenceMetadataChangeScope scope)
    {
        var mailItem = _currentMailItem;
        if (mailItem?.MailCopy is null)
            return;

        if (scope == IntelligenceMetadataChangeScope.Messages)
            await _mailService.HydrateIntelligenceMetadataAsync(new[] { mailItem.MailCopy });
        else
            mailItem.MailCopy.IntelligenceMetadata = null;

        mailItem.UpdateFrom(mailItem.MailCopy, MailCopyChangeFlags.IntelligenceMetadata);
        ShowIntelligenceHeaderImmediately(mailItem);
        await LoadIntelligenceContextAsync();
    }

    #endregion
}
