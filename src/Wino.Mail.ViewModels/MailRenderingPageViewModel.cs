using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using MailKit;

using MimeKit;
using MimeKit.Cryptography;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Helpers;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AppLock;
using Wino.Core.Domain.Models.Platform;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Attachments;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Menus;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Printing;
using Wino.Core.Domain.Models.Reader;
using Wino.Core.Interfaces;
using Wino.Core.Services;
using Wino.Mail.ViewModels.Common.Attachments;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Models;
using IMailService = Wino.Services.Interfaces.IMailService;
using Wino.Mail.ViewModels.Requests;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;
using Wino.Services.Models.Reader;

namespace Wino.Mail.ViewModels;

public partial class MailRenderingPageViewModel : MailBaseViewModel,
    IRecipient<ThumbnailAdded>,
    IRecipient<PreferenceChangedMessage>,
    IRecipient<RemoteContentRulesChangedMessage>,
    IRecipient<BlockedSendersChanged>,
    IRecipient<IgnoredThreadChanged>,
    IRecipient<MailingListChanged>,
    ITransferProgress // For listening IMAP message download progress.
{
    private const int AttachmentPreviewLimit = 5;

    public event EventHandler CloseRequested;
    public event EventHandler<ComposeDraftRequestedEventArgs> ComposeRequested;

    private readonly IMailDialogService _dialogService;
    private readonly IUnderlyingThemeService _underlyingThemeService;

    private readonly IMimeFileService _mimeFileService;
    private readonly Wino.Services.Interfaces.IMailService _mailService;
    private readonly IFolderService _folderService;
    private readonly IFileService _fileService;
    private readonly IWinoRequestDelegator _requestDelegator;
    private readonly WinoRequestCoordinator _requestCoordinator;
    private readonly IContextMenuItemService _contextMenuItemService;
    private readonly IContactService _contactService;
    private readonly IAccountService _accountService;
    private readonly IUnsubscriptionService _unsubscriptionService;
    private readonly IMailingListService _mailingLists;
    private readonly IMailingListUnsubscriber _mailingListUnsubscriber;
    private readonly Dictionary<Guid, string> _sendingUnsubscribeMails = [];
    private readonly IApplicationConfiguration _applicationConfiguration;
    private readonly IAttachmentFileService _attachmentFileService;
    private readonly IRemoteContentPolicyService _remoteContentPolicyService;
    private readonly IRemoteContentSessionService _remoteContentSessionService;
    private readonly IRemoteContentRuleStore _remoteContentRuleStore;
    private readonly ILinkSanitizer _linkSanitizer;
    private readonly INavigationService _navigationService;

    private MailItemViewModel initializedMailItemViewModel = null;
    private MimeMessageInformation initializedMimeMessageInformation = null;

    public IMailPrintPresenter PrintPresenter { get; set; }
    public Func<Task> ClearRenderedHtmlAsyncFunc { get; set; }

    /// <summary>
    /// The head's reader, which renders the message from its MIME. Every head sets it; without one nothing is rendered.
    /// While it is set, <see cref="ClearRenderedHtmlAsyncFunc"/> is not called.
    /// </summary>
    public IMailMessageReader? MessageReader { get; set; }

    /// <summary>Creates the S/MIME context a message reader verifies and decrypts with.</summary>
    public Func<SecureMimeContext> SecureMimeContextFactory => _mimeFileService.SecureMimeContextFactory;

    #region Properties

    public bool ShouldDisplayDownloadProgress => IsIndetermineProgress || (CurrentDownloadPercentage > 0 && CurrentDownloadPercentage <= 100);
    public bool CanUnsubscribe => CurrentRenderModel?.UnsubscribeInfo?.CanUnsubscribe ?? false;
    public bool IsSmimeSigned => (CurrentRenderModel?.Signatures?.Count ?? 0) > 0;
    public bool IsSmimeEncrypted => CurrentRenderModel?.IsSmimeEncrypted ?? false;
    public bool IsJunkMail => initializedMailItemViewModel?.MailCopy.AssignedFolder != null && initializedMailItemViewModel.MailCopy.AssignedFolder.RoleInMailbox == SpecialFolderType.Junk;
    public bool SmimeSignaturesValid => CurrentRenderModel?.Signatures?.Any(x => x.Value) ?? false;
    public bool SmimeSignaturesInvalid => !SmimeSignaturesValid;
    public bool CanShowAllAttachments => Attachments.Count > AttachmentPreviewLimit && !IsShowingAllAttachments;

    private bool isDarkWebviewRenderer;
    public bool IsDarkWebviewRenderer
    {
        get => isDarkWebviewRenderer;
        set
        {
            if (SetProperty(ref isDarkWebviewRenderer, value))
            {
                InitializeCommandBarItems();
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShouldDisplayDownloadProgress))]
    public partial bool IsIndetermineProgress { get; set; }

    [ObservableProperty]
    public partial bool IsReaderViewEnabled { get; set; }

    [ObservableProperty]
    public partial MailDarkModeMethod ReaderDarkModeMethod { get; set; }

    /// <summary>
    /// False from the moment a message starts loading until its body has been handed to the renderer.
    /// </summary>
    [ObservableProperty]
    public partial bool IsMailContentReady { get; set; }

    /// <summary>
    /// True while the reader shows its loading skeleton instead of a message.
    /// </summary>
    /// <remarks>
    /// A cached MIME renders almost instantly, so switching between two cached messages keeps the
    /// previous one on screen and swaps it in one pass; a skeleton there only flashes. The skeleton
    /// is for a fresh reader, a MIME that has to be downloaded, and a cached load that runs long.
    /// </remarks>
    [ObservableProperty]
    public partial bool IsLoadingMailContent { get; set; }

    private static readonly TimeSpan CachedLoadSkeletonDelay = TimeSpan.FromMilliseconds(300);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShouldDisplayDownloadProgress))]
    public partial double CurrentDownloadPercentage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUnsubscribe))]
    [NotifyPropertyChangedFor(nameof(IsSmimeSigned))]
    [NotifyPropertyChangedFor(nameof(IsSmimeEncrypted))]
    [NotifyPropertyChangedFor(nameof(SmimeSignaturesValid))]
    [NotifyPropertyChangedFor(nameof(SmimeSignaturesInvalid))]
    public partial MailRenderModel CurrentRenderModel { get; set; }

    [ObservableProperty]
    public partial string Subject { get; set; }

    [ObservableProperty]
    public partial string FromAddress { get; set; }

    [ObservableProperty]
    public partial string FromName { get; set; }

    [ObservableProperty]
    public partial IMailItemDisplayInformation CurrentMailItemDisplayInformation { get; set; }

    [ObservableProperty]
    public partial DateTime CreationDate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShowAllAttachments))]
    public partial bool IsShowingAllAttachments { get; set; }

    public ObservableCollection<AccountContactViewModel> ToItems { get; set; } = [];
    public ObservableCollection<AccountContactViewModel> CcItems { get; set; } = [];
    public ObservableCollection<AccountContactViewModel> BccItems { get; set; } = [];
    public ObservableCollection<MailAttachmentViewModel> Attachments { get; set; } = [];
    public ObservableCollection<MailAttachmentViewModel> DisplayedAttachments { get; set; } = [];
    [ObservableProperty]
    public partial IReadOnlyList<IMenuOperation> MenuItems { get; set; } = [];

    #endregion

    public IExternalLauncher ExternalLauncher { get; }
    private readonly ILinkBrowserService _linkBrowserService;
    private readonly IClipboardService _clipboardService;
    public IStatePersistanceService StatePersistenceService { get; }
    public IPreferencesService PreferencesService { get; }
    public IPlatformCapabilities PlatformCapabilities { get; }
    public Guid? CurrentMailAccountId => initializedMailItemViewModel?.MailCopy.AssignedAccount?.Id;
    public Guid? CurrentMailFileId => initializedMailItemViewModel?.MailCopy.FileId;
    public Guid? CurrentMailUniqueId => initializedMailItemViewModel?.MailCopy.UniqueId;

    /// <summary>
    /// Opens a link from the message in the browser chosen for its account, after removing tracking
    /// parameters and asking for confirmation when the privacy settings say so.
    /// </summary>
    /// <param name="linkText">The anchor's visible text, when the renderer captured the click.</param>
    public Task<PlatformOperationResult> OpenLinkAsync(Uri uri, string? linkText = null)
    {
        ArgumentNullException.ThrowIfNull(uri);

        var cleanedUri = uri;
        var removedCount = 0;

        if (ShouldStripLinkTrackingParameters)
            cleanedUri = _linkSanitizer.Clean(uri, out removedCount);

        return OpenLinkAsync(new ResolvedMailLink(cleanedUri, linkText, removedCount, uri));
    }

    /// <summary>
    /// True when links lose their tracking parameters before they open. A renderer that resolves links itself
    /// reads this, strips accordingly and opens the result with <see cref="OpenLinkAsync(ResolvedMailLink)"/>.
    /// </summary>
    public bool ShouldStripLinkTrackingParameters => PreferencesService.StripLinkTrackingParameters;

    /// <summary>
    /// Opens a link the renderer already resolved. The address is not cleaned again; confirmation and the
    /// browser choice are the same as for <see cref="OpenLinkAsync(Uri, string?)"/>.
    /// </summary>
    public async Task<PlatformOperationResult> OpenLinkAsync(ResolvedMailLink link)
    {
        ArgumentNullException.ThrowIfNull(link);

        var uri = link.Address;

        if (PreferencesService.ConfirmBeforeOpeningLinks)
        {
            var confirmed = await _dialogService.ShowOpenLinkConfirmationAsync(link.LinkText, link.OriginalAddress ?? uri, uri, link.RemovedTrackingParameterCount, GetLinkBrowserName());

            if (!confirmed)
                return new PlatformOperationResult(PlatformOperationStatus.Succeeded);
        }

        return await (_linkBrowserService?.OpenLinkAsync(uri, CurrentMailAccountId) ?? ExternalLauncher.LaunchUriAsync(uri));
    }

    private string? GetLinkBrowserName()
    {
        if (_linkBrowserService is not { IsBrowserSelectionSupported: true })
            return null;

        var preferences = initializedMailItemViewModel?.MailCopy.AssignedAccount?.Preferences;
        var browser = preferences is { HasCustomLinkBrowser: true }
            ? _linkBrowserService.GetCustomBrowser(preferences)
            : _linkBrowserService.AllAccountsBrowser;

        return browser?.DisplayName;
    }

    public override async Task KeyboardShortcutHook(KeyboardShortcutTriggerDetails args)
    {
        if (args.Handled || args.Mode != WinoApplicationMode.Mail || initializedMailItemViewModel is null ||
            args.InputContext is not (KeyboardShortcutInputContext.Reader or KeyboardShortcutInputContext.PopOutReader))
        {
            return;
        }

        var operation = args.Action switch
        {
            KeyboardShortcutAction.ToggleReadUnread => initializedMailItemViewModel.IsRead ? MailOperation.MarkAsUnread : MailOperation.MarkAsRead,
            KeyboardShortcutAction.ToggleFlag => initializedMailItemViewModel.IsFlagged ? MailOperation.ClearFlag : MailOperation.SetFlag,
            KeyboardShortcutAction.ToggleArchive => initializedMailItemViewModel.MailCopy.AssignedFolder?.RoleInMailbox == SpecialFolderType.Archive
                ? MailOperation.UnArchive
                : MailOperation.Archive,
            KeyboardShortcutAction.Delete => MailOperation.SoftDelete,
            KeyboardShortcutAction.Move => MailOperation.Move,
            KeyboardShortcutAction.Reply => MailOperation.Reply,
            KeyboardShortcutAction.ReplyAll => MailOperation.ReplyAll,
            KeyboardShortcutAction.Forward => MailOperation.Forward,
            KeyboardShortcutAction.CreateTaskFromMail => MailOperation.CreateTask,
            _ => MailOperation.None
        };

        if (operation == MailOperation.None)
            return;

        await HandleMailOperationAsync(operation);
        args.Handled = true;
    }

    private readonly ISynchronizationManager _synchronizationManager;
    private readonly IMailAttachmentIndexService _attachmentIndex;
    private readonly MailAttachmentActions _attachmentActions;

    public MailRenderingPageViewModel(IMessenger messenger, ISynchronizationManager synchronizationManager, IMailDialogService dialogService,
        IExternalLauncher externalLauncher,
        IClipboardService clipboardService,
        IUnderlyingThemeService underlyingThemeService,
        IMimeFileService mimeFileService,
        IMailService mailService,
        IFolderService folderService,
        IFileService fileService,
        IWinoRequestDelegator requestDelegator,
        WinoRequestCoordinator requestCoordinator,
        IStatePersistanceService statePersistenceService,
        IContactService contactService,
        IAccountService accountService,
        IUnsubscriptionService unsubscriptionService,
        IPreferencesService preferencesService,
        IPlatformCapabilities platformCapabilities,
        IApplicationConfiguration applicationConfiguration,
        IRemoteContentPolicyService remoteContentPolicyService,
        IRemoteContentSessionService remoteContentSessionService,
        IRemoteContentRuleStore remoteContentRuleStore,
        ILinkSanitizer linkSanitizer,
        INavigationService navigationService,
        ICalendarService calendarService,
        IAttachmentFileService attachmentFileService = null,
        ILinkBrowserService linkBrowserService = null,
        IMailInvitationService mailInvitationService = null,
        Links.ConnectedItemsCoordinator connectedItems = null,
        IKeyboardShortcutService keyboardShortcutService = null,
        IReadReceiptResponseService readReceiptResponseService = null,
        IMailProviderRegistry providerRegistry = null,
        IContextMenuItemService contextMenuItemService = null,
        IMailAttachmentIndexService attachmentIndex = null,
        MailAttachmentActions attachmentActions = null,
        Suggestions.SuggestionDismissals suggestionDismissals = null,
        IReadAloudService readAloudService = null,
        IAppLockService appLockService = null,
        IBriefingOpenItemsService briefingOpenItems = null,
        IMailingListService mailingLists = null,
        IMailingListUnsubscriber mailingListUnsubscriber = null,
        IOpenPgpService openPgp = null) : base(messenger)
    {
        _mailingLists = mailingLists;
        _mailingListUnsubscriber = mailingListUnsubscriber;
        _openPgp = openPgp;
        _briefingOpenItems = briefingOpenItems;
        _readAloudService = readAloudService;
        _appLockService = appLockService;
        _suggestionDismissals = suggestionDismissals;
        _attachmentIndex = attachmentIndex;
        _attachmentActions = attachmentActions;
        _connectedItems = connectedItems;
        _keyboardShortcutService = keyboardShortcutService;
        _synchronizationManager = synchronizationManager;
        _dialogService = dialogService;
        ExternalLauncher = externalLauncher;
        _linkBrowserService = linkBrowserService;
        _clipboardService = clipboardService;
        StatePersistenceService = statePersistenceService;
        _contactService = contactService;
        _accountService = accountService;
        PreferencesService = preferencesService;
        PlatformCapabilities = platformCapabilities;
        _applicationConfiguration = applicationConfiguration;
        _attachmentFileService = attachmentFileService;
        _remoteContentPolicyService = remoteContentPolicyService;
        _remoteContentSessionService = remoteContentSessionService;
        _remoteContentRuleStore = remoteContentRuleStore;
        _linkSanitizer = linkSanitizer;
        _navigationService = navigationService;
        _unsubscriptionService = unsubscriptionService;
        _underlyingThemeService = underlyingThemeService;
        _mimeFileService = mimeFileService;
        _mailService = mailService;
        _folderService = folderService;
        _fileService = fileService;
        _requestDelegator = requestDelegator;
        _requestCoordinator = requestCoordinator;
        _contextMenuItemService = contextMenuItemService;
        Invitation = new MailInvitationCardViewModel(mailInvitationService, calendarService, navigationService, preferencesService, ExecuteUIThread);
        ReadReceipt = new ReadReceiptCardViewModel(readReceiptResponseService, providerRegistry, preferencesService, dialogService, requestCoordinator, ExecuteUIThread);
        IsDarkWebviewRenderer = GetReaderThemeIsDark(_underlyingThemeService.IsUnderlyingThemeDark());
        ReaderDarkModeMethod = PreferencesService.ReaderDarkModeMethod;
    }

    public bool GetReaderThemeIsDark(bool isUnderlyingThemeDark) => PreferencesService.ReaderContentTheme switch
    {
        MailContentTheme.Light => false,
        MailContentTheme.Dark => true,
        _ => isUnderlyingThemeDark
    };

    public void RememberReaderTheme(bool isDark)
    {
        PreferencesService.ReaderContentTheme = isDark == _underlyingThemeService.IsUnderlyingThemeDark()
            ? MailContentTheme.FollowApplication
            : isDark ? MailContentTheme.Dark : MailContentTheme.Light;
    }

    public void ApplyApplicationTheme(bool isUnderlyingThemeDark)
    {
        var rememberedTheme = PreferencesService.ReaderContentTheme;
        if ((rememberedTheme == MailContentTheme.Dark && isUnderlyingThemeDark) ||
            (rememberedTheme == MailContentTheme.Light && !isUnderlyingThemeDark))
        {
            PreferencesService.ReaderContentTheme = MailContentTheme.FollowApplication;
        }

        IsDarkWebviewRenderer = GetReaderThemeIsDark(isUnderlyingThemeDark);
    }

    /// <summary>Copies a link from the message. The link is already visible to the user, so only a failure is reported.</summary>
    [RelayCommand]
    private async Task CopyLink(string link)
    {
        link = LinkCopyText.For(link);
        try
        {
            (await _clipboardService.CopyTextAsync(link)).ThrowIfNotSucceeded();
        }
        catch (Exception)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, string.Format(Translator.ClipboardTextCopyFailed_Message, link), InfoBarMessageType.Error);
        }
    }

    [RelayCommand]
    private async Task CopyClipboard(string copyText)
    {
        try
        {
            (await _clipboardService.CopyTextAsync(copyText)).ThrowIfNotSucceeded();
        }
        catch (Exception)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, string.Format(Translator.ClipboardTextCopyFailed_Message, copyText), InfoBarMessageType.Error);
        }
    }

    [RelayCommand]
    private async Task UnsubscribeAsync()
    {
        // Selecting another mail while a confirmation or request is pending replaces the render model,
        // so the target and sender name are captured before the first await.
        var unsubscribeInfo = CurrentRenderModel?.UnsubscribeInfo;
        if (unsubscribeInfo?.Preferred is not { } method) return;

        var senderName = FromName;
        var mail = initializedMailItemViewModel?.MailCopy;
        bool confirmed;

        // The renderer decided the method: the one-click POST (RFC 8058), the list's web page, or a mail to the list.
        switch (method.Method)
        {
            case UnsubscribeMethod.OneClick:
                confirmed = await _dialogService.ShowConfirmationDialogAsync(string.Format(Translator.DialogMessage_UnsubscribeConfirmationOneClickMessage, senderName), Translator.DialogMessage_UnsubscribeConfirmationTitle, Translator.Unsubscribe);
                if (!confirmed) return;

                bool isOneClickUnsubscribed = await _unsubscriptionService.OneClickUnsubscribeAsync(unsubscribeInfo);

                if (isOneClickUnsubscribed)
                {
                    await SaveUnsubscribedAsync(mail, unsubscribeInfo);
                    ShowUnsubscribed(string.Format(Translator.Info_UnsubscribeSuccessMessage, senderName));
                }
                else
                {
                    _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, Translator.Info_UnsubscribeErrorMessage, InfoBarMessageType.Error);
                }

                break;
            case UnsubscribeMethod.Website:
                if (!Uri.TryCreate(method.Uri, UriKind.Absolute, out var webUri))
                {
                    _dialogService.InfoBarMessage(Translator.Info_UnsubscribeLinkInvalidTitle, Translator.Info_UnsubscribeLinkInvalidMessage, InfoBarMessageType.Error);
                    return;
                }

                confirmed = await _dialogService.ShowConfirmationDialogAsync(string.Format(Translator.DialogMessage_UnsubscribeConfirmationGoToWebsiteMessage, senderName), Translator.DialogMessage_UnsubscribeConfirmationTitle, Translator.DialogMessage_UnsubscribeConfirmationGoToWebsiteConfirmButton);
                if (!confirmed) return;

                (await OpenLinkAsync(webUri)).ThrowIfNotSucceeded();
                break;
            case UnsubscribeMethod.Mail:
                if (!Uri.TryCreate(method.Uri, UriKind.Absolute, out var mailUri))
                {
                    _dialogService.InfoBarMessage(Translator.Info_UnsubscribeLinkInvalidTitle, Translator.Info_UnsubscribeLinkInvalidMessage, InfoBarMessageType.Error);
                    return;
                }

                var recipients = method.MailRecipients.Count > 0
                    ? string.Join(", ", method.MailRecipients)
                    : new string(method.Uri.Skip(7).TakeWhile(c => c != '?').ToArray());

                confirmed = await _dialogService.ShowConfirmationDialogAsync(string.Format(Translator.DialogMessage_UnsubscribeConfirmationMailtoMessage, senderName, recipients), Translator.DialogMessage_UnsubscribeConfirmationTitle, Translator.Unsubscribe);

                if (!confirmed) return;

                if (await SendUnsubscribeMailAsync(mail, unsubscribeInfo, senderName)) return;

                // Wino cannot send it for this account (or the mail is an opened file), so the user sends it from the composer.
                (await ExternalLauncher.LaunchUriAsync(mailUri)).ThrowIfNotSucceeded();
                break;
        }
    }

    // The list already accepted the request, so a failure to store the note is not shown as a failed unsubscribe.
    private async Task SaveUnsubscribedAsync(MailCopy mail, UnsubscribeInfo info)
    {
        if (mail is null || _mailingLists is null) return;

        try
        {
            if (await _mailingLists.GetOrAddAsync(mail, info) is { } list)
                await _mailingLists.SaveUnsubscribedAsync(list.Id, MailingListStatus.Unsubscribed);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not store that the user unsubscribed from a mailing list.");
        }
    }

    /// <returns>False when nothing was queued and the composer has to do it.</returns>
    private async Task<bool> SendUnsubscribeMailAsync(MailCopy mail, UnsubscribeInfo info, string senderName)
    {
        if (mail is null || _mailingLists is null || _mailingListUnsubscriber is null) return false;

        try
        {
            if (await _mailingLists.GetOrAddAsync(mail, info) is not { } list) return false;

            _sendingUnsubscribeMails[list.Id] = senderName;

            switch (await _mailingListUnsubscriber.UnsubscribeByEmailAsync(list.Id))
            {
                case MailingListUnsubscribeOutcome.EmailQueued:
                    return true;
                case MailingListUnsubscribeOutcome.NeedsUser:
                    _sendingUnsubscribeMails.Remove(list.Id);
                    return false;
                default:
                    _sendingUnsubscribeMails.Remove(list.Id);
                    _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, Translator.Info_UnsubscribeErrorMessage, InfoBarMessageType.Error);
                    return true;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Queueing an unsubscribe mail failed.");
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
            return true;
        }
    }

    public async void Receive(MailingListChanged message)
    {
        if (message.Source == EntityUpdateSource.ClientUpdated) return;

        await ExecuteUIThread(() =>
        {
            if (!_sendingUnsubscribeMails.Remove(message.MailingListId, out var senderName)) return;

            if (message.Source == EntityUpdateSource.ClientReverted)
                _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, Translator.Info_UnsubscribeErrorMessage, InfoBarMessageType.Error);
            else
                ShowUnsubscribed(string.Format(Translator.MailingLists_EmailSent, senderName));
        });
    }

    private void ShowUnsubscribed(string text)
    {
        if (!PlatformCapabilities.MailingLists)
        {
            _dialogService.InfoBarMessage(Translator.Unsubscribe, text, InfoBarMessageType.Success);
            return;
        }

        _dialogService.InfoBarMessage(Translator.Unsubscribe, text, InfoBarMessageType.Success, Translator.MailingLists_SeeAll,
            () => _navigationService.ChangeApplicationMode(WinoApplicationMode.Settings, new ShellModeActivationContext
            {
                Parameter = new SettingsPageActivationContext(WinoPage.MailingListsPage),
                SuppressStartupFlows = true
            }));
    }

    [RelayCommand]
    private async Task OperationClicked(IMenuOperation menuItem)
    {
        if (menuItem is not MailOperationMenuItem mailOperationMenuItem) return;

        await HandleMailOperationAsync(mailOperationMenuItem.Operation);
    }

    private async Task HandleMailOperationAsync(MailOperation operation)
    {
        // A message the server holds until its send time takes no action but Cancel sending.
        if (IsServerScheduledSend) return;

        if ((operation == MailOperation.Print && !PlatformCapabilities.Printing) ||
            ((operation is MailOperation.SaveAs or MailOperation.SaveAsPdf) && !PlatformCapabilities.PdfExport))
            return;

        try
        {
            if (operation == MailOperation.Find)
            {
                await ExecuteUIThread(OpenFind);
            }
            else if (operation == MailOperation.ReadAloud)
            {
                await ExecuteUIThread(StartReadAloud);
            }
            else if (operation == MailOperation.StopReadAloud)
            {
                await ExecuteUIThread(() =>
                {
                    StopReadAloud();
                    InitializeCommandBarItems();
                });
            }
            else if (operation == MailOperation.SaveAs)
            {
                await SaveAsPdfAsync();
            }
            else if (operation == MailOperation.SaveAsPdf)
            {
                await SaveAsPdfAsync();
            }
            else if (operation == MailOperation.SaveAsEml)
            {
                await SaveAsEmlAsync();
            }
            else if (operation == MailOperation.Print)
            {
                var printingResult = await PrintAsync();

                // TODO: More detailed printing result handling.
                if (printingResult == PrintingResult.Submitted)
                {
                    _dialogService.InfoBarMessage(Translator.DialogMessage_PrintingSuccessTitle, Translator.DialogMessage_PrintingSuccessMessage, InfoBarMessageType.Success);
                }
                else if (printingResult == PrintingResult.Canceled)
                {
                    return;
                }
                else if (printingResult is PrintingResult.Failed or PrintingResult.Unavailable)
                {
                    _dialogService.InfoBarMessage(Translator.DialogMessage_PrintingFailedTitle, Translator.DialogMessage_PrintingFailedMessage, InfoBarMessageType.Error);
                }

            }
            else if (operation == MailOperation.ViewMessageSource)
            {
                await _dialogService.ShowMessageSourceDialogAsync(initializedMimeMessageInformation.MimeMessage.ToString());
            }
            else if (operation == MailOperation.Reply || operation == MailOperation.ReplyAll || operation == MailOperation.Forward)
            {
                if (initializedMailItemViewModel == null) return;

                // Create new draft.
                var draftOptions = new DraftCreationOptions()
                {
                    Reason = operation switch
                    {
                        MailOperation.Reply => DraftCreationReason.Reply,
                        MailOperation.ReplyAll => DraftCreationReason.ReplyAll,
                        MailOperation.Forward => DraftCreationReason.Forward,
                        _ => DraftCreationReason.Empty
                    },
                    OpensInComposer = true,
                    ReferencedMessage = new ReferencedMessage()
                    {
                        MimeMessage = initializedMimeMessageInformation.MimeMessage,
                        MailCopy = initializedMailItemViewModel.MailCopy
                    }
                };

                var (draftMailCopy, draftBase64MimeMessage) = await _mailService.CreateDraftAsync(initializedMailItemViewModel.MailCopy.AssignedAccount.Id, draftOptions).ConfigureAwait(false);

                var draftPreparationRequest = new DraftPreparationRequest(initializedMailItemViewModel.MailCopy.AssignedAccount, draftMailCopy, draftBase64MimeMessage, draftOptions.Reason, initializedMailItemViewModel.MailCopy);

                await _requestDelegator.ExecuteAsync(draftPreparationRequest).ConfigureAwait(false);
                await ExecuteUIThread(() =>
                    ComposeRequested?.Invoke(this, new ComposeDraftRequestedEventArgs(draftMailCopy.UniqueId)));

            }
            else if (initializedMailItemViewModel != null)
            {
                // All other operations require a mail item.
                var prepRequest = new MailOperationPreperationRequest(operation, initializedMailItemViewModel.MailCopy);
                await _requestCoordinator.ExecuteMailOperationAsync(prepRequest);
            }
        }
        catch (UnavailableSpecialFolderException unavailableSpecialFolderException)
        {
            _dialogService.InfoBarMessage(Translator.Info_MissingFolderTitle,
                                          string.Format(Translator.Info_MissingFolderMessage, unavailableSpecialFolderException.SpecialFolderType),
                                          InfoBarMessageType.Warning,
                                          Translator.SettingConfigureSpecialFolders_Button,
                                          () =>
                                          {
                                              _dialogService.HandleSystemFolderConfigurationDialogAsync(unavailableSpecialFolderException.AccountId, _folderService);
                                          });
        }
        catch (AppLockedException ex)
        {
            _dialogService.InfoBarMessage(Translator.AppLock_LockedTitle, ex.Message, InfoBarMessageType.Warning);
        }
        catch (MimePersistenceException ex)
        {
            _dialogService.InfoBarMessage(Translator.Info_DraftCreationFailed, ex.Message, InfoBarMessageType.Error);
        }
        catch (NotImplementedException)
        {
            _dialogService.ShowNotSupportedMessage();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Mail operation execution failed. Operation: {Operation}", operation);
            _dialogService.InfoBarMessage(Translator.Info_RequestCreationFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }

    private CancellationTokenSource renderCancellationTokenSource = new CancellationTokenSource();
    private int _loadVersion;
    private int _downloadLoadVersion;
    private int _messageRenderVersion;

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeNavigationAsync(mode, parameters);

    public async Task InitializeNavigationAsync(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);

        BeginMailContentLoad();
        ShowLoadingSkeleton();

        // Only a fresh navigation blanks the renderer. Re-entry keeps the previous body on screen
        // until the next one replaces it, which is what removes the flash between two messages.
        if (MessageReader is { } messageReader)
        {
            await ExecuteUIThreadAsync(messageReader.ClearAsync);
        }
        else if (ClearRenderedHtmlAsyncFunc != null)
        {
            await ExecuteUIThreadAsync(ClearRenderedHtmlAsyncFunc);
        }

        await LoadContentAsync(parameters);
    }

    /// <summary>
    /// Starts loading another message and detaches the reader from the one it was showing.
    /// </summary>
    /// <remarks>
    /// The previous message stays on screen: either RenderAsync replaces every part of it in one UI
    /// pass, or <see cref="ShowLoadingSkeleton"/> clears it. Nothing message-specific stays
    /// invocable meanwhile, because every command reads the initialized item, which is cleared here.
    /// </remarks>
    public void BeginMailContentLoad()
    {
        _loadVersion++;

        // Recreated rather than nulled or disposed: a render that is still resuming reads this
        // token, and both ThrowIfCancellationRequested and any registration on a disposed source
        // would fault instead of cancelling.
        var previousCancellationTokenSource = renderCancellationTokenSource;

        renderCancellationTokenSource = new CancellationTokenSource();

        previousCancellationTokenSource?.Cancel();

        IsMailContentReady = false;

        initializedMailItemViewModel = null;
        initializedMimeMessageInformation = null;
        _openedMessage = null;
        CurrentRenderModel = null;
        CurrentOpenPgpMessage = null;

        StopReadAloud();
        ResetFind();
        ResetProgress();
    }

    /// <summary>
    /// Shows the loading skeleton and drops every visible trace of the previous message.
    /// </summary>
    private void ShowLoadingSkeleton()
    {
        ClearDisplayedMessage();
        IsLoadingMailContent = true;
    }

    private void ClearDisplayedMessage()
    {
        CurrentMailItemDisplayInformation = null;
        ServerScheduledSendUtc = null;
        ResetPrivacyState();
        ResetInvitation();
        ResetReadReceipt();
        ResetLinkedItems();

        Subject = string.Empty;
        FromName = string.Empty;
        FromAddress = string.Empty;
        CreationDate = default;

        // The recipient and attachment collections are deliberately left alone: RenderAsync clears
        // and repopulates them in one UI pass, and they stay hidden behind the loading treatment
        // until then. Emptying them here would add a second teardown of the items controls bound to
        // them, which a fast switch can interleave with that repopulation.
        IsShowingAllAttachments = false;

        // With no initialized item this leaves only Save As and Print.
        InitializeCommandBarItems();
    }

    private async Task ShowSkeletonIfStillLoadingAsync(int loadVersion)
    {
        await Task.Delay(CachedLoadSkeletonDelay).ConfigureAwait(false);

        // Only covers the reader. The render may already have filled in the new header, and clearing it here
        // would leave it blank once the skeleton lifts.
        await ExecuteUIThread(() =>
        {
            if (loadVersion == _loadVersion && !IsMailContentReady)
                IsLoadingMailContent = true;
        });
    }

    private async Task CompleteMailContentLoadAsync(int loadVersion)
    {
        await ExecuteUIThread(() =>
        {
            if (loadVersion != _loadVersion)
                return;

            // A load that rendered nothing (missing or corrupt MIME) must not leave the previous
            // message on screen as if it were this one.
            if (initializedMimeMessageInformation == null)
                ClearDisplayedMessage();

            IsLoadingMailContent = false;
            IsMailContentReady = true;
        });
    }

    /// <summary>
    /// Renders the given selection or EML file into the reader.
    /// </summary>
    /// <remarks>
    /// This page is reached for two purposes: a selected mail item, and an existing EML file passed
    /// as a <see cref="MimeMessageInformation"/>. EML rendering is read-only, so it gets no
    /// message-specific command bar items.
    /// </remarks>
    public async Task LoadContentAsync(object? parameters)
    {
        var loadVersion = _loadVersion;

        try
        {
            IsDarkWebviewRenderer = GetReaderThemeIsDark(_underlyingThemeService.IsUnderlyingThemeDark());

            // Mime content might not be available for now and might require a download.
            if (parameters is MailItemViewModel selectedMailItemViewModel)
                await RenderAsync(selectedMailItemViewModel, renderCancellationTokenSource.Token);
            else if (parameters is MimeMessageInformation mimeMessageInformation)
                await RenderAsync(mimeMessageInformation);

            InitializeCommandBarItems();

            await CompleteMailContentLoadAsync(loadVersion);
        }
        catch (OperationCanceledException)
        {
            // A newer load owns the reader now, including its loading state.
            Log.Information("Canceled mail rendering.");
        }
        catch (Exception ex)
        {
            ShowMailRenderingFailedMessage(ex);

            Log.Error(ex, "Failed to render mail.");

            // Leave an empty reader behind the error rather than a skeleton that never resolves.
            await CompleteMailContentLoadAsync(loadVersion);
        }
    }

    private void ShowMailRenderingFailedMessage(Exception ex)
    {
        if (string.Equals(ex.Message, Translator.Exception_ReaderRuntimeMissing_Message, StringComparison.Ordinal))
        {
            _dialogService.InfoBarMessage(Translator.Exception_ReaderRuntimeMissing_Title, Translator.Exception_ReaderRuntimeMissing_Message, InfoBarMessageType.Error);
        }
        else
        {
            _dialogService.InfoBarMessage(Translator.Info_MailRenderingFailedTitle, string.Format(Translator.Info_MailRenderingFailedMessage, ex.Message), InfoBarMessageType.Error);
        }
    }

    private void ShowMissingMimeMessage(MailAccount account)
    {
        // The shell already shows the account attention state with its fix action.
        if (account != null && account.AttentionReason != AccountAttentionReason.None)
        {
            Log.Information("MIME for the selected mail is unavailable because account {AccountId} needs attention.", account.Id);
            return;
        }

        var message = account?.ProviderType == MailProviderType.POP3
            ? Translator.Info_Pop3MissingMIMEMessage
            : Translator.Info_ComposerMissingMIMEMessage;
        _dialogService.InfoBarMessage(Translator.Info_ComposerMissingMIMETitle, message, InfoBarMessageType.Warning);
    }

    /// <returns>True when a download failure was already shown to the user.</returns>
    private async Task<bool> HandleSingleItemDownloadAsync(MailItemViewModel mailItemViewModel)
    {
        // A transfer that gets superseded still runs to completion so the MIME lands in the cache,
        // but from that moment it must not touch the reader's progress.
        var downloadVersion = _loadVersion;

        _downloadLoadVersion = downloadVersion;

        try
        {
            // Only IMAP reports transferred bytes. Everything else has to show a marquee, or the
            // download reads as a hung reader.
            await ExecuteUIThread(() => IsIndetermineProgress = true);

            // Download missing MIME message using SynchronizationManager
            await _synchronizationManager.DownloadMimeMessageAsync(
                mailItemViewModel.MailCopy,
                mailItemViewModel.MailCopy.AssignedAccount.Id).ConfigureAwait(false);

            return false;
        }
        catch (OperationCanceledException)
        {
            Log.Information("MIME download is canceled.");
            return false;
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
            return true;
        }
        finally
        {
            if (downloadVersion == _loadVersion)
            {
                await ExecuteUIThread(ResetProgress);
            }
        }
    }

    private async Task RenderAsync(MailItemViewModel mailItemViewModel, CancellationToken cancellationToken = default)
    {
        ResetProgress();
        var loadVersion = _loadVersion;
        var isMimeExists = await _mimeFileService.IsMimeExistAsync(mailItemViewModel.MailCopy.AssignedAccount.Id, mailItemViewModel.MailCopy.FileId);

        cancellationToken.ThrowIfCancellationRequested();

        if (isMimeExists)
        {
            _ = ShowSkeletonIfStillLoadingAsync(loadVersion);
        }
        else
        {
            await ExecuteUIThread(() =>
            {
                if (loadVersion == _loadVersion)
                    ShowLoadingSkeleton();
            });

            var downloadFailureReported = await HandleSingleItemDownloadAsync(mailItemViewModel);

            // A download can take seconds, which is long enough for the user to select something else.
            // The transfer still finishes and caches the MIME; it just no longer owns the reader.
            cancellationToken.ThrowIfCancellationRequested();

            // The download returns without a file when the account needs attention, the device is
            // offline, or the server rejects the request. Reading the MIME then throws, so report
            // the state once and leave the reader empty.
            isMimeExists = await _mimeFileService.IsMimeExistAsync(mailItemViewModel.MailCopy.AssignedAccount.Id, mailItemViewModel.MailCopy.FileId);

            cancellationToken.ThrowIfCancellationRequested();

            if (!isMimeExists)
            {
                if (!downloadFailureReported)
                    ShowMissingMimeMessage(mailItemViewModel.MailCopy.AssignedAccount);

                return;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Find the MIME for this item and render it.
        var mimeMessageInformation = await _mimeFileService.GetMimeMessageInformationAsync(mailItemViewModel.MailCopy.FileId,
                                                                                           mailItemViewModel.MailCopy.AssignedAccount.Id,
                                                                                           cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        if (mimeMessageInformation == null)
        {
            _dialogService.InfoBarMessage(Translator.Info_MessageCorruptedTitle, Translator.Info_MessageCorruptedMessage, InfoBarMessageType.Error);
            return;
        }

        // Before the invitation load: two readers of one message at the same time damage each other's position in it.
        await OpenMessageAsync(mimeMessageInformation).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        initializedMailItemViewModel = mailItemViewModel;

        // The invitation load reads the card's version, so the reset has to land before it starts.
        await ExecuteUIThread(() =>
        {
            ResetInvitation();
            ResetReadReceipt();
            CurrentMailItemDisplayInformation = mailItemViewModel;
        });

        BeginInvitationLoad(mailItemViewModel, mimeMessageInformation.MimeMessage, cancellationToken);
        BeginLinkedItemsLoad(mailItemViewModel);
        await RenderAsync(mimeMessageInformation);

        _ = LoadReadReceiptAsync(mailItemViewModel, mimeMessageInformation.MimeMessage, cancellationToken);
    }

    /// <param name="transientMode">Applied to this render only and never remembered, for Load once on a Block rule.</param>
    private async Task RenderAsync(MimeMessageInformation mimeMessageInformation, RemoteContentMode? transientMode = null)
    {
        var openPgpMessage = await OpenMessageAsync(mimeMessageInformation).ConfigureAwait(false);
        var message = openPgpMessage.Message;
        var messagePath = mimeMessageInformation.Path;

        initializedMimeMessageInformation = mimeMessageInformation;

        // TODO: Handle S/MIME decryption.
        // initializedMimeMessageInformation.MimeMessage.Body is MultipartSigned

        var renderingOptions = PreferencesService.GetRenderingOptions();
        var mailCopy = initializedMailItemViewModel?.MailCopy;
        var isJunk = mailCopy?.AssignedFolder?.RoleInMailbox == SpecialFolderType.Junk;
        var decision = await ResolveRemoteContentDecisionAsync(mailCopy, message, messagePath, isJunk);

        if (transientMode is RemoteContentMode oneTimeMode)
            decision = decision with { EffectiveMode = oneTimeMode };

        renderingOptions.RemoteContent = decision.EffectiveMode;

        // Prepare account contacts info in advance, to avoid UI shifts after clearing collections.
        var ownAddresses = await GetOwnAddressesAsync(mailCopy?.AssignedAccount);
        var toAccountContacts = await GetAccountContacts(message.To, ownAddresses);
        var ccAccountContacts = await GetAccountContacts(message.Cc, ownAddresses);
        var bccAccountContacts = await GetAccountContacts(message.Bcc, ownAddresses);

        var messageReader = MessageReader;
        var cancellationToken = renderCancellationTokenSource.Token;
        var messageRenderVersion = Interlocked.Increment(ref _messageRenderVersion);
        var (readerParts, isIndexed) = await GetReaderAttachmentPartsAsync(openPgpMessage.IsEncrypted ? null : mailCopy, message, cancellationToken);
        var indexedMailItem = initializedMailItemViewModel;
        var toDisplay = MailRecipientDisplay.ShowsRecipients(mailCopy)
            ? MailRecipientDisplay.Format(message.To?.Mailboxes.Select(mailbox => ((string)mailbox.Name, (string)mailbox.Address)))
            : null;

        await ExecuteUIThread(() =>
        {
            if (isIndexed)
                indexedMailItem?.ApplyIndexedAttachmentCount(readerParts.Parts.Count(static part => !part.IsInline));

            if (toDisplay != null)
                indexedMailItem?.ApplyToDisplay(toDisplay);

            // A message reader returns the attachments later, and ApplyRenderModel swaps them in with the
            // body, so the previous message's stay on screen until then instead of blinking out.
            if (messageReader == null)
            {
                Attachments.Clear();
                DisplayedAttachments.Clear();
            }

            ToItems.Clear();
            CcItems.Clear();
            BccItems.Clear();
            IsShowingAllAttachments = false;

            foreach (var item in toAccountContacts)
                ToItems.Add(item);
            foreach (var item in ccAccountContacts)
                CcItems.Add(item);
            foreach (var item in bccAccountContacts)
                BccItems.Add(item);

            Subject = string.IsNullOrWhiteSpace(message.Subject) ? Translator.MailItemNoSubject : message.Subject;

            // TODO: FromName and FromAddress is probably not correct here for mail lists.
            FromAddress = message.From.Mailboxes.FirstOrDefault()?.Address ?? Translator.UnknownAddress;
            FromName = message.From.Mailboxes.FirstOrDefault()?.Name ?? Translator.UnknownSender;

            // Use the received date from MailCopy if available, otherwise fall back to the sent date from MIME message
            CreationDate = initializedMailItemViewModel?.MailCopy.CreationDate ?? message.Date.UtcDateTime;
        });

        if (messageReader != null)
        {
            // Without its ids the reader keeps nothing it finds in the text, which must not outlive a decrypted message.
            var storedMail = !openPgpMessage.IsEncrypted && mailCopy is { IsDraft: false, AssignedAccount: { } owner } && mailCopy.FileId != Guid.Empty
                ? (AccountId: (Guid?)owner.Id, FileId: (Guid?)mailCopy.FileId)
                : (AccountId: null, FileId: null);
            var request = new MailMessageRenderRequest(
                message, messagePath, renderingOptions, IsReaderViewEnabled, storedMail.AccountId, storedMail.FileId);
            MailRenderModel? readerModel = null;

            await ExecuteUIThreadAsync(async () => readerModel = await messageReader.RenderAsync(request, cancellationToken))
                .ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            if (readerModel == null)
                throw new InvalidOperationException("The message reader returned no render model.");

            await ExecuteUIThread(() =>
            {
                // A newer load or a newer render of this message owns the reader page now.
                if (cancellationToken.IsCancellationRequested || messageRenderVersion != _messageRenderVersion)
                    return;

                CurrentOpenPgpMessage = openPgpMessage;
                ApplyRenderModel(readerModel, readerParts, decision, isJunk, transientMode.HasValue);
            }).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The attachments the reader lists. Reading a stored message also indexes it, so the person hub and the mail
    /// list agree with what the reader shows.
    /// </summary>
    private async Task<(MailAttachmentPartList Parts, bool IsIndexed)> GetReaderAttachmentPartsAsync(MailCopy mailCopy, MimeMessage message, CancellationToken cancellationToken)
    {
        var owner = mailCopy?.AssignedAccount;

        if (owner != null && mailCopy.FileId != Guid.Empty && _attachmentIndex != null)
        {
            try
            {
                return (await _attachmentIndex.EnsureIndexedAsync(owner.Id, mailCopy.FileId, message, cancellationToken), true);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not index the attachments of the message being read.");
            }
        }

        return (MailAttachmentParts.Enumerate(message, _mimeFileService.SecureMimeContextFactory), false);
    }

    private void ApplyRenderModel(MailRenderModel renderModel, MailAttachmentPartList readerParts, RemoteContentDecision decision, bool isJunk, bool isTransient)
    {
        ResetPrivacyState();

        // Heads refresh their remote content bars when CurrentRenderModel changes, so the
        // privacy state has to be current before it is assigned.
        ApplyPrivacyState(renderModel, decision, isJunk, isTransient);
        CurrentRenderModel = renderModel;

        Attachments.Clear();
        DisplayedAttachments.Clear();

        foreach (var attachment in readerParts.Parts.Where(static part => !part.IsInline))
        {
            var attachmentViewModel = new MailAttachmentViewModel(attachment.Part);
            Attachments.Add(attachmentViewModel);
            BeginAttachmentInspection(attachmentViewModel, renderCancellationTokenSource.Token);
        }

        RefreshDisplayedAttachments();

        StatePersistenceService.IsReadingMail = true;
    }

    private async Task<HashSet<string>> GetOwnAddressesAsync(MailAccount? account)
    {
        var ownAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (account == null)
            return ownAddresses;

        if (!string.IsNullOrWhiteSpace(account.Address))
            ownAddresses.Add(account.Address.Trim());

        // Every stored alias counts as the user's own address, whatever its verification or send capability.
        var aliases = await _accountService.GetAccountAliasesAsync(account.Id).ConfigureAwait(false);

        foreach (var alias in aliases ?? [])
        {
            if (!string.IsNullOrWhiteSpace(alias.AliasAddress))
                ownAddresses.Add(alias.AliasAddress.Trim());
        }

        return ownAddresses;
    }

    private async Task<List<AccountContactViewModel>> GetAccountContacts(InternetAddressList internetAddresses, HashSet<string> ownAddresses)
    {
        List<AccountContactViewModel> accounts = [];
        foreach (var item in internetAddresses)
        {
            if (item is MailboxAddress mailboxAddress)
            {
                var foundContact = await _contactService.GetContactByAddressAsync(CurrentMailAccountId, mailboxAddress.Address).ConfigureAwait(false)
                    ?? new AccountContact() { Name = mailboxAddress.Name, Address = mailboxAddress.Address };

                var contactViewModel = new AccountContactViewModel(foundContact);

                // Make sure that user account first in the list.
                if (!string.IsNullOrWhiteSpace(contactViewModel.Address) && ownAddresses.Contains(contactViewModel.Address.Trim()))
                {
                    contactViewModel.IsMe = true;
                    accounts.Insert(0, contactViewModel);
                }
                else
                {
                    accounts.Add(contactViewModel);
                }
            }
            else if (item is GroupAddress groupAddress)
            {
                accounts.AddRange(await GetAccountContacts(groupAddress.Members, ownAddresses));
            }
        }

        if (accounts.Count > 0)
            accounts[^1].IsSemicolon = false;

        return accounts;
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);

        renderCancellationTokenSource?.Cancel();

        CurrentDownloadPercentage = 0d;
        IsMailContentReady = false;
        IsLoadingMailContent = false;

        initializedMailItemViewModel = null;
        initializedMimeMessageInformation = null;
        _openedMessage = null;
        CurrentMailItemDisplayInformation = null;
        ResetInvitation();
        ResetReadReceipt();
        ResetLinkedItems();
        ResetFind();
        StopReadAloud();

        StatePersistenceService.IsReadingMail = false;
    }

    private void ResetProgress()
    {
        CurrentDownloadPercentage = 0;
        IsIndetermineProgress = false;
    }

    private void InitializeCommandBarItems()
    {
        var assignedFolder = initializedMailItemViewModel?.MailCopy.AssignedFolder;

        if (initializedMailItemViewModel != null && assignedFolder == null)
        {
            Log.Warning("Skipping folder-specific mail commands because AssignedFolder is missing for {MailUniqueId}",
                initializedMailItemViewModel.MailCopy.UniqueId);
        }

        var context = new ReaderCommandContext
        {
            HasMailItem = initializedMailItemViewModel != null && assignedFolder != null,
            IsDraft = initializedMailItemViewModel?.IsDraft ?? false,
            IsRead = initializedMailItemViewModel?.IsRead ?? false,
            IsFlagged = initializedMailItemViewModel?.IsFlagged ?? false,
            FolderType = assignedFolder?.SpecialFolderType ?? SpecialFolderType.Other,
            HasMimeMessage = initializedMimeMessageInformation?.MimeMessage != null,
            CanExportPdf = PlatformCapabilities.PdfExport,
            CanPrint = PlatformCapabilities.Printing,
            CanFind = MessageFinder is not null
        };

        var menuItems = ReaderCommandLayout.CreateMenuItems(ReaderCommandLayout.Parse(PreferencesService.ReaderCommandLayout), context);

        if (CreateReadAloudMenuItem() is { } readAloudItem)
            menuItems.Add(readAloudItem);

        // Snooze, Ignore and Block are not arrangeable reader actions, so they always sit in the More menu.
        if (context.HasMailItem && _contextMenuItemService != null && initializedMailItemViewModel != null)
        {
            menuItems.AddRange(_contextMenuItemService
                .GetMailItemRenderMenuActions(initializedMailItemViewModel.MailCopy, IsDarkWebviewRenderer)
                .Where(item => MailTriageCoordinator.IsTriageOperation(item.Operation))
                .Select(item => MailOperationMenuItem.Create(item.Operation, item.IsEnabled, isSecondaryMenuItem: true)));
        }

        ServerScheduledSendUtc = initializedMailItemViewModel?.MailCopy.ServerScheduledSendUtc;
        MenuItems = ServerScheduledSendUtc.HasValue ? [] : menuItems;
    }

    protected override async void OnMailUpdated(MailCopy updatedMail, EntityUpdateSource source, MailCopyChangeFlags changedProperties)
    {
        base.OnMailUpdated(updatedMail, source, changedProperties);

        if (initializedMailItemViewModel == null) return;

        // Check if the updated mail is the same mail item we are rendering.
        // This is done with UniqueId to include FolderId into calculations.
        if (initializedMailItemViewModel.MailCopy.UniqueId != updatedMail.UniqueId) return;

        await ExecuteUIThread(() => { InitializeCommandBarItems(); });
    }

    protected override async void OnMailStateUpdated(MailStateChange updatedState, EntityUpdateSource source)
    {
        base.OnMailStateUpdated(updatedState, source);

        if (initializedMailItemViewModel == null || updatedState == null)
            return;

        if (initializedMailItemViewModel.MailCopy.UniqueId != updatedState.UniqueId)
            return;

        await ExecuteUIThread(() =>
        {
            initializedMailItemViewModel.ApplyStateChanges(updatedState.IsRead, updatedState.IsFlagged);
            InitializeCommandBarItems();
        });
    }

    public async void Receive(BlockedSendersChanged message)
    {
        if (initializedMailItemViewModel == null) return;

        await ExecuteUIThread(InitializeCommandBarItems);
    }

    public async void Receive(IgnoredThreadChanged message)
    {
        if (initializedMailItemViewModel?.MailCopy is not { } mail
            || mail.AssignedAccount?.Id != message.AccountId
            || mail.ThreadId != message.ThreadId)
        {
            return;
        }

        await ExecuteUIThread(InitializeCommandBarItems);
    }

    protected override async void OnMailRemoved(MailCopy removedMail, EntityUpdateSource source)
    {
        base.OnMailRemoved(removedMail, source);

        if (initializedMailItemViewModel?.MailCopy == null)
            return;

        if (initializedMailItemViewModel.MailCopy.UniqueId != removedMail.UniqueId)
            return;

        await ExecuteUIThread(() =>
        {
            StopReadAloud();
            CloseRequested?.Invoke(this, EventArgs.Empty);
        });
    }

    [RelayCommand]
    private async Task OpenAttachmentAsync(MailAttachmentViewModel attachmentViewModel)
    {
        if (attachmentViewModel == null || initializedMimeMessageInformation == null || _attachmentActions == null)
            return;

        await _attachmentActions.OpenAsync(attachmentViewModel, initializedMimeMessageInformation.Path);
    }

    [RelayCommand]
    private async Task CopyAttachmentAsync(MailAttachmentViewModel attachmentViewModel)
    {
        if (attachmentViewModel == null || initializedMimeMessageInformation == null || _attachmentActions == null)
            return;

        await _attachmentActions.CopyAsync(attachmentViewModel, initializedMimeMessageInformation.Path);
    }

    [RelayCommand]
    private async Task SaveAttachmentAsync(MailAttachmentViewModel attachmentViewModel)
    {
        if (attachmentViewModel == null || _attachmentActions == null)
            return;

        await _attachmentActions.SaveAsync(attachmentViewModel);
    }

    /// <summary>True when Save uses the folder chosen in Settings, so Save as is offered to pick another one.</summary>
    public bool CanSaveAttachmentAs => _attachmentActions?.HasDefaultSaveFolder == true;

    [RelayCommand]
    private async Task SaveAttachmentAsAsync(MailAttachmentViewModel attachmentViewModel)
    {
        if (attachmentViewModel == null || _attachmentActions == null)
            return;

        await _attachmentActions.SaveAsync(attachmentViewModel, chooseFolder: true);
    }

    [RelayCommand]
    private void ShowAllAttachments()
    {
        IsShowingAllAttachments = true;
    }

    partial void OnIsShowingAllAttachmentsChanged(bool value)
    {
        RefreshDisplayedAttachments();
    }

    private void RefreshDisplayedAttachments()
    {
        DisplayedAttachments.Clear();

        var attachmentsToDisplay = IsShowingAllAttachments
            ? Attachments
            : Attachments.Take(AttachmentPreviewLimit);

        foreach (var attachment in attachmentsToDisplay)
        {
            DisplayedAttachments.Add(attachment);
        }

        OnPropertyChanged(nameof(CanShowAllAttachments));
    }

    [RelayCommand]
    private async Task SaveAllAttachmentsAsync()
    {
        var pickedPath = _attachmentActions != null
            ? await _attachmentActions.GetSaveFolderAsync()
            : await _dialogService.PickFolderAsync();

        if (string.IsNullOrEmpty(pickedPath)) return;

        try
        {
            var failedAttachmentCount = 0;
            foreach (var attachmentViewModel in Attachments)
            {
                var result = await _attachmentFileService.SaveAsync(
                    attachmentViewModel.CreateFileSource(AttachmentFileOrigin.Received),
                    pickedPath);

                if (!result.IsSuccess)
                    failedAttachmentCount++;
            }

            if (failedAttachmentCount == 0)
            {
                if (_attachmentActions != null)
                    _attachmentActions.ShowSaved(pickedPath);
                else
                    _dialogService.InfoBarMessage(Translator.Info_AttachmentSaveSuccessTitle, Translator.Info_AttachmentSaveSuccessMessage, InfoBarMessageType.Success);
            }
            else
            {
                Log.Warning("Failed to save {FailedAttachmentCount} of {AttachmentCount} attachments.", failedAttachmentCount, Attachments.Count);
                _dialogService.InfoBarMessage(Translator.Info_AttachmentSaveFailedTitle, Translator.Info_AttachmentSaveFailedMessage, InfoBarMessageType.Error);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save attachment.");

            _dialogService.InfoBarMessage(Translator.Info_AttachmentSaveFailedTitle, Translator.Info_AttachmentSaveFailedMessage, InfoBarMessageType.Error);
        }
    }

    private async Task SaveAsPdfAsync()
    {
        try
        {
            var pickedFolder = await _dialogService.PickFolderAsync();

            if (string.IsNullOrEmpty(pickedFolder)) return;

            var pdfFilePath = Path.Combine(pickedFolder, $"{GetSuggestedSaveAsFileName()}.pdf");

            if (PrintPresenter == null)
                throw new PlatformNotSupportedException("PDF presentation is unavailable.");

            var result = await PrintPresenter.ExportPdfAsync(pdfFilePath);
            result.ThrowIfNotSucceeded();
            bool isSaved = result.IsSuccess;

            if (isSaved)
            {
                _dialogService.InfoBarMessage(Translator.Info_PDFSaveSuccessTitle,
                    string.Format(Translator.Info_PDFSaveSuccessMessage, pdfFilePath),
                    InfoBarMessageType.Success);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save as PDF.");
            _dialogService.InfoBarMessage(Translator.Info_PDFSaveFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }

    private async Task SaveAsEmlAsync()
    {
        try
        {
            if (initializedMimeMessageInformation?.MimeMessage == null)
            {
                _dialogService.InfoBarMessage(Translator.Info_EMLSaveFailedTitle, Translator.Info_ComposerMissingMIMEMessage, InfoBarMessageType.Error);
                return;
            }

            var pickedFolder = await _dialogService.PickFolderAsync();

            if (string.IsNullOrEmpty(pickedFolder)) return;

            var fileName = $"{GetSuggestedSaveAsFileName()}.eml";
            var emlFilePath = Path.Combine(pickedFolder, fileName);

            await using (var stream = await _fileService.GetFileStreamAsync(pickedFolder, fileName))
            {
                await initializedMimeMessageInformation.MimeMessage.WriteToAsync(stream);
            }

            _dialogService.InfoBarMessage(
                Translator.Info_EMLSaveSuccessTitle,
                string.Format(Translator.Info_EMLSaveSuccessMessage, emlFilePath),
                InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save as EML.");
            _dialogService.InfoBarMessage(Translator.Info_EMLSaveFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }

    private async Task<PrintingResult> PrintAsync()
    {
        if (!PlatformCapabilities.Printing || PrintPresenter == null)
            return PrintingResult.Unavailable;

        var printTitle = string.IsNullOrWhiteSpace(Subject)
            ? Translator.MailItemNoSubject
            : Subject;

        return await PrintPresenter.PrintAsync(new MailPrintRequest(printTitle));
    }

    private void BeginAttachmentInspection(MailAttachmentViewModel attachmentViewModel, CancellationToken cancellationToken)
    {
        if (_attachmentFileService == null)
            return;

        var inspection = _attachmentFileService
            .InspectAsync(attachmentViewModel.CreateFileSource(AttachmentFileOrigin.Received), cancellationToken)
            .AsTask();
        attachmentViewModel.BeginInspection(inspection);
        _ = ApplyAttachmentInspectionAsync(attachmentViewModel, inspection);
    }

    private async Task ApplyAttachmentInspectionAsync(
        MailAttachmentViewModel attachmentViewModel,
        Task<ContentTypeDetectionResult> inspection)
    {
        try
        {
            var detection = await inspection.ConfigureAwait(false);
            await ExecuteUIThread(() => attachmentViewModel.ContentTypeDetection = detection).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private string GetSuggestedSaveAsFileName()
    {
        var suggestedName = initializedMailItemViewModel?.FromAddress;

        if (string.IsNullOrWhiteSpace(suggestedName))
        {
            suggestedName = string.IsNullOrWhiteSpace(Subject) ? Translator.MailItemNoSubject : Subject;
        }

        return SanitizeFileNamePart(suggestedName);
    }

    private static string SanitizeFileNamePart(string value)
    {
        var invalidCharacters = Path.GetInvalidFileNameChars();
        var sanitizedChars = value.Trim().ToCharArray();

        for (var i = 0; i < sanitizedChars.Length; i++)
        {
            if (Array.IndexOf(invalidCharacters, sanitizedChars[i]) >= 0)
            {
                sanitizedChars[i] = '_';
            }
        }

        var sanitized = new string(sanitizedChars).Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? "email" : sanitized;
    }

    void ITransferProgress.Report(long bytesTransferred, long totalSize)
    {
        // A superseded transfer keeps running to completion, but it must not drive the reader.
        if (_downloadLoadVersion != _loadVersion) return;

        _ = ExecuteUIThread(() =>
        {
            IsIndetermineProgress = false;
            CurrentDownloadPercentage = bytesTransferred * 100 / Math.Max(1, totalSize);
        });
    }

    // For upload.
    void ITransferProgress.Report(long bytesTransferred) { }

    public void Receive(PreferenceChangedMessage message)
    {
        if (message.PropertyName == nameof(IPreferencesService.ReaderCommandLayout))
        {
            _ = ExecuteUIThread(InitializeCommandBarItems);
        }
        else if (message.PropertyName == nameof(IPreferencesService.ReaderContentTheme))
        {
            _ = ExecuteUIThread(() => IsDarkWebviewRenderer = GetReaderThemeIsDark(_underlyingThemeService.IsUnderlyingThemeDark()));
        }
        else if (message.PropertyName == nameof(IPreferencesService.ReaderDarkModeMethod))
        {
            _ = ExecuteUIThread(() => ReaderDarkModeMethod = PreferencesService.ReaderDarkModeMethod);
        }
    }

    public void Receive(ThumbnailAdded message)
    {
        _ = ExecuteUIThread(() =>
        {
            UpdateThumbnails(ToItems, message.Email);
            UpdateThumbnails(CcItems, message.Email);
            UpdateThumbnails(BccItems, message.Email);
        });
    }

    private static void UpdateThumbnails(ObservableCollection<AccountContactViewModel> items, string email)
    {
        if (items.Count == 0) return;

        foreach (var item in items)
        {
            if (item.Address.Equals(email, StringComparison.OrdinalIgnoreCase))
            {
                item.ThumbnailUpdatedEvent = !item.ThumbnailUpdatedEvent;
            }
        }
    }

    [RelayCommand]
    private async Task ShowSmimeSigningCertificateInfoAsync()
    {
        if (IsSmimeSigned)
        {
            MimePart signaturePart;
            if (initializedMimeMessageInformation?.MimeMessage?.Body is MultipartSigned signed && signed[1] is MimePart signaturePart1)
            {
                signaturePart = signaturePart1;
            }
            else if (initializedMimeMessageInformation?.MimeMessage?.Body is ApplicationPkcs7Mime pkcs7)
            {
                signaturePart = null;
            }
            else
            {
                //_dialogService.InfoBarMessage(Translator.Info_SmimeSignatureNotFoundTitle, Translator.Info_SmimeSignatureNotFoundMessage, InfoBarMessageType.Error);
                return;
            }

            string info = $"{Translator.SmimeSignaturesInMessage}:\n";
            foreach (var (signature, valid) in CurrentRenderModel.Signatures)
            {
                info += string.Format(Translator.SmimeSignatureEntry, valid ? "✅" : "❌", signature.SignerCertificate.Name, signature.SignerCertificate.Fingerprint, signature.SignerCertificate.CreationDate, signature.SignerCertificate.ExpirationDate);
            }
            await ShowSmimeCertificateInfoAsync(signaturePart, info, Translator.SmimeSigningCertificateInfoTitle);
        }

    }

    private async Task ShowSmimeCertificateInfoAsync(MimePart certificateAttachment, string additionalInfo = "", string title = null)
    {
        {
            if (certificateAttachment == null)
            {
                await _dialogService.ShowConfirmationDialogAsync(
                    $"{additionalInfo}\n{Translator.SmimeNoCertificateFileFound}", title ?? Translator.SmimeCertificateInfoTitle, Translator.Buttons_OK);
                return;
            }
            var fileName = certificateAttachment.FileName ?? "smime.p7s";
            var contentType = certificateAttachment.ContentType?.MimeType ?? "application/pkcs7-signature";
            var size = certificateAttachment.Content?.Stream?.Length ?? 0;
            var info = string.Format(Translator.SmimeCertificateFileInfo, fileName, contentType, size);

            var result = await _dialogService.ShowConfirmationDialogAsync(
                $"{additionalInfo}\n{info}", title ?? Translator.SmimeCertificateInfoTitle,
                Translator.SmimeSaveCertificate);
            if (result)
            {
                var pickedPath = await _dialogService.PickFilePathAsync(fileName);
                if (!string.IsNullOrEmpty(pickedPath))
                {
                    var pickedDirectory = Path.GetDirectoryName(pickedPath);
                    var pickedFileName = Path.GetFileName(pickedPath);
                    await using (var stream = await _fileService.GetFileStreamAsync(pickedDirectory, pickedFileName))
                    {
                        await certificateAttachment.Content!.DecodeToAsync(stream);
                    }

                    _dialogService.InfoBarMessage(Translator.SmimeCertificate, string.Format(Translator.SmimeCertificateSavedTo, pickedPath),
                        InfoBarMessageType.Success);
                }
            }
        }
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();

        Messenger.Register<ThumbnailAdded>(this);
        Messenger.Register<PreferenceChangedMessage>(this);
        Messenger.Register<RemoteContentRulesChangedMessage>(this);
        Messenger.Register<ItemLinksChanged>(this);
        Messenger.Register<ReadReceiptAnswerChanged>(this);
        Messenger.Register<BlockedSendersChanged>(this);
        Messenger.Register<IgnoredThreadChanged>(this);
        Messenger.Register<MailingListChanged>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();

        Messenger.Unregister<ThumbnailAdded>(this);
        Messenger.Unregister<PreferenceChangedMessage>(this);
        Messenger.Unregister<RemoteContentRulesChangedMessage>(this);
        Messenger.Unregister<ItemLinksChanged>(this);
        Messenger.Unregister<ReadReceiptAnswerChanged>(this);
        Messenger.Unregister<BlockedSendersChanged>(this);
        Messenger.Unregister<IgnoredThreadChanged>(this);
        Messenger.Unregister<MailingListChanged>(this);
    }
}
