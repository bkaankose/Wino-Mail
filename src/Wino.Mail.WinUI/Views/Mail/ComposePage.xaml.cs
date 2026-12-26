using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.WinUI.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using MimeKit;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Core.Preview;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Reader;
using Wino.Editor;
using Wino.Mail.Controls.ContextFlyout;
using Wino.Mail.Controls.Core.ContextFlyout;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI;
using Wino.Mail.WinUI.Controls;
using Wino.Mail.WinUI.Extensions;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Models;
using Wino.Mail.WinUI.Rendering;
using Wino.Mail.Rendering;
using Wino.Core.Domain.Messaging.Client.Mails;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Mail;

public sealed partial class ComposePage : ComposePageAbstract,
    IPopoutClient,
    IRecipient<ApplicationThemeChanged>,
    IRecipient<WinoIntelligenceAccessChanged>
{
    private const int InitialFocusRetryCount = 3;
    private EngineMailEditorSession EditorSession => ComposeEditor.Session;

    // Used only on the UI thread.
    private static readonly HashSet<ComposePage> OpenComposers = [];
    private Task? _closeTask;

    private bool _isPoppedOut;
    private bool _isInitialFocusHandled;
    private bool _shouldApplyInitialFocus;
    private bool _hasLoaded;
    private bool _isEditorLastTextInput;
    private bool _shouldReturnFocusToEditor;
    private bool _isNavigatingFrom;
    private bool _isDraftSaveAnnouncementPending;
    // The editor session lives as long as the page instance, so a disposed editor stays disposed even if the page is navigated to again.
    private bool _isEditorDisposed;
    private int _isExecutingEditorShortcut;
    private bool _isApplicationThemeDark;
    private bool _isSpellCheckEnabled;
    private string _spellCheckLanguageCode = string.Empty;
    private CancellationTokenSource? _editorLifecycleCancellationSource;
    private readonly Dictionary<TokenizingTextBox, RecipientSuggestionState> _recipientSuggestions = [];

    public bool SupportsPopOut => !_isPoppedOut;
    private bool IsEditorUnavailable => _isNavigatingFrom || _isEditorDisposed;
    public bool HasEditorKeyboardFocus => ComposeEditor.HasKeyboardFocus;
    public event EventHandler<PopOutRequestedEventArgs>? PopOutRequested;
    public event EventHandler<PopoutHostActionRequestedEventArgs>? HostActionRequested;

    public Visibility GetPopOutButtonVisibility() => SupportsPopOut ? Visibility.Visible : Visibility.Collapsed;

    public InfoBarSeverity GetScheduledSendSeverity(bool isFailed) => isFailed ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;

    private readonly List<IDisposable> _disposables = [];
    private readonly IKeyboardShortcutService _keyboardShortcutService = WinoApplication.Current.Services.GetRequiredService<IKeyboardShortcutService>();
    private readonly IWinoLogger _logger = WinoApplication.Current.Services.GetRequiredService<IWinoLogger>();

    public ComposePage()
    {
        InitializeComponent();
        _isApplicationThemeDark = WinoApplication.Current.UnderlyingThemeService.IsUnderlyingThemeDark();
        ComposeEditor.IsEditorDarkMode = _isApplicationThemeDark;
        ViewModel.CloseRequested += ViewModel_CloseRequested;
        BuildRewriteModesFlyout();
        RegisterFollowUpChoices();
    }

    // IsDraftBusy only covers server work on the draft (creating it, sending a local copy to the server); Windows saves
    // typed changes when the composer is left. The indicator's Visibility starts Visible, so it cannot tell when saving
    // started, and the draft can already be busy when the page arrives.
    private void ViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ComposePageViewModel.IsDraftBusy))
            return;

        if (ViewModel.IsDraftBusy)
        {
            _isDraftSaveAnnouncementPending = true;
            return;
        }

        var shouldAnnounce = _isDraftSaveAnnouncementPending && !IsEditorUnavailable && !ViewModel.IsDraftSyncFailed;
        _isDraftSaveAnnouncementPending = false;

        if (shouldAnnounce)
            Announce(Translator.Composer_DraftSavedAnnouncement);
    }

    // Handled always: otherwise the ComboBox would push the raw text into SelectedItem, which holds an alias.
    private void FromAddressSubmitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args)
    {
        args.Handled = true;

        if (!ViewModel.TrySelectFromAddress(args.Text))
            sender.Text = ViewModel.SelectedAlias?.AliasAddress ?? string.Empty;
    }

    private void Announce(string text)
    {
        ComposeAnnouncementText.Text = text;

        // The peer reads the new text on the next tick; raised at once, screen readers can speak the previous one.
        DispatcherQueue.TryEnqueue(() =>
        {
            var peer = FrameworkElementAutomationPeer.FromElement(ComposeAnnouncementText)
                ?? FrameworkElementAutomationPeer.CreatePeerForElement(ComposeAnnouncementText);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });
    }

    // The choice follows IsChecked rather than Click: a screen reader toggles a radio item through UI Automation without clicking it.
    private void RegisterFollowUpChoices()
    {
        foreach (var item in FollowUpFlyout.Items.OfType<RadioMenuFlyoutItem>())
        {
            item.RegisterPropertyChangedCallback(RadioMenuFlyoutItem.IsCheckedProperty, FollowUpChoiceCheckedChanged);
        }
    }

    private void FollowUpChoiceCheckedChanged(DependencyObject sender, DependencyProperty property)
    {
        if (sender is RadioMenuFlyoutItem { IsChecked: true, Tag: int days } && ViewModel.FollowUpDays != days)
        {
            ViewModel.SetFollowUpDaysCommand.Execute(days);
        }
    }

    /// <summary>One menu item per tone, in catalog order. Choosing one rewrites the draft.</summary>
    private void BuildRewriteModesFlyout()
    {
        ComposeRewriteModesFlyout.Items.Clear();
        foreach (var mode in ViewModel.RewriteSession.Modes)
        {
            var item = new MenuFlyoutItem
            {
                Text = mode.Label,
                Command = ViewModel.RewriteSession.RewriteCommand,
                CommandParameter = mode.Mode,
            };
            AutomationProperties.SetAutomationId(item, $"ComposeRewriteMode_{mode.Mode}");
            ComposeRewriteModesFlyout.Items.Add(item);
        }
    }

    public HostedPopoutDescriptor GetPopoutDescriptor()
    {
        var title = string.IsNullOrWhiteSpace(ViewModel.Subject) ? Translator.Draft : ViewModel.Subject;
        var draftId = ViewModel.CurrentMailDraftItem?.MailCopy?.UniqueId.ToString("N") ?? title;

        return new HostedPopoutDescriptor(
            $"compose-{draftId}",
            title,
            1180,
            860,
            760,
            600,
            nameof(ComposePage));
    }

    public void OnPopoutStateChanged(bool isPoppedOut)
    {
        // Read before the page leaves its window: the move itself shifts the focus.
        _shouldReturnFocusToEditor = isPoppedOut && _isEditorLastTextInput;
        _isPoppedOut = isPoppedOut;
        Bindings.Update();
    }

    public WinoIconGlyph GetEditorThemeIcon(bool isDarkMode) => isDarkMode ? WinoIconGlyph.LightEditor : WinoIconGlyph.DarkEditor;

    public string GetEditorThemeToolTip(bool isDarkMode) => isDarkMode ? Translator.Composer_LightTheme : Translator.Composer_DarkTheme;

    private async void ToggleEditorThemeClicked(object sender, RoutedEventArgs e)
    {
        try { await EditorSession.SetThemeAsync(!ComposeEditor.IsEditorDarkMode); }
        catch (ObjectDisposedException) when (IsEditorUnavailable)
        {
            // The click raced the composer closing; the editor is already gone.
        }
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(ComboBox))]
    private async void EmailTemplateSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox comboBox || comboBox.SelectedItem is not EmailTemplate template)
            return;

        try
        {
            await ViewModel.ApplyTemplateAsync(template);
        }
        catch (ObjectDisposedException) when (IsEditorUnavailable) { }

        comboBox.SelectedItem = null;
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(ComboBox))]
    private async void SignatureSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Selection the ViewModel pushed through the binding is already in the draft;
        // only a different user choice changes the body.
        if (sender is not ComboBox comboBox
            || comboBox.SelectedItem is not AccountSignature signature
            || ReferenceEquals(signature, ViewModel.SelectedSignaturePickerItem))
            return;

        try
        {
            await ViewModel.ApplySignatureCommand.ExecuteAsync(signature);
        }
        catch (ObjectDisposedException) when (IsEditorUnavailable) { }
    }

    private async Task ApplySignatureHtmlAsync(string? html, string? previousHtml)
    {
        try
        {
            await EditorSession.SetSignatureAsync(html, previousHtml);
        }
        catch (ObjectDisposedException) when (IsEditorUnavailable) { }
    }

    private async void SubjectTextBoxPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Tab || IsShiftKeyDown())
        {
            return;
        }

        e.Handled = true;
        await EditorSession.FocusEditorAsync(true);
    }

    private static bool IsShiftKeyDown()
        => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);

    private IDisposable GetSuggestionBoxDisposable(TokenizingTextBox box)
    {
        return new SuggestionBoxTextDebouncer(box, TimeSpan.FromMilliseconds(120), (senderBox, args) =>
        {
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            {
                return;
            }

            var query = senderBox.Text ?? string.Empty;
            if (query.Trim().Length >= 2)
            {
                _ = ResolveRecipientSuggestionsAsync(box, senderBox, query);
            }
            else
            {
                ClearRecipientSuggestions(box);
            }
        });
    }

    // Recipient chips and text dragged between To, Cc and Bcc would otherwise be covered by the drop zones as soon as the
    // pointer crosses the page, and could never reach the other field (#1322). File drags are not tested by format:
    // during DragOver an Explorer drag does not reliably report StorageItems yet.
    private void OnComposeGridDragOver(object sender, DragEventArgs e)
    {
        var data = e.DataView;
        var isRecipientDrag = data.Contains(RecipientDragFormat)
            || (data.Contains(StandardDataFormats.Text) && !data.Contains(StandardDataFormats.StorageItems));

        ViewModel.IsDraggingOverComposerGrid = !isRecipientDrag;
    }

    private void OnComposeGridDragLeave(object sender, DragEventArgs e)
    {
        ViewModel.IsDraggingOverComposerGrid = false;
    }

    private void OnFileDropGridDragOver(object sender, DragEventArgs e)
    {
        ViewModel.IsDraggingOverFilesDropZone = true;

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = Translator.ComposerAttachmentsDragDropAttach_Message;
        e.DragUIOverride.IsCaptionVisible = true;
        e.DragUIOverride.IsGlyphVisible = true;
        e.DragUIOverride.IsContentVisible = true;
    }

    private void OnFileDropGridDragLeave(object sender, DragEventArgs e)
    {
        ViewModel.IsDraggingOverFilesDropZone = false;
    }

    private async void OnFileDropGridFileDropped(object sender, DragEventArgs e)
    {
        try
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var storageItems = await e.DataView.GetStorageItemsAsync();
                var files = storageItems.OfType<StorageFile>();

                await AttachFiles(files);
            }
        }
        // State should be reset even when an exception occurs, otherwise the UI will be stuck in a dragging state.
        finally
        {
            ViewModel.IsDraggingOverComposerGrid = false;
            ViewModel.IsDraggingOverFilesDropZone = false;
        }
    }

    private void OnImageDropGridDragEnter(object sender, DragEventArgs e)
    {
        bool isValid = false;
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            // We can't use async/await here because DragUIOverride becomes inaccessible.
            // https://github.com/microsoft/microsoft-ui-xaml/issues/9296
            var files = e.DataView.GetStorageItemsAsync().GetAwaiter().GetResult().OfType<StorageFile>();

            foreach (var file in files)
            {
                if (IsValidImageFile(file))
                {
                    isValid = true;
                }
            }
        }

        e.AcceptedOperation = isValid ? DataPackageOperation.Copy : DataPackageOperation.None;

        if (isValid)
        {
            ViewModel.IsDraggingOverImagesDropZone = true;
            e.DragUIOverride.Caption = Translator.ComposerAttachmentsDragDropAttach_Message;
            e.DragUIOverride.IsCaptionVisible = true;
            e.DragUIOverride.IsGlyphVisible = true;
            e.DragUIOverride.IsContentVisible = true;
        }
    }

    private void OnImageDropGridDragLeave(object sender, DragEventArgs e)
    {
        ViewModel.IsDraggingOverImagesDropZone = false;
    }

    private async void OnImageDropGridImageDropped(object sender, DragEventArgs e)
    {
        try
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var storageItems = await e.DataView.GetStorageItemsAsync();
                var files = storageItems.OfType<StorageFile>();

                var imagesInformation = new List<ImageInfo>();

                foreach (var file in files)
                {
                    if (IsValidImageFile(file))
                    {
                        imagesInformation.Add(new ImageInfo
                        {
                            Data = await GetDataURL(file),
                            Name = file.Name
                        });
                    }
                }

                await EditorSession.InsertImagesAsync(
                    imagesInformation.Select(image => new EditorImageInfo(image.Data, image.Name)));
            }
        }
        // State should be reset even when an exception occurs, otherwise the UI will be stuck in a dragging state.
        finally
        {
            ViewModel.IsDraggingOverComposerGrid = false;
            ViewModel.IsDraggingOverImagesDropZone = false;
        }

        static async Task<string> GetDataURL(StorageFile file)
        {
            var mimeType = file.ContentType;

            if (string.IsNullOrWhiteSpace(mimeType) || !mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                mimeType = file.FileType.ToLowerInvariant() switch
                {
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".gif" => "image/gif",
                    ".bmp" => "image/bmp",
                    ".webp" => "image/webp",
                    ".svg" => "image/svg+xml",
                    ".ico" => "image/x-icon",
                    _ => "image/png"
                };
            }

            return $"data:{mimeType};base64,{Convert.ToBase64String(await file.ToByteArrayAsync())}";
        }
    }

    private async Task AttachFiles(IEnumerable<StorageFile> files)
    {
        if (files?.Any() != true) return;

        // Convert files to MailAttachmentViewModel.
        foreach (var file in files)
        {
            if (!await file.IsWithinAttachmentLimitAsync())
            {
                WinoApplication.Current.Services.GetRequiredService<IMailDialogService>().InfoBarMessage(
                    Translator.Info_AttachmentTooLargeTitle,
                    string.Format(Translator.Info_AttachmentTooLargeMessage, file.Name, Constants.MaximumLocalAttachmentSizeBytes / (1024 * 1024)),
                    InfoBarMessageType.Warning);
                continue;
            }

            var sharedFile = await file.ToSharedFileAsync();

            ViewModel.AddAttachment(sharedFile);
        }
    }

    private static bool IsValidImageFile(StorageFile file)
    {
        string[] allowedTypes = [".jpg", ".jpeg", ".png"];
        var fileType = file.FileType.ToLower();

        return allowedTypes.Contains(fileType);
    }

    private void DisposeDisposables()
    {
        if (_disposables.Count == 0)
            return;

        _disposables.ForEach(a => a.Dispose());
        _disposables.Clear();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _isNavigatingFrom = false;
        _closeTask = null;
        OpenComposers.Add(this);
        _editorLifecycleCancellationSource = new CancellationTokenSource();
        _shouldApplyInitialFocus = ConsumeInitialFocusRequest(e.Parameter as MailItemViewModel);
        _isInitialFocusHandled = false;
        _isSpellCheckEnabled = ViewModel.PreferencesService.IsComposerSpellCheckEnabled;
        _spellCheckLanguageCode = ViewModel.PreferencesService.ComposerSpellCheckLanguageCode;

        // The ViewModel starts loading the draft inside base.OnNavigatedTo and continues on a background thread, so
        // the editor functions are in place before that call. The engine opens the draft's MIME and writes the
        // outgoing body itself. The HTML string functions stay for what still passes one around: the rewrite
        // session, templates and signatures.
        var editorLifecycleToken = _editorLifecycleCancellationSource.Token;
        ViewModel.BodyWriter = EditorSession;
        ViewModel.TemplateEditor = EditorSession;
        ViewModel.DraftChecks = EditorSession;
        _ = EditorSession.EnableTextAnalysisAsync();
        ViewModel.RenderDraftAsyncFunc = request => RenderComposeDraftAsync(request, editorLifecycleToken);
        ViewModel.GetHTMLBodyFunction = GetEditorHtmlBodyAsync;
        ViewModel.RenderHtmlBodyAsyncFunc = html => RenderComposeHtmlAsync(html, editorLifecycleToken);
        ViewModel.ApplySignatureHtmlFunc = ApplySignatureHtmlAsync;

        _isDraftSaveAnnouncementPending = ViewModel.IsDraftBusy;
        ViewModel.PropertyChanged -= ViewModelPropertyChanged;
        ViewModel.PropertyChanged += ViewModelPropertyChanged;

        base.OnNavigatedTo(e);

        EditorCommandBar.ConfigureSpellCheckLanguages(_spellCheckLanguageCode);

        _disposables.Add(GetSuggestionBoxDisposable(ToBox));
        _disposables.Add(GetSuggestionBoxDisposable(CCBox));
        _disposables.Add(GetSuggestionBoxDisposable(BccBox));

        EditorSession.ApplicationShortcutRequested -= ComposeEditor_ApplicationShortcutRequested;
        EditorSession.ApplicationShortcutRequested += ComposeEditor_ApplicationShortcutRequested;
        SubscribeMentions();
        _keyboardShortcutService.KeyboardShortcutsChanged -= KeyboardShortcutService_KeyboardShortcutsChanged;
        _keyboardShortcutService.KeyboardShortcutsChanged += KeyboardShortcutService_KeyboardShortcutsChanged;

        _ = ViewModel.RefreshRewriteAvailabilityAsync();
    }

    private void ShowCCBCCClicked(object sender, RoutedEventArgs e)
    {
        ViewModel.IsCCBCCVisible = true;
    }

    private void PopOutButton_Click(object sender, RoutedEventArgs e)
    {
        PopOutRequested?.Invoke(this, PopOutRequestedEventArgs.Default);
    }

    private void ViewModel_CloseRequested(object? sender, EventArgs e)
    {
        if (_isPoppedOut)
        {
            HostActionRequested?.Invoke(this, new PopoutHostActionRequestedEventArgs(PopoutHostActionKind.CloseHostedInstance));
            return;
        }

        WeakReferenceMessenger.Default.Send(new DisposeRenderingFrameRequested());
    }

    private void ContactTokenContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: IContactDisplayItem contact } target || string.IsNullOrWhiteSpace(contact.Address))
            return;

        WinoContextFlyoutHelper.Show(target, args, (ContextFlyoutMenuEntry[])
        [
            new ContextFlyoutCommandEntry
            {
                Text = Translator.Buttons_Copy,
                Icon = new ContextFlyoutIcon(WinoIconGlyphs.GetGlyph(WinoIconGlyph.Copy)),
                Command = new RelayCommand(() => CopyContactAddress(contact.Address)),
                Shortcut = new ContextFlyoutShortcut("Ctrl+C", "C", Control: true),
                AutomationId = "ComposeContactCopyAddress"
            },
            new ContextFlyoutCommandEntry
            {
                Text = Translator.PersonHub_ShowPerson,
                Icon = new ContextFlyoutIcon(WinoIconGlyphs.GetGlyph(WinoIconGlyph.Person)),
                Command = new RelayCommand(() => PersonHubFlyout.ShowFor(target, contact.Address, contact.DisplayName, contact.PreviewContact, ViewModel.ComposingAccount?.Id)),
                AutomationId = "ComposeContactShowPerson"
            }
        ]);
    }

    private void EditorCommandBar_SpellCheckEnabledChanged(object? sender, SpellCheckEnabledChangedEventArgs e)
    {
        // The command bar saves the preference; the page keeps the value for the next editor render.
        _isSpellCheckEnabled = e.IsEnabled;
    }

    private void EditorCommandBar_SpellCheckLanguageChanged(object? sender, SpellCheckLanguageChangedEventArgs e)
    {
        _spellCheckLanguageCode = e.LanguageCode;
    }

    private static void CopyContactAddress(string address)
    {
        var package = new DataPackage();
        package.SetText(address);
        Clipboard.SetContent(package);
    }

    /// <summary>
    /// The suggestions a recipient box shows, and the inner search box showing them. The inner
    /// box is recreated as tokens are added, so it is captured with each result.
    /// </summary>
    private sealed class RecipientSuggestionState
    {
        public int Version { get; set; }
        public List<RecipientSuggestion> Items { get; set; } = [];
        public string Query { get; set; } = string.Empty;
        public AutoSuggestBox? Owner { get; set; }
    }

    private RecipientSuggestionState GetSuggestionState(TokenizingTextBox box)
    {
        if (!_recipientSuggestions.TryGetValue(box, out var state))
        {
            state = new RecipientSuggestionState();
            _recipientSuggestions[box] = state;
        }

        return state;
    }

    private ObservableCollection<AccountContact>? GetAddressCollection(TokenizingTextBox box)
        => box.Tag?.ToString() switch
        {
            "ToBox" => ViewModel.ToItems,
            "CCBox" => ViewModel.CCItems,
            "BCCBox" => ViewModel.BCCItems,
            _ => null
        };

    /// <summary>
    /// Suggests contact lists, contacts and remembered correspondents for the typed text.
    /// A slower earlier query never replaces the result of a newer one.
    /// </summary>
    private async Task ResolveRecipientSuggestionsAsync(TokenizingTextBox box, AutoSuggestBox senderBox, string query)
    {
        var state = GetSuggestionState(box);
        var version = ++state.Version;

        List<RecipientSuggestion> suggestions;
        try
        {
            suggestions = await ViewModel.RecipientSuggestionService
                .SuggestAsync(ViewModel.ComposingAccount?.Id, query)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "ComposePage.ResolveRecipientSuggestions");
            return;
        }

        await ViewModel.ExecuteUIThread(() =>
        {
            if (version != state.Version || !string.Equals(senderBox.Text, query, StringComparison.Ordinal))
                return;

            // Someone already in this field is not worth suggesting again.
            var collection = GetAddressCollection(box);
            state.Items = suggestions
                .Where(suggestion => suggestion.IsList || !ComposePageViewModel.ContainsAddress(collection!, suggestion.Address))
                .ToList();
            state.Query = query;
            state.Owner = senderBox;
            senderBox.ItemsSource = state.Items;
        });
    }

    private void ClearRecipientSuggestions(TokenizingTextBox box)
    {
        var state = GetSuggestionState(box);
        state.Version++;
        state.Items = [];
        state.Query = string.Empty;

        if (state.Owner != null)
            state.Owner.ItemsSource = null;
    }

    /// <summary>
    /// Adds every member of a picked contact list that is not already a recipient.
    /// </summary>
    private int AddListMembers(IEnumerable<AccountContact> members, ObservableCollection<AccountContact>? addressCollection)
    {
        if (addressCollection is null)
            return 0;

        var added = 0;
        foreach (var member in members)
        {
            var recipient = RecipientSuggestion.ForTypedAddress(member.PrimaryEmailAddress, member);
            if (ViewModel.TryAddRecipient(addressCollection, recipient))
                added++;
        }

        return added;
    }

    /// <summary>
    /// The suggestion Enter should take. When Enter comes before the debounced search has
    /// answered, the search runs now so fast typists get the same result.
    /// </summary>
    private async Task<RecipientSuggestion?> GetTopSuggestionAsync(TokenizingTextBox box, string query, ObservableCollection<AccountContact> collection)
    {
        var state = GetSuggestionState(box);

        // Only what is on screen for this exact text; a list left from shorter text would pick the wrong person.
        if (string.Equals(state.Query?.Trim(), query.Trim(), StringComparison.OrdinalIgnoreCase) && state.Items.Count > 0)
            return state.Items[0];

        if (query.Trim().Length < 2)
            return null;

        var suggestions = await ViewModel.RecipientSuggestionService.SuggestAsync(ViewModel.ComposingAccount?.Id, query);

        // Someone already in the field is still returned, so the user hears "already added", not "invalid address".
        return suggestions.FirstOrDefault(suggestion => suggestion.IsList || !ComposePageViewModel.ContainsAddress(collection, suggestion.Address))
            ?? suggestions.FirstOrDefault();
    }

    private async Task<AccountContact?> ResolveTypedRecipientAsync(string address, string? name, ObservableCollection<AccountContact> collection)
    {
        var recipient = await ViewModel.GetAddressInformationAsync(address, collection);

        // A pasted "Name <address>" keeps its name when the address is not a known contact.
        if (recipient != null && name != null && recipient is not RecipientSuggestion)
            recipient.Name = name;

        return recipient;
    }

    /// <summary>
    /// Raised for text the user commits with Enter or a delimiter. A complete address is taken
    /// as typed, even when a suggestion is showing. Partial text takes the top suggestion.
    /// A picked suggestion does not come here; see <see cref="TokenItemAdded"/>.
    /// </summary>
    private async void TokenItemAdding(TokenizingTextBox sender, TokenItemAddingEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            var addressCollection = GetAddressCollection(sender);
            if (addressCollection is null)
            {
                args.Cancel = true;
                return;
            }

            var parsed = ComposeRecipientRules.ParseList(args.TokenText);
            if (parsed.Count == 0)
            {
                args.Cancel = true;
                return;
            }

            if (!parsed[0].IsValid)
            {
                var suggestion = parsed.Count == 1 ? await GetTopSuggestionAsync(sender, parsed[0].Text, addressCollection) : null;

                if (suggestion is { IsList: true })
                {
                    args.Cancel = true;
                    if (AddListMembers(suggestion.ListMembers, addressCollection) == 0)
                        ViewModel.NotifyAddressExists();
                    ClearTypedText(sender);
                }
                else if (suggestion != null)
                {
                    if (ComposePageViewModel.ContainsAddress(addressCollection, suggestion.Address))
                    {
                        args.Cancel = true;
                        ViewModel.NotifyAddressExists();
                        ClearTypedText(sender);
                    }
                    else
                    {
                        args.Item = suggestion;
                    }
                }
                else
                {
                    args.Cancel = true;
                    ViewModel.NotifyInvalidEmail(parsed[0].Text);

                    // The box clears the text it rejected; put it back so a typo can be fixed in place.
                    var rejectedText = args.TokenText;
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => sender.Text = rejectedText);
                }

                return;
            }

            var first = await ResolveTypedRecipientAsync(parsed[0].Address, parsed[0].Name, addressCollection);
            if (first == null)
            {
                args.Cancel = true;
                ViewModel.NotifyAddressExists();
                ClearTypedText(sender);
            }
            else
            {
                args.Item = first;
            }

            // The rest of a typed list is added after the first token, keeping its order.
            var extras = parsed.Skip(1).ToList();
            if (extras.Count > 0)
                DispatcherQueue.TryEnqueue(() => _ = AddRecipientEntriesAsync(sender, addressCollection, extras));
        }
        finally
        {
            ClearRecipientSuggestions(sender);
            deferral.Complete();
        }
    }

    /// <summary>
    /// A list pasted into a recipient field, such as a column of addresses copied from a spreadsheet, becomes one
    /// recipient per address in a single batch. Entries that are not addresses stay in the typing field.
    /// </summary>
    private void RecipientListPasted(RecipientTokenBox sender, string text)
    {
        if (GetAddressCollection(sender) is not { } addressCollection)
            return;

        ClearRecipientSuggestions(sender);
        _ = AddRecipientEntriesAsync(sender, addressCollection, ComposeRecipientRules.ParseList(text));
    }

    /// <summary>
    /// Adds the valid entries of a typed or pasted list in order. Contacts are looked up off the UI thread and the
    /// recipients are added together, with one notice for invalid entries and duplicates and one announcement.
    /// </summary>
    private async Task AddRecipientEntriesAsync(TokenizingTextBox box, ObservableCollection<AccountContact> addressCollection, List<RecipientEntry> entries)
    {
        try
        {
            var recipients = await ViewModel.ResolveTypedRecipientsAsync(entries, addressCollection.ToList());

            AccountContact? lastAdded = null;
            var added = 0;
            for (var index = 0; index < recipients.Count; index++)
            {
                // Each recipient is a templated token; adding hundreds in one pass holds the UI thread for most of a
                // second, so the box lays out a chunk before the next one is added.
                if (index > 0 && index % RecipientAddChunkSize == 0)
                    await YieldToLayoutAsync();

                // The user may have added some of them while the contacts were looked up.
                if (!ViewModel.TryAddRecipient(addressCollection, recipients[index]))
                    continue;

                lastAdded = recipients[index];
                added++;
            }

            var invalid = entries.Where(entry => !entry.IsValid).Select(entry => entry.Text).ToList();
            if (invalid.Count == 1)
                ViewModel.NotifyInvalidEmail(invalid[0]);
            else if (invalid.Count > 1)
                ViewModel.NotifyInvalidPastedEmails(invalid.Count);
            else if (added < entries.Count)
                ViewModel.NotifyAddressExists();

            if (added == 1 && lastAdded is not null)
                Announce(string.Format(Translator.Composer_RecipientAddedAnnouncement, XamlHelpers.GetRecipientAutomationName(lastAdded.DisplayName, lastAdded.Address)));
            else if (added > 1)
                Announce(string.Format(Translator.Composer_RecipientsAddedAnnouncement, added));

            if (box is RecipientTokenBox recipientBox)
                recipientBox.ShowTypingField(invalid.Count > 0 ? string.Join(", ", invalid) : null);
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "ComposePage.AddRecipientEntries");
        }
    }

    private const int RecipientAddChunkSize = 25;

    private Task YieldToLayoutAsync()
    {
        var completion = new TaskCompletionSource();
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, completion.SetResult))
            completion.SetResult();

        return completion.Task;
    }

    /// <summary>
    /// Raised after any token is added, including a suggestion picked with the mouse or with
    /// the arrow keys and Enter, which the box inserts without asking. A contact list becomes
    /// its members here, and a second copy of an address is taken back out.
    /// </summary>
    private void TokenItemAdded(TokenizingTextBox sender, object item)
    {
        ClearRecipientSuggestions(sender);

        var addressCollection = GetAddressCollection(sender);
        if (addressCollection is null || item is not AccountContact recipient)
            return;

        if (recipient is RecipientSuggestion { IsList: true } list)
        {
            // Removed on the next tick: the box is still laying out the token it just added.
            DispatcherQueue.TryEnqueue(() =>
            {
                RemoveRecipient(addressCollection, list);
                if (AddListMembers(list.ListMembers, addressCollection) == 0)
                    ViewModel.NotifyAddressExists();
            });
            return;
        }

        if (ComposePageViewModel.ContainsAddress(addressCollection, recipient.Address, except: recipient))
        {
            DispatcherQueue.TryEnqueue(() => RemoveRecipient(addressCollection, recipient));
            ViewModel.NotifyAddressExists();
            return;
        }

        Announce(string.Format(Translator.Composer_RecipientAddedAnnouncement, XamlHelpers.GetRecipientAutomationName(recipient.DisplayName, recipient.Address)));
    }

    private void TokenItemRemoved(TokenizingTextBox sender, object item) => AnnounceRecipientRemoved(item);

    private void RecipientRemoveRequested(RecipientTokenBox sender, object item)
    {
        if (GetAddressCollection(sender) is not { } addressCollection || item is not AccountContact recipient)
            return;

        RemoveRecipient(addressCollection, recipient);
        AnnounceRecipientRemoved(recipient);
    }

    private void AnnounceRecipientRemoved(object item)
    {
        if (item is AccountContact recipient)
            Announce(string.Format(Translator.Composer_RecipientRemovedAnnouncement, XamlHelpers.GetRecipientAutomationName(recipient.DisplayName, recipient.Address)));
    }

    // Suggestions for one contact can share its Id, so remove by reference, not by equality.
    private static void RemoveRecipient(ObservableCollection<AccountContact> collection, AccountContact recipient)
    {
        for (var index = collection.Count - 1; index >= 0; index--)
        {
            if (ReferenceEquals(collection[index], recipient))
            {
                collection.RemoveAt(index);
                return;
            }
        }
    }

    private void ClearTypedText(TokenizingTextBox box)
        => DispatcherQueue.TryEnqueue(() => box.Text = string.Empty);

    /// <summary>
    /// Hides a remembered correspondent from suggestions without closing the list.
    /// </summary>
    private async void SuppressSuggestionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: RecipientSuggestion suggestion })
            return;

        var owner = _recipientSuggestions.FirstOrDefault(pair => pair.Value.Items.Contains(suggestion));
        if (owner.Value is { } state)
        {
            state.Items = state.Items.Where(item => !ReferenceEquals(item, suggestion)).ToList();
            if (state.Owner != null)
                state.Owner.ItemsSource = state.Items;
        }

        RemoveMentionSuggestion(suggestion);

        try
        {
            await ViewModel.SuppressSuggestionAsync(suggestion);
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "ComposePage.SuppressSuggestion");
        }
    }

    async void IRecipient<ApplicationThemeChanged>.Receive(ApplicationThemeChanged message)
    {
        // The theme service also announces the theme whenever a window opens, the composer's own pop-out window
        // included. Only a change of the app theme replaces the editor theme the user chose.
        if (IsEditorUnavailable || message.IsUnderlyingThemeDark == _isApplicationThemeDark) return;

        _isApplicationThemeDark = message.IsUnderlyingThemeDark;

        try { await EditorSession.SetThemeAsync(message.IsUnderlyingThemeDark); }
        catch (ObjectDisposedException) when (IsEditorUnavailable) { }
    }

    public async Task RefreshDraftAsync(MailItemViewModel draftMailItemViewModel)
    {
        if (draftMailItemViewModel == null || !draftMailItemViewModel.IsDraft) return;

        _shouldApplyInitialFocus = ConsumeInitialFocusRequest(draftMailItemViewModel);
        _isInitialFocusHandled = false;
        await ViewModel.RefreshDraftAsync(draftMailItemViewModel);
        await ApplyInitialFocusAsync();
    }

    private void ImportanceClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioMenuFlyoutItem { Tag: MessageImportance importance })
        {
            return;
        }

        ViewModel.SelectedMessageImportance = importance;

        // Normal is the absence of an importance header, not a third value to write.
        ViewModel.IsImportanceSelected = importance != MessageImportance.Normal;

        // Keep the toolbar icon in sync with the choice so the tab does not have to be opened to read it.
        ImportanceButtonIcon.Icon = importance switch
        {
            MessageImportance.Low => WinoIconGlyph.ArrowDown,
            _ => WinoIconGlyph.Important
        };
    }

    /// <summary>
    /// Tab with typed text commits it as Enter does and keeps focus in the box, so an accepted
    /// address and a rejected one both stay in view. Tab in an empty box moves on.
    /// </summary>
    [WinRT.DynamicWindowsRuntimeCast(typeof(TextBox))]
    private void AddressBoxPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (sender is not RecipientTokenBox box ||
            e.OriginalSource is not TextBox { DataContext: ITokenStringContainer } textBox)
            return;

        if (e.Key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Back)
        {
            if (box.MoveFromTypingField(textBox, e.Key))
                e.Handled = true;

            return;
        }

        if (e.Key != VirtualKey.Tab || IsShiftKeyDown() || string.IsNullOrWhiteSpace(textBox.Text))
            return;

        // The Toolkit's own PreviewKeyDown handler on the box assigns Handled for every key, but it is
        // subscribed in the box's constructor and so runs before this one.
        e.Handled = true;

        var typedText = textBox.Text;

        // Clearing first matches the box's Enter handling; TokenItemAdding puts back text it rejects.
        textBox.Text = string.Empty;
        box.Text = string.Empty;

        if (GetHighlightedSuggestion(box) is { } suggestion)
            box.AddTokenItem(suggestion);
        else
            box.AddTokenItem(typedText);
    }

    /// <summary>
    /// The suggestion picked with the arrow keys, which Enter would take. The box does not copy it
    /// into the text, so it is read from the open suggestion list.
    /// </summary>
    [WinRT.DynamicWindowsRuntimeCast(typeof(Popup))]
    [WinRT.DynamicWindowsRuntimeCast(typeof(ListView))]
    private RecipientSuggestion? GetHighlightedSuggestion(TokenizingTextBox box)
    {
        if (GetSuggestionState(box).Owner is not { } owner)
            return null;

        var popup = WinoVisualTreeHelper.GetChildObject<Popup>(owner, "SuggestionsPopup");
        if (popup is not { IsOpen: true })
            return null;

        return WinoVisualTreeHelper.GetChildObject<ListView>(popup.Child, "SuggestionsList")?.SelectedItem as RecipientSuggestion;
    }

    // The toolkit's TokenizingTextBoxAutomationPeer announces FrameworkElement.Name ("ToBox") before
    // AutomationProperties.Name, so the x:Name is cleared once the generated field holds the box.
    // The box's typing field takes the same name; otherwise screen readers announce its placeholder.
    private void AddressBoxLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TokenizingTextBox box)
            return;

        box.Name = string.Empty;
        NameAddressBoxTypingFields(box);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(TextBox))]
    private void AddressBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TokenizingTextBox box && e.OriginalSource is TextBox)
            NameAddressBoxTypingFields(box);
    }

    private static void NameAddressBoxTypingFields(TokenizingTextBox box)
    {
        var name = AutomationProperties.GetName(box);
        if (string.IsNullOrEmpty(name))
            return;

        foreach (var suggestBox in box.FindDescendants<AutoSuggestBox>())
        {
            AutomationProperties.SetName(suggestBox, name);

            foreach (var textBox in suggestBox.FindDescendants<TextBox>())
                AutomationProperties.SetName(textBox, name);
        }
    }

    /// <summary>
    /// Commits typed text when focus leaves the box another way, such as Shift+Tab or a click.
    /// Complete addresses become tokens and anything invalid stays in the box. Unlike Enter and Tab,
    /// partial text never takes a suggestion, so a guessed recipient cannot go out unnoticed.
    /// </summary>
    [WinRT.DynamicWindowsRuntimeCast(typeof(TextBox))]
    private async void AddressBoxLostFocus(object sender, RoutedEventArgs e)
    {
        // The box's Text and its pre-token string only catch up when AutoSuggestBox raises TextChanged,
        // which waits for a pause in typing, so a quick Tab would read them a few characters short.
        if (sender is not TokenizingTextBox box ||
            e.OriginalSource is not TextBox { DataContext: ITokenStringContainer { IsLast: true } } textBox)
            return;

        var addressCollection = GetAddressCollection(box);
        var typedText = textBox.Text;
        if (addressCollection is null || string.IsNullOrWhiteSpace(typedText))
            return;

        var parsed = ComposeRecipientRules.ParseList(typedText);
        if (!parsed.Any(part => part.IsValid))
            return;

        try
        {
            var hasDuplicate = false;
            var recipients = await ViewModel.ResolveTypedRecipientsAsync(parsed, addressCollection.ToList());
            foreach (var recipient in recipients)
            {
                if (!ViewModel.TryAddRecipient(addressCollection, recipient))
                    hasDuplicate = true;
            }

            if (hasDuplicate || recipients.Count < parsed.Count(part => part.IsValid))
                ViewModel.NotifyAddressExists();
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "ComposePage.AddressBoxLostFocus");
            return;
        }

        // The user may have come back and typed more while the contacts were looked up.
        if (!string.Equals(textBox.Text, typedText, StringComparison.Ordinal))
            return;

        // Joined with commas: a semicolon is the box's token delimiter and would commit the text again at once.
        var remainingText = string.Join(", ", parsed.Where(part => !part.IsValid).Select(part => part.Text));
        textBox.Text = remainingText;
        box.Text = remainingText;
        ClearRecipientSuggestions(box);
    }

    private void ComposerLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded runs again when the page arrives in its pop-out window. Someone who was writing the message goes
        // on writing it there; otherwise the page focuses what it focuses when it opens.
        if (_hasLoaded && _shouldReturnFocusToEditor)
        {
            _shouldReturnFocusToEditor = false;
            _ = ReturnFocusToEditorAsync();
            return;
        }

        _hasLoaded = true;

        // The recipients are focused once the draft is in place (ApplyInitialFocusAsync). Loading the draft rebuilds
        // the To field, so a field focused earlier is torn down and focus passes through the next control on the way
        // back, and screen readers read every stop.
        if (ShouldFocusRecipients() && _isInitialFocusHandled && !IsFocusWithin(ToBox))
        {
            FocusRecipientField(ToBox);
        }
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(TextBox))]
    private void ComposerGotFocus(object sender, RoutedEventArgs e)
    {
        RememberAccessibilityFocus(e.OriginalSource);

        // Buttons and menus take the focus for a moment without becoming the place the user types in.
        if (ComposeEditor.HasKeyboardFocus)
            _isEditorLastTextInput = true;
        else if (e.OriginalSource is TextBox)
            _isEditorLastTextInput = false;
    }

    private async Task ReturnFocusToEditorAsync()
    {
        try
        {
            for (var attempt = 0; attempt < InitialFocusRetryCount; attempt++)
            {
                await EditorSession.FocusEditorAsync(true);

                if (ComposeEditor.HasKeyboardFocus)
                    return;

                await Task.Delay(TimeSpan.FromMilliseconds(50));
            }
        }
        catch (ObjectDisposedException) when (IsEditorUnavailable)
        {
            // The composer closed while it was moving.
        }
    }

    private void CCBBCGotFocus(object sender, RoutedEventArgs e)
    {
        if (ShouldFocusRecipients() && !_isInitialFocusHandled)
        {
            _isInitialFocusHandled = true;
            FocusRecipientField(ToBox);
        }
    }

    /// <summary>
    /// Focuses the field that takes typed addresses. Focusing the box itself focuses the list first and the toolkit
    /// then moves on to the field, which screen readers announce as two stops.
    /// </summary>
    [WinRT.DynamicWindowsRuntimeCast(typeof(TextBox))]
    private static bool FocusRecipientField(TokenizingTextBox box)
    {
        var typingField = box.FindDescendants<TextBox>()
            .LastOrDefault(textBox => textBox.DataContext is ITokenStringContainer { IsLast: true });

        return typingField?.Focus(FocusState.Programmatic) ?? box.Focus(FocusState.Programmatic);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private bool IsFocusWithin(DependencyObject element)
    {
        if (XamlRoot is null)
            return false;

        for (var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
             focused is not null;
             focused = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(focused))
        {
            if (ReferenceEquals(focused, element))
                return true;
        }

        return false;
    }

    protected override async void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        base.OnNavigatingFrom(e);
        await CloseComposerAsync();
    }

    /// <summary>
    /// Closing a pop-out window or switching the app mode removes the page without a navigation, so the draft is
    /// saved here too.
    /// </summary>
    public override async void PrepareForClose()
    {
        base.PrepareForClose();
        await CloseComposerAsync();
    }

    /// <summary>
    /// Closes every open composer, docked or in its own window, and saves its draft. The app exits without closing
    /// its pages, and an editor that is still open when its window goes away can end the process with an error.
    /// </summary>
    internal static async Task CloseOpenComposersAsync()
    {
        foreach (var composer in OpenComposers.ToArray())
        {
            try
            {
                await composer.CloseComposerAsync();
            }
            catch (Exception exception)
            {
                // One draft that cannot be saved must not keep the others from being saved.
                Serilog.Log.Warning(exception, "Draft changes were not saved while the app was exiting.");
            }
        }
    }

    private Task CloseComposerAsync() => _closeTask ??= CloseComposerCoreAsync();

    private async Task CloseComposerCoreAsync()
    {
        _isNavigatingFrom = true;

        ViewModel.PropertyChanged -= ViewModelPropertyChanged;

        PersonHubFlyout.Hide();
        PersonHubFlyout.Panel.ViewModel.Detach();

        _editorLifecycleCancellationSource?.Cancel();

        // The editor is going away, so a rewrite in flight has nowhere to land.
        ViewModel.RewriteSession.Reset();
        ViewModel.RenderHtmlBodyAsyncFunc = null;
        ViewModel.RenderDraftAsyncFunc = null;
        ViewModel.ApplySignatureHtmlFunc = null;

        try
        {
            await ViewModel.UpdateMimeChangesAsync();
        }
        catch (ObjectDisposedException) when (_isNavigatingFrom)
        {
            // A second navigation can finish tearing down the editor while this
            // navigation is still saving the draft. The editor content was already
            // captured by the winning teardown, so disposal is expected here.
        }
        catch (InvalidOperationException exception)
        {
            // The draft can disappear while it is open, for example when the server deleted
            // or moved it and synchronization removed the local copy. The save then reports
            // "Draft no longer exists." The editor reports the same way when the page leaves
            // before the draft was loaded into it. There is nothing to save in either case, and
            // the async void callers must not take the process down while the page is leaving.
            Serilog.Log.Warning(exception, "Draft changes were not saved while leaving the composer.");
        }
        finally
        {
            OpenComposers.Remove(this);
            EditorSession.ApplicationShortcutRequested -= ComposeEditor_ApplicationShortcutRequested;
            UnsubscribeMentions();
            _keyboardShortcutService.KeyboardShortcutsChanged -= KeyboardShortcutService_KeyboardShortcutsChanged;
            ViewModel.BodyWriter = null;
            ViewModel.TemplateEditor = null;
            ViewModel.DraftChecks = null;
            ViewModel.GetHTMLBodyFunction = null;
            _isEditorDisposed = true;
            await EditorSession.DisposeAsync();
            DisposeDisposables();
            _editorLifecycleCancellationSource?.Dispose();
            _editorLifecycleCancellationSource = null;
        }
    }

    private async Task<string> GetEditorHtmlBodyAsync()
    {
        try
        {
            return await EditorSession.GetHtmlBodyAsync() ?? string.Empty;
        }
        catch (ObjectDisposedException) when (IsEditorUnavailable)
        {
            return ViewModel.CurrentMimeMessage?.HtmlBody ?? string.Empty;
        }
        catch (InvalidOperationException)
        {
            // Nothing is loaded into the editor yet, so the saved body is still the draft's content.
            return ViewModel.CurrentMimeMessage?.HtmlBody ?? string.Empty;
        }
    }

    private void AttachmentContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: MailAttachmentViewModel attachment } target)
            return;

        WinoContextFlyoutHelper.Show(target, args, CreateAttachmentMenuEntries(attachment));
    }

    private void AttachmentMoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: MailAttachmentViewModel attachment } button)
            return;

        new WinoContextFlyout { ItemsSource = CreateAttachmentMenuEntries(attachment) }
            .ShowAt(button, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
    }

    private ContextFlyoutMenuEntry[] CreateAttachmentMenuEntries(MailAttachmentViewModel attachment) =>
    [
        new ContextFlyoutCommandEntry
        {
            Text = Translator.Buttons_Open,
            Icon = CreateWinoIcon(WinoIconGlyph.OpenInNewWindow),
            Command = ViewModel.OpenAttachmentCommand,
            CommandParameter = attachment,
            AutomationId = "ComposeAttachmentOpen"
        },
        new ContextFlyoutCommandEntry
        {
            Text = Translator.Buttons_Save,
            Icon = CreateWinoIcon(WinoIconGlyph.Save),
            Command = ViewModel.SaveAttachmentCommand,
            CommandParameter = attachment,
            Shortcut = new ContextFlyoutShortcut("Ctrl+S", "S", Control: true),
            AutomationId = "ComposeAttachmentSave"
        },
        ContextFlyoutSeparatorEntry.Instance,
        new ContextFlyoutCommandEntry
        {
            Text = Translator.Buttons_Remove,
            Icon = CreateWinoIcon(WinoIconGlyph.Dismiss),
            Command = ViewModel.RemoveAttachmentCommand,
            CommandParameter = attachment,
            Shortcut = new ContextFlyoutShortcut("Delete", "Delete"),
            AutomationId = "ComposeAttachmentRemove"
        }
    ];

    private static ContextFlyoutIcon? CreateWinoIcon(WinoIconGlyph icon)
        => icon == WinoIconGlyph.None
            ? null
            : new ContextFlyoutIcon(WinoIconGlyphs.GetGlyph(icon));

    private void AttachmentClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is MailAttachmentViewModel attachment)
        {
            ViewModel.OpenAttachmentCommand.Execute(attachment);
        }
    }

    private void AttachmentsListView_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Delete ||
            e.OriginalSource is not FrameworkElement { DataContext: MailAttachmentViewModel attachment })
            return;

        e.Handled = true;
        ViewModel.RemoveAttachmentCommand.Execute(attachment);
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();

        WeakReferenceMessenger.Default.Register<ApplicationThemeChanged>(this);
        WeakReferenceMessenger.Default.Register<WinoIntelligenceAccessChanged>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();

        WeakReferenceMessenger.Default.Unregister<ApplicationThemeChanged>(this);
        WeakReferenceMessenger.Default.Unregister<WinoIntelligenceAccessChanged>(this);
    }

    public void Receive(WinoIntelligenceAccessChanged message)
        => DispatcherQueue.TryEnqueue(() =>
        {
            Bindings.Update();
            _ = ViewModel.RefreshRewriteAvailabilityAsync();
        });

    // TODO: Save mime on closing the app.
    private async void OnClose(object sender, SystemNavigationCloseRequestedPreviewEventArgs e)
    {
        var deferral = e.GetDeferral();

        try
        {
            await ViewModel.UpdateMimeChangesAsync();
        }
        finally { deferral.Complete(); }
    }

    private bool ShouldFocusRecipients()
        => _shouldApplyInitialFocus && !ShouldFocusEditor();

    private static bool ConsumeInitialFocusRequest(MailItemViewModel? draft)
    {
        if (draft is not { ShouldFocusComposerOnOpen: true })
        {
            return false;
        }

        draft.ShouldFocusComposerOnOpen = false;
        return true;
    }

    private bool ShouldFocusEditor()
    {
        var inReplyTo = ViewModel.CurrentMimeMessage?.InReplyTo;

        if (string.IsNullOrWhiteSpace(inReplyTo))
        {
            inReplyTo = ViewModel.CurrentMailDraftItem?.MailCopy?.InReplyTo;
        }

        if (string.IsNullOrWhiteSpace(inReplyTo) && ViewModel.CurrentMimeMessage?.Headers.Contains(HeaderId.InReplyTo) == true)
        {
            inReplyTo = ViewModel.CurrentMimeMessage.Headers[HeaderId.InReplyTo];
        }

        return !string.IsNullOrWhiteSpace(inReplyTo);
    }

    private async Task ApplyInitialFocusAsync()
    {
        if (_isInitialFocusHandled || !_shouldApplyInitialFocus)
        {
            _isInitialFocusHandled = true;
            return;
        }

        _isInitialFocusHandled = true;

        for (var attempt = 0; attempt < InitialFocusRetryCount; attempt++)
        {
            if (ShouldFocusEditor())
            {
                await EditorSession.FocusEditorAsync(true);

                if (ComposeEditor.HasKeyboardFocus)
                {
                    return;
                }
            }
            else
            {
                // Focus lands in the typing field inside the box, never on the box, so the check looks within it.
                // Comparing with the box never matched and every attempt focused the field again.
                if (IsFocusWithin(ToBox) || (FocusRecipientField(ToBox) && IsFocusWithin(ToBox)))
                {
                    return;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50));
        }
    }

    private Task RenderComposeHtmlAsync(string html, CancellationToken editorLifecycleToken)
        => RenderInEditorAsync(
            async () =>
            {
                await EditorSession.SetRemoteContentPolicyAsync(
                    ViewModel.ShouldBlockRemoteContent ? RemoteContentPolicy.Blocked : RemoteContentPolicy.ImagesAndFontsAllowed,
                    editorLifecycleToken);
                await EditorSession.RenderHtmlAsync(html, editorLifecycleToken);
            },
            editorLifecycleToken);

    private Task RenderComposeDraftAsync(ComposeDraftRenderRequest request, CancellationToken editorLifecycleToken)
        => RenderInEditorAsync(() => EditorSession.RenderDraftAsync(request, editorLifecycleToken), editorLifecycleToken);

    private async Task RenderInEditorAsync(Func<Task> renderAsync, CancellationToken editorLifecycleToken)
    {
        if (editorLifecycleToken.IsCancellationRequested)
            return;

        try
        {
            // Each load opens a new composer in the editor; the session hands it these settings.
            await EditorSession.ExecuteCommandAsync(EditorCommand.SetSpellCheckLanguage(_spellCheckLanguageCode));
            await EditorSession.ExecuteCommandAsync(EditorCommand.ToggleSpellCheck(_isSpellCheckEnabled));
            await EditorSession.ExecuteCommandAsync(EditorCommand.ToggleAutoCorrect(ViewModel.PreferencesService.IsComposerAutoCorrectEnabled));
            await EditorSession.SetPasteFormattingAsync(ViewModel.PreferencesService.IsComposerPasteFormattingEnabled);

            await EditorSession.SetDefaultTypographyAsync(
                ViewModel.PreferencesService.ComposerFont,
                ViewModel.PreferencesService.ComposerFontSize);

            await ConfigureEditorApplicationShortcutsAsync();

            if (editorLifecycleToken.IsCancellationRequested)
                return;

            await renderAsync();

            if (!editorLifecycleToken.IsCancellationRequested)
                await ApplyInitialFocusAsync();
        }
        catch (OperationCanceledException) when (editorLifecycleToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (editorLifecycleToken.IsCancellationRequested || IsEditorUnavailable)
        {
            // Draft deletion can navigate away while initialization/rendering is
            // still in flight. Disposal is the expected completion of that work.
        }
        catch (Exception exception)
        {
            // This call runs under the ViewModel's async void OnNavigatedTo. A draft the engine cannot open, or an
            // engine that could not start, leaves the composer open and empty instead of ending the process.
            Serilog.Log.Error(exception, "Compose editor failed to load the draft body.");
        }
    }

    private async void KeyboardShortcutService_KeyboardShortcutsChanged(object? sender, EventArgs e)
    {
        if (IsEditorUnavailable)
            return;

        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => KeyboardShortcutService_KeyboardShortcutsChanged(sender, e));
            return;
        }

        try
        {
            await ConfigureEditorApplicationShortcutsAsync();
        }
        catch (ObjectDisposedException) when (IsEditorUnavailable)
        {
        }
        catch (ObjectDisposedException exception)
        {
            // The editor can close without this page observing it (Sentry WINOMAIL-36M); the next
            // render configures the shortcuts again, so a lost update is not worth a report.
            Serilog.Log.Warning(exception, "Compose editor was disposed before its shortcuts were refreshed.");
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "ComposePage.RefreshEditorShortcuts");
        }
    }

    private Task ConfigureEditorApplicationShortcutsAsync()
    {
        var gestures = _keyboardShortcutService.EnabledShortcutsSnapshot
            .Where(shortcut => shortcut.Mode == WinoApplicationMode.Mail && shortcut.Action == KeyboardShortcutAction.Send)
            .Where(shortcut => !shortcut.ModifierKeys.HasFlag(ModifierKeys.Command))
            .Select(shortcut => new EditorApplicationShortcutGesture(
                shortcut.Key,
                shortcut.ModifierKeys.HasFlag(ModifierKeys.Control),
                shortcut.ModifierKeys.HasFlag(ModifierKeys.Alt),
                shortcut.ModifierKeys.HasFlag(ModifierKeys.Shift)))
            .ToList();

        return EditorSession.SetApplicationShortcutsAsync(gestures);
    }

    private async void ComposeEditor_ApplicationShortcutRequested(object? sender, EditorApplicationShortcutGesture gesture)
    {
        if (Interlocked.Exchange(ref _isExecutingEditorShortcut, 1) != 0)
            return;

        var modifiers = ModifierKeys.None;
        if (gesture.Control) modifiers |= ModifierKeys.Control;
        if (gesture.Alt) modifiers |= ModifierKeys.Alt;
        if (gesture.Shift) modifiers |= ModifierKeys.Shift;

        var shortcut = _keyboardShortcutService.EnabledShortcutsSnapshot.FirstOrDefault(item =>
            item.Mode == WinoApplicationMode.Mail &&
            item.Action == KeyboardShortcutAction.Send &&
            item.ModifierKeys == modifiers &&
            string.Equals(item.Key, gesture.Key, StringComparison.OrdinalIgnoreCase));
        try
        {
            if (shortcut is null)
                return;

            await ViewModel.KeyboardShortcutHook(new KeyboardShortcutTriggerDetails
            {
                ShortcutId = shortcut.Id,
                Mode = shortcut.Mode,
                Action = shortcut.Action,
                Key = shortcut.Key,
                ModifierKeys = shortcut.ModifierKeys,
                InputContext = _isPoppedOut ? KeyboardShortcutInputContext.PopOutCompose : KeyboardShortcutInputContext.Compose,
                Sender = ComposeEditor,
                Origin = ComposeEditor
            });
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "ComposePage.EditorShortcut");
        }
        finally
        {
            Volatile.Write(ref _isExecutingEditorShortcut, 0);
        }
    }

    private void EditorLinkOpenRequested(object? sender, Uri uri) => EditorLinkLauncher.Open(uri);

    private void ComposeEditor_DateActionRequested(object? sender, EditorDateActionRequestedEventArgs e)
    {
        if (e.IsTask)
            ViewModel.CreateTaskForDateCommand.Execute(e.Date);
        else
            ViewModel.AddDateToCalendarCommand.Execute(e.Date);
    }

    /// <summary>
    /// Files dropped or pasted straight into the editor. The editor keeps the images and hands over the rest.
    /// </summary>
    private async void ComposeEditor_FilesReceived(object? sender, IReadOnlyList<string> paths)
    {
        try
        {
            var files = new List<StorageFile>();
            foreach (var path in paths)
                files.Add(await StorageFile.GetFileFromPathAsync(path));

            await AttachFiles(files);
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "ComposePage.EditorFilesReceived");
        }
    }
}
