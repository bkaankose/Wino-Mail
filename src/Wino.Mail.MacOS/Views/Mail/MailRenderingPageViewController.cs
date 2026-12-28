using System.Collections.Specialized;
using AppKit;
using CommunityToolkit.Mvvm.Messaging;
using CoreGraphics;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Menus;
using Wino.Core.Domain.Models.Navigation;
using Wino.Editor;
using Wino.Mail.Rendering;
using EngineMailView = Wino.Tuval.AppKit.MailView;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.MailList;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;
using Wino.Core.Domain.Presentation;
using Wino.Core.Domain.Messaging.Client.Mails;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// Reading pane message view (Windows MailRenderingPage, in the Mac layout): the subject row (the
/// subject, then the icon-only commands Reply, Reply all, Forward | Archive, Delete, Move, Flag, Mark
/// read, Pop out, More at the trailing edge), the sender block (40pt avatar; name, address and the
/// To, Cc and Bcc rows; the date with Unsubscribe and the S/MIME indicators at the top right),
/// category chips, the Wino Intelligence header, the
/// remote content bars (MailRenderingPageViewController.Privacy.cs), the body in a card through the native mail renderer
/// (MailRenderingPageViewController.Engine.cs), the attachment
/// strip with Save all, and the loading skeleton. Print and Save as PDF go through
/// <see cref="MacEngineMailPrintPresenter"/> while the reader is active.
/// The controller is reused across selections; <see cref="RenavigateAsync"/> loads the next message.
/// Pop out moves it into its own window (MailRenderingPageViewController.PopOut.cs).
/// The Wino Intelligence card with the suggestions lives in MailRenderingPageViewController.Intelligence.cs, the calendar
/// invitation card in MailRenderingPageViewController.Invitation.cs and the read-receipt card in MailRenderingPageViewController.ReadReceipt.cs.
/// </summary>
public sealed partial class MailRenderingPageViewController(MailRenderingPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger, IServiceProvider services)
    : WinoViewController<MailRenderingPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly IServiceProvider _services = services;
    private readonly MacSenderPictureProvider _pictures = services.GetRequiredService<MacSenderPictureProvider>();
    private readonly Views.Contacts.PersonHubPresenter _personHub = services.GetRequiredService<Views.Contacts.PersonHubPresenter>();
    private MailReaderCommandBar _commandBar = null!;
    private NSTextField _subject = null!;
    private WinoContactPicture _avatar = null!;
    private NSTextField _senderName = null!;
    private NSTextField _senderAddress = null!;
    private NSTextField _date = null!;
    private MailReaderStatusRow _statusRow = null!;
    private NSStackView _chips = null!;
    private NSView _intelligenceHost = null!;
    private EngineMailView _mailView = null!;
    private readonly ReaderLinkTargetBar _linkTarget = new();
    private readonly EngineReaderPresentation _presentation = new();
    private EngineMailMessageReader? _reader;
    private NSStackView _attachmentTiles = null!;
    private NSView _attachmentStrip = null!;
    private NSButton _saveAllButton = null!;
    private MailLoadingView _loading = null!;
    private MailItemViewModel? _currentItem;
    private string _currentRenderedHtml = string.Empty;
    private bool _dark;
    private bool _disposedReader;
    private NSStackView _header = null!;
    private NSLayoutConstraint _stripLeading = null!;
    private NSLayoutConstraint _stripTrailing = null!;
    private NSLayoutConstraint _tilesToSaveAll = null!;
    private NSLayoutConstraint _tilesToTrailing = null!;
    private readonly List<NSLayoutConstraint> _headerWidths = new();
    private NSLayoutConstraint _subjectLeading = null!;
    private NSLayoutConstraint _bodyLeading = null!;
    private NSLayoutConstraint _bodyTrailing = null!;
    private NSLayoutConstraint _bodyBottom = null!;
    private ReaderWidthState? _widthState;

    /// <summary>Reader widths: Narrow tightens the margins; Compact also drops the avatar.</summary>
    private enum ReaderWidthState { Wide, Narrow, Compact }

    private const double NarrowWidth = 560;
    private const double CompactWidth = 430;
    private const double SubjectMinimumWidth = 160;

    public override void LoadView()
    {
        var root = new NSView();

        // ---- Subject row: the subject, then the commands at the trailing edge ----
        _commandBar = new MailReaderCommandBar { IconOnly = true, HugsCommands = true };
        // IconOnly hands the toolbar role to a host; here the bar is the reader's toolbar itself.
        _commandBar.AccessibilityElement = true;
        _subject = WinoStyle.Label(string.Empty, NSFont.SystemFontOfSize(16, NSFontWeight.Semibold), WinoStyle.PrimaryText, 2);
        _subject.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        _subject.Selectable = true;
        _subject.Cell.TruncatesLastVisibleLine = true;
        var topRow = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        var topSeparator = new WinoSurfaceView { Fill = WinoStyle.ZoneStroke };
        topRow.AddSubview(_subject);
        topRow.AddSubview(_commandBar);
        topRow.AddSubview(topSeparator);
        _subjectLeading = _subject.LeadingAnchor.ConstraintEqualTo(topRow.LeadingAnchor, 24);
        // The subject keeps a readable width; below it the commands fold into More instead.
        var subjectMinimum = _subject.WidthAnchor.ConstraintGreaterThanOrEqualTo((nfloat)SubjectMinimumWidth);
        subjectMinimum.Priority = 760;
        var rowHeight = topRow.HeightAnchor.ConstraintEqualTo(50);
        rowHeight.Priority = 250;
        NSLayoutConstraint.ActivateConstraints(
        [
            _subjectLeading,
            subjectMinimum,
            _subject.CenterYAnchor.ConstraintEqualTo(topRow.CenterYAnchor),
            _subject.TopAnchor.ConstraintGreaterThanOrEqualTo(topRow.TopAnchor, 10),
            _subject.BottomAnchor.ConstraintLessThanOrEqualTo(topRow.BottomAnchor, -10),
            _commandBar.LeadingAnchor.ConstraintGreaterThanOrEqualTo(_subject.TrailingAnchor, 12),
            _commandBar.TrailingAnchor.ConstraintEqualTo(topRow.TrailingAnchor),
            _commandBar.CenterYAnchor.ConstraintEqualTo(topRow.CenterYAnchor),
            _commandBar.TopAnchor.ConstraintGreaterThanOrEqualTo(topRow.TopAnchor),
            _commandBar.BottomAnchor.ConstraintLessThanOrEqualTo(topRow.BottomAnchor),
            topRow.HeightAnchor.ConstraintGreaterThanOrEqualTo(50),
            rowHeight,
            topSeparator.LeadingAnchor.ConstraintEqualTo(topRow.LeadingAnchor),
            topSeparator.TrailingAnchor.ConstraintEqualTo(topRow.TrailingAnchor),
            topSeparator.BottomAnchor.ConstraintEqualTo(topRow.BottomAnchor),
            topSeparator.HeightAnchor.ConstraintEqualTo(1)
        ]);

        // ---- Sender block: avatar | name, address and the To, Cc, Bcc rows | date and status ----
        _avatar = new WinoContactPicture(40);
        // The sender line is one link that opens the sender's contact card (AttachSenderLink).
        _senderName = WinoStyle.Label(string.Empty, WinoStyle.BodyStrong);
        _senderAddress = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.SecondaryText);
        _senderAddress.SetContentCompressionResistancePriority(200, NSLayoutConstraintOrientation.Horizontal);
        var nameLine = WinoLayout.HStack(6, _senderName, _senderAddress);
        nameLine.Alignment = NSLayoutAttribute.FirstBaseline;
        AttachSenderLink(nameLine);
        var recipientRows = WithIntelligenceCorner(BuildRecipientRows());
        var senderText = WinoLayout.VStack(3, nameLine, recipientRows);
        // NSStackView sizes itself by its own hugging priority: the column takes the row's free width.
        senderText.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);
        senderText.SetContentCompressionResistancePriority(200, NSLayoutConstraintOrientation.Horizontal);
        recipientRows.WidthAnchor.ConstraintEqualTo(senderText.WidthAnchor).Active = true;

        // Date, then Unsubscribe and the S/MIME indicators, at the top right like the Windows header.
        _date = WinoStyle.Label(string.Empty, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText);
        _date.SetContentCompressionResistancePriority(1000, NSLayoutConstraintOrientation.Horizontal);
        _statusRow = new MailReaderStatusRow();
        _statusRow.UnsubscribeInvoked += (_, _) => Observe(ViewModel.UnsubscribeCommand.ExecuteAsync(null));
        _statusRow.SignatureInvoked += (_, _) => Observe((ViewModel.IsOpenPgpSigned ? ViewModel.ShowOpenPgpSignatureInfoCommand : ViewModel.ShowSmimeSigningCertificateInfoCommand).ExecuteAsync(null));
        var dateLine = WinoLayout.HStack(4, _date, BuildPrivacyButton());
        dateLine.Alignment = NSLayoutAttribute.CenterY;
        dateLine.DetachesHiddenViews = true;
        var details = WinoLayout.VStack(4, dateLine, _statusRow);
        details.Alignment = NSLayoutAttribute.Trailing;
        details.SetHuggingPriority(750, NSLayoutConstraintOrientation.Horizontal);

        var senderRow = WinoLayout.HStack(12, _avatar, senderText, details);
        senderRow.Alignment = NSLayoutAttribute.Top;
        senderRow.DetachesHiddenViews = true;

        _chips = WinoLayout.HStack(8);
        _chips.Distribution = NSStackViewDistribution.Fill;
        _chips.SetHuggingPriority(750, NSLayoutConstraintOrientation.Horizontal);
        _chips.Hidden = true;
        _chips.SetClippingResistancePriority(200, NSLayoutConstraintOrientation.Horizontal);

        var serverScheduledBar = BuildServerScheduledSendBar();
        var privacyBars = BuildPrivacyBars();
        // Read from the MIME, so invitations synced before they were recognized still get the card.
        var invitationCard = BuildInvitationCard();
        var readReceiptCard = BuildReadReceiptCard();

        // Hosts the Wino Intelligence header; hidden until the intelligence partial fills it.
        _intelligenceHost = new NSView { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        BuildIntelligenceHeader(_intelligenceHost);

        var linkedRow = BuildLinkedItemsRow();
        var header = _header = WinoLayout.VStack(12, senderRow, _chips, linkedRow, _actionCardsHost, _intelligenceHost, serverScheduledBar, privacyBars, readReceiptCard, invitationCard);
        header.EdgeInsets = new NSEdgeInsets(14, 24, 10, 24);
        foreach (var view in new NSView[] { senderRow, _actionCardsHost, _intelligenceHost, serverScheduledBar, privacyBars, readReceiptCard, invitationCard })
            _headerWidths.Add(view.WidthAnchor.ConstraintEqualTo(header.WidthAnchor, 1, -48));
        // The tile row hugs its chips from the leading edge; it is only capped (and clips) at the header width.
        _headerWidths.Add(_chips.WidthAnchor.ConstraintLessThanOrEqualTo(header.WidthAnchor, 1, -48));
        _headerWidths.Add(linkedRow.WidthAnchor.ConstraintLessThanOrEqualTo(header.WidthAnchor, 1, -48));
        NSLayoutConstraint.ActivateConstraints(_headerWidths.ToArray());

        // ---- Body card ----
        _mailView = new EngineMailView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoAccessibility.Help(_mailView, Translator.Reader_MessageBodyAutomationHelpText);
        var card = new WinoSurfaceView
        {
            CornerRadius = WinoStyle.GroupRadius,
            Fill = WinoStyle.Dynamic(NSColor.White, WinoStyle.Hex(0x1F1F22)),
            Stroke = WinoStyle.ZoneStroke
        };
        WinoLayout.Fill(_mailView, card, 1, 1, 1, 1);
        _linkTarget.Attach(card);
        var body = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        card.TranslatesAutoresizingMaskIntoConstraints = false;
        body.AddSubview(card);
        _bodyLeading = card.LeadingAnchor.ConstraintEqualTo(body.LeadingAnchor, 24);
        _bodyTrailing = card.TrailingAnchor.ConstraintEqualTo(body.TrailingAnchor, -24);
        _bodyBottom = card.BottomAnchor.ConstraintEqualTo(body.BottomAnchor, -24);
        NSLayoutConstraint.ActivateConstraints([_bodyLeading, _bodyTrailing, _bodyBottom, card.TopAnchor.ConstraintEqualTo(body.TopAnchor, 6)]);

        // ---- Attachments ----
        _attachmentTiles = WinoLayout.HStack(10);
        var tileScroll = new AttachmentStripScrollView
        {
            DocumentView = _attachmentTiles,
            HasHorizontalScroller = true,
            AutohidesScrollers = true,
            DrawsBackground = false,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        tileScroll.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        _attachmentTiles.TopAnchor.ConstraintEqualTo(tileScroll.ContentView.TopAnchor).Active = true;
        _attachmentTiles.LeadingAnchor.ConstraintEqualTo(tileScroll.ContentView.LeadingAnchor).Active = true;
        _saveAllButton = new NSButton { Title = Translator.Reader_SaveAllAttachmentButtonText, BezelStyle = NSBezelStyle.Rounded, ControlSize = NSControlSize.Small, TranslatesAutoresizingMaskIntoConstraints = false };
        _saveAllButton.Image = WinoIcons.Image(WinoIconGlyph.ArrowDownload, 12, null, Translator.Reader_SaveAllAttachmentButtonText);
        _saveAllButton.ImagePosition = NSCellImagePosition.ImageLeading;
        _saveAllButton.Activated += (_, _) => Observe(ViewModel.SaveAllAttachmentsCommand.ExecuteAsync(null));
        _saveAllButton.SetContentCompressionResistancePriority(1000, NSLayoutConstraintOrientation.Horizontal);
        // Explicit constraints rather than a stack: a horizontal NSStackView did not grow for its bottom inset,
        // so the tiles sat on the window edge.
        var strip = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        strip.AddSubview(tileScroll);
        strip.AddSubview(_saveAllButton);
        _stripLeading = tileScroll.LeadingAnchor.ConstraintEqualTo(strip.LeadingAnchor, 24);
        _stripTrailing = _saveAllButton.TrailingAnchor.ConstraintEqualTo(strip.TrailingAnchor, -24);
        _tilesToSaveAll = tileScroll.TrailingAnchor.ConstraintEqualTo(_saveAllButton.LeadingAnchor, -12);
        _tilesToTrailing = tileScroll.TrailingAnchor.ConstraintEqualTo(strip.TrailingAnchor, -24);
        NSLayoutConstraint.ActivateConstraints(
        [
            _stripLeading, _stripTrailing, _tilesToSaveAll,
            tileScroll.TopAnchor.ConstraintEqualTo(strip.TopAnchor),
            tileScroll.HeightAnchor.ConstraintEqualTo((nfloat)(AttachmentTileHeight + 4)),
            tileScroll.BottomAnchor.ConstraintEqualTo(strip.BottomAnchor, -16),
            _saveAllButton.CenterYAnchor.ConstraintEqualTo(_attachmentTiles.CenterYAnchor)
        ]);
        _attachmentStrip = strip;
        _attachmentStrip.Hidden = true;
        var findBar = BuildFindBar();

        var stack = new NSStackView
        {
            Orientation = NSUserInterfaceLayoutOrientation.Vertical,
            Spacing = 0,
            Distribution = NSStackViewDistribution.Fill,
            Alignment = NSLayoutAttribute.Leading,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        foreach (var view in new NSView[] { topRow, header, findBar, body, _attachmentStrip })
        {
            stack.AddArrangedSubview(view);
            view.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor).Active = true;
        }
        body.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Vertical);
        WinoLayout.Fill(stack, root);

        _loading = new MailLoadingView();
        var loadingHost = new WinoSurfaceView { Fill = WinoStyle.ZoneFill, Hidden = true };
        WinoLayout.Fill(_loading, loadingHost);
        root.AddSubview(loadingHost);
        NSLayoutConstraint.ActivateConstraints(
        [
            loadingHost.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            loadingHost.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
            loadingHost.TopAnchor.ConstraintEqualTo(topRow.BottomAnchor),
            loadingHost.BottomAnchor.ConstraintEqualTo(root.BottomAnchor)
        ]);

        UpdateCommandBar();
        View = root;
#if DEBUG
        MacDebugBridge.Register("readerbar", _ => Task.FromResult(_commandBar.Dump() + " menu=" + ViewModel.MenuItems.Count
            + $" scheduledBar={(_serverScheduledBar.Hidden ? "hidden" : "shown")} '{_serverScheduledBar.Title}' cancelEnabled={_serverScheduledBar.IsActionEnabled}"));
        RegisterReaderDebugCommands();
        RegisterPopOutDebugCommands();
#endif
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        _currentItem = parameter as MailItemViewModel;
        IntelligenceBeginItem(_currentItem);
        InitializeEngineReader();
        InitializeActionCards();
        InitializeSuggestions();
        _commandBar.ShowsLabels = ViewModel.PreferencesService.IsShowActionLabelsEnabled;
        ViewModel.PreferencesService.PreferenceChanged -= PreferenceChanged;
        ViewModel.PreferencesService.PreferenceChanged += PreferenceChanged;
        _dark = IsDarkAppearance();
        ViewModel.IsDarkWebviewRenderer = _dark;
        InitializeFind();
        UpdateCommandBar();
        ViewModel.MessageReader = this;
        ViewModel.PrintPresenter = CreatePrintPresenter();
        ViewModel.CloseRequested += CloseRequested;
        ViewModel.ComposeRequested += ComposeRequested;

        Bind(nameof(ViewModel.Subject), vm => vm.Subject, subject =>
        {
            _subject.StringValue = string.IsNullOrWhiteSpace(subject) ? Translator.MailItemNoSubject : subject;
            _subject.ToolTip = _subject.StringValue;
            UpdatePopOutTitle(subject);
        });
        Bind(nameof(ViewModel.FromName), vm => vm.FromName, _ => UpdateSender());
        Bind(nameof(ViewModel.FromAddress), vm => vm.FromAddress, _ => UpdateSender());
        EventHandler<string?> pictureChanged = (_, address) =>
        {
            if (address is null || string.Equals(ViewModel.FromAddress?.Trim(), address, StringComparison.OrdinalIgnoreCase)) UpdateSender();
        };
        _pictures.PictureChanged += pictureChanged;
        Bindings.Own(new ActionDisposable(() => _pictures.PictureChanged -= pictureChanged));
        Bind(nameof(ViewModel.CreationDate), vm => vm.CreationDate, _ => UpdateRecipients());
        Bind(nameof(ViewModel.MenuItems), vm => vm.MenuItems, _ => UpdateCommandBar());
        Bind(nameof(ViewModel.IsMailContentReady), vm => vm.IsMailContentReady, ready =>
        {
            if (_loading.Superview is { } host) host.Hidden = ready;
            // The loading treatment covers the reader below the subject row; the previous subject hides with it.
            _subject.AlphaValue = ready ? 1 : 0;
            _loading.IsAnimating = !ready;
        });
        Bind(nameof(ViewModel.CurrentRenderModel), vm => vm.CurrentRenderModel, _ =>
        {
            UpdatePrivacy();
            UpdateStatusRow();
            UpdateRecipients();
            UpdateAttachments();
        });
        Bind(nameof(ViewModel.CurrentOpenPgpMessage), vm => vm.CurrentOpenPgpMessage, _ => UpdateStatusRow());
        BindPrivacy();
        BindServerScheduledSend();
        ObserveCollection(ViewModel.ToItems);
        ObserveCollection(ViewModel.CcItems);
        ObserveCollection(ViewModel.BccItems);
        BindRecipientAccent();
        ObserveCollection(ViewModel.DisplayedAttachments, attachments: true);
        ObserveCollection(ViewModel.Attachments, attachments: true);
        UpdateChips();

        ApplyReaderPresentation();
        await ViewModel.InitializeNavigationAsync(mode, parameter!);
    }

    /// <summary>Loads another message into this reader without recreating the web view.</summary>
    public async Task RenavigateAsync(object? parameter)
    {
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            _currentItem = parameter as MailItemViewModel;
            IntelligenceBeginItem(_currentItem);
            UpdateChips();
            CloseContactCard();
            _recipientRows.ResetExpansion();
        });
        await ViewModel.InitializeNavigationAsync(NavigationMode.New, parameter!);
    }

    private void Bind<TValue>(string property, Func<MailRenderingPageViewModel, TValue> read, Action<TValue> apply)
        => Bindings.Own(new PropertyBinding<MailRenderingPageViewModel, TValue>(ViewModel, property, read, apply, Dispatcher, ReportError));

    private bool _attachmentsQueued;

    private void ObserveCollection(INotifyCollectionChanged collection, bool attachments = false)
    {
        NotifyCollectionChangedEventHandler handler = (_, _) =>
        {
            if (!attachments) { _ = Dispatcher.ExecuteOnUIThread(() => { if (!Bindings.IsDisposed) UpdateRecipients(); }); return; }
            // Both attachment collections change item by item while a message loads; one rebuild per turn.
            if (_attachmentsQueued) return;
            _attachmentsQueued = true;
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                _attachmentsQueued = false;
                if (!Bindings.IsDisposed) UpdateAttachments();
            });
        };
        collection.CollectionChanged += handler;
        Bindings.Own(new ActionDisposable(() => collection.CollectionChanged -= handler));
    }

    private void UpdateSender()
    {
        var name = string.IsNullOrWhiteSpace(ViewModel.FromName) ? ViewModel.FromAddress : ViewModel.FromName;
        _senderName.StringValue = name ?? string.Empty;
        _senderAddress.StringValue = string.Equals(name, ViewModel.FromAddress, StringComparison.OrdinalIgnoreCase) ? string.Empty : ViewModel.FromAddress ?? string.Empty;
        _avatar.SetIdentity(name, ViewModel.FromAddress);
        _avatar.Image = _pictures.Get(ViewModel.FromAddress, Wino.Mail.ViewModels.Data.SenderPictureMessages.For(ViewModel.CurrentMailAccountId, ViewModel.CurrentMailFileId));
    }

    /// <summary>A message never has S/MIME and OpenPGP protection at the same time, so both use the same indicators.</summary>
    private void UpdateStatusRow()
    {
        if (ViewModel.IsOpenPgpSigned || ViewModel.IsOpenPgpEncrypted)
        {
            bool? isValid = ViewModel.IsOpenPgpSignatureValid ? true : ViewModel.IsOpenPgpSignatureInvalid ? false : null;
            _statusRow.Update(ViewModel.CanUnsubscribe, ViewModel.IsOpenPgpSigned, isValid, ViewModel.IsOpenPgpEncrypted,
                ViewModel.OpenPgpSignatureText, ViewModel.OpenPgpEncryptionText);
            return;
        }
        _statusRow.Update(ViewModel.CanUnsubscribe, ViewModel.IsSmimeSigned, ViewModel.SmimeSignaturesValid, ViewModel.IsSmimeEncrypted);
    }

    private void UpdateRecipients()
    {
        UpdateRecipientRows();
        _date.StringValue = MailRowMapper.FormatReaderDate(ViewModel.CreationDate, ViewModel.PreferencesService.MailTimeFormatPreference);
    }

    /// <summary>Category chips under the sender row. The intelligence tiles live in the Wino Intelligence header.</summary>
    private void UpdateChips()
    {
        foreach (var view in _chips.ArrangedSubviews)
        {
            _chips.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
            view.Dispose();
        }
        if (_currentItem is { } item)
        {
            foreach (var category in item.Categories.Take(4))
            {
                var background = WinoStyle.FromHexString(category.BackgroundColorHex) ?? WinoStyle.SubtleFill;
                var chip = new WinoChipView(22) { CornerRadius = 4, Text = category.Name ?? string.Empty, Fill = background, MaxTextWidth = 180 };
                chip.TextColor = WinoStyle.FromHexString(category.TextColorHex) ?? (WinoStyle.FromHexString(category.BackgroundColorHex) is { } solid ? WinoMailRowView.ReadableText(solid) : WinoStyle.SecondaryText);
                _chips.AddArrangedSubview(chip);
            }
        }
        _chips.Hidden = _chips.ArrangedSubviews.Length == 0;
    }

    // ---- Command bar ----

    /// <summary>Operations the unified toolbar shows (<see cref="ShellCommand"/>), so the reader does not repeat them.</summary>
    private static readonly HashSet<MailOperation> ToolbarOperations =
    [
        MailOperation.Reply, MailOperation.ReplyAll, MailOperation.Forward,
        MailOperation.Archive, MailOperation.UnArchive, MailOperation.SoftDelete, MailOperation.HardDelete, MailOperation.Move,
        MailOperation.SetFlag, MailOperation.ClearFlag, MailOperation.MarkAsRead, MailOperation.MarkAsUnread
    ];

    /// <summary>The primary commands and the More menu from the shared <see cref="MailReaderCommandLayout"/>.</summary>
    private void UpdateCommandBar()
    {
        var commands = new List<MailReaderCommand?>();
        // A message the server holds until its send time takes no mail command; Cancel sending is on its bar.
        if (ViewModel.IsServerScheduledSend)
        {
            commands.Add(new MailReaderCommand(_dark ? WinoIconGlyph.LightEditor : WinoIconGlyph.DarkEditor, ThemeLabel, ToggleTheme));
            AppendPopOutCommand(commands);
            _commandBar.SetCommands(commands, null);
            return;
        }
        var plan = MailReaderCommandLayout.Build(ViewModel.MenuItems, _currentItem is not null, offerMove: false);
        foreach (var slot in plan.Primary)
        {
            // The window toolbar carries reply, file and mark actions; the reader keeps the rest. A pop-out
            // window has no such toolbar, so it keeps them all.
            if (slot is null) { if (commands.Count > 0 && commands[^1] is not null) commands.Add(null); continue; }
            if (!IsPoppedOut && ToolbarOperations.Contains(slot.Operation)) continue;
            var captured = slot.Item;
            commands.Add(new MailReaderCommand(MailOperationDisplay.GetGlyph(slot.Operation), slot.Title,
                captured is null ? static () => { } : () => Observe(ViewModel.OperationClickedCommand.ExecuteAsync(captured)), slot.IsEnabled,
                Shortcut: ShortcutToolTips.ActionFor(slot.Operation)));
        }
        while (commands.Count > 0 && commands[^1] is null) commands.RemoveAt(commands.Count - 1);
        // A loaded message keeps the light/dark toggle and pop out on the bar; a saved message file and the
        // placeholder set get neither.
        if (plan.Kind == MailReaderCommandPlanKind.Message)
        {
            commands.Add(null);
            commands.Add(new MailReaderCommand(_dark ? WinoIconGlyph.LightEditor : WinoIconGlyph.DarkEditor, ThemeLabel, ToggleTheme));
            AppendPopOutCommand(commands);
        }
        var overflow = plan.Overflow;
        _commandBar.SetCommands(commands, overflow.Count == 0 ? null : () => BuildMoreMenu(overflow));
    }

    private NSMenu BuildMoreMenu(IReadOnlyList<MailOperationMenuItem> items)
    {
        var menu = new NSMenu { AutoEnablesItems = false };
        bool previousSeparator = true;
        foreach (var item in items)
        {
            if (item.Operation == MailOperation.Seperator)
            {
                if (!previousSeparator) menu.AddItem(NSMenuItem.SeparatorItem);
                previousSeparator = true;
                continue;
            }
            var title = MailOperationDisplay.GetTitle(item.Operation);
            if (string.IsNullOrEmpty(title)) continue;
            var captured = item;
            if (item.Operation is MailOperation.Snooze or MailOperation.FollowUp or MailOperation.BlockSender) title += "…";
            var menuItem = new NSMenuItem(title, (_, _) => Observe(ViewModel.OperationClickedCommand.ExecuteAsync(captured))) { Enabled = item.IsEnabled };
            menuItem.Image = MailOperationPresentation.Image(item.Operation);
            menu.AddItem(menuItem);
            previousSeparator = false;
        }
        if (!previousSeparator) menu.AddItem(NSMenuItem.SeparatorItem);
        // Windows OperationCommandBar: the Reader View toggle (simplified Readability layout); the theme toggle stays on the bar.
        var readerView = new NSMenuItem(Translator.Reader_ReaderView, (_, _) => ToggleReaderView())
        {
            State = ViewModel.IsReaderViewEnabled ? NSCellStateValue.On : NSCellStateValue.Off,
            Enabled = !string.IsNullOrWhiteSpace(_currentRenderedHtml),
            Image = WinoIcons.Image(WinoIconGlyph.Document, 16)
        };
        menu.AddItem(readerView);
        return menu;
    }

    /// <summary>Re-renders the current message (or its translation) in the other layout; kept for this reader's lifetime.</summary>
    private void ToggleReaderView()
    {
        if (_reader is null || _disposedReader) return;
        ViewModel.IsReaderViewEnabled = !ViewModel.IsReaderViewEnabled;
        _reader.IsReaderView = ViewModel.IsReaderViewEnabled;
        RefreshFind();
    }

    private string ThemeLabel => _dark ? Translator.Composer_LightTheme : Translator.Composer_DarkTheme;

    private void ToggleTheme()
    {
        if (_reader is null || _disposedReader) return;
        _dark = !_dark;
        ViewModel.IsDarkWebviewRenderer = _dark;
        UpdateCommandBar();
        ApplyReaderPresentation();
    }

    // ---- Attachments ----

    private void UpdateAttachments()
    {
        foreach (var view in _attachmentTiles.ArrangedSubviews)
        {
            _attachmentTiles.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
            view.Dispose();
        }
        var attachments = ViewModel.Attachments.ToArray();
        foreach (var attachment in attachments) _attachmentTiles.AddArrangedSubview(CreateTile(attachment));
        _attachmentStrip.Hidden = attachments.Length == 0;
        bool saveAll = attachments.Length >= 2;
        _saveAllButton.Hidden = !saveAll;
        // Deactivate before activating: both sets pin the tiles' trailing edge.
        if (saveAll)
        {
            _tilesToTrailing.Active = false;
            _stripTrailing.Active = _tilesToSaveAll.Active = true;
        }
        else
        {
            _stripTrailing.Active = _tilesToSaveAll.Active = false;
            _tilesToTrailing.Active = true;
        }
    }

    private NSView CreateTile(MailAttachmentViewModel attachment)
    {
        var icon = AttachmentFileIcons.ImageView(attachment.FileName, 32);
        var name = WinoStyle.Label(attachment.FileName, NSFont.SystemFontOfSize(12, NSFontWeight.Semibold));
        name.LineBreakMode = NSLineBreakMode.TruncatingMiddle;
        name.WidthAnchor.ConstraintLessThanOrEqualTo(180).Active = true;
        var details = WinoStyle.Label(attachment.DetailsText, WinoStyle.Caption, WinoStyle.SecondaryText);
        var text = WinoLayout.VStack(1, name, details);
        text.Alignment = NSLayoutAttribute.Leading;
        var row = WinoLayout.HStack(10, icon, text);
        row.EdgeInsets = new NSEdgeInsets(0, 8, 0, 12);
        var tile = new AttachmentTile { Fill = WinoStyle.Dynamic(WinoStyle.Hex(0xF7F7F8), NSColor.White.ColorWithAlphaComponent((nfloat)0.06)), Stroke = WinoStyle.ZoneStroke, CornerRadius = WinoStyle.ControlRadius };
        WinoLayout.Fill(row, tile);
        tile.HeightAnchor.ConstraintEqualTo((nfloat)AttachmentTileHeight).Active = true;
        tile.ToolTip = attachment.FileName;
        tile.AccessibilityLabel = $"{attachment.FileName}, {attachment.DetailsText}";
        tile.Opened += (_, _) => Observe(ViewModel.OpenAttachmentCommand.ExecuteAsync(attachment));
        tile.Menu = new NSMenu();
        tile.Menu.AddItem(new NSMenuItem(Translator.Buttons_Open, (_, _) => Observe(ViewModel.OpenAttachmentCommand.ExecuteAsync(attachment))) { Image = OpenIcon });
        tile.Menu.AddItem(new NSMenuItem(Translator.Buttons_Copy, (_, _) => Observe(ViewModel.CopyAttachmentCommand.ExecuteAsync(attachment))) { Image = CopyIcon });
        tile.Menu.AddItem(new NSMenuItem(Translator.Buttons_Save, (_, _) => Observe(ViewModel.SaveAttachmentCommand.ExecuteAsync(attachment))) { Image = SaveIcon });
        if (ViewModel.CanSaveAttachmentAs)
            tile.Menu.AddItem(new NSMenuItem(Translator.Attachment_SaveAs, (_, _) => Observe(ViewModel.SaveAttachmentAsCommand.ExecuteAsync(attachment))));
        return tile;
    }

    private static readonly NSImage OpenIcon = WinoIcons.Image(WinoIconGlyph.Open, 16);
    private static readonly NSImage CopyIcon = WinoIcons.Image(WinoIconGlyph.Copy, 16);
    private static readonly NSImage SaveIcon = WinoIcons.Image(WinoIconGlyph.Save, 16);

    // ---- Rendering ----

    private bool IsDarkAppearance()
        => View.EffectiveAppearance.FindBestMatch([NSAppearance.NameAqua.ToString(), NSAppearance.NameDarkAqua.ToString()]) == NSAppearance.NameDarkAqua.ToString();

    public override void ViewDidLayout()
    {
        base.ViewDidLayout();
        ApplyWidthState(View.Bounds.Width);
        FitInvitationDetail();
        _replyBubbles?.SetWidth(_mailView.Frame.Width);
        var dark = IsDarkAppearance();
        if (dark == _dark || _reader is null || _disposedReader) return;
        _dark = dark;
        ViewModel.IsDarkWebviewRenderer = dark;
        UpdateCommandBar();
        ApplyReaderPresentation();
    }

    /// <summary>
    /// The reader's adaptive layout. The command bar folds into More on its own (it gives way to the
    /// subject); at Mac reading pane and pop-out widths the margins also tighten.
    /// </summary>
    private void ApplyWidthState(nfloat width)
    {
        if (width <= 0) return;
        var state = width < CompactWidth ? ReaderWidthState.Compact : width < NarrowWidth ? ReaderWidthState.Narrow : ReaderWidthState.Wide;
        if (state == _widthState) return;
        _widthState = state;

        double inset = state == ReaderWidthState.Wide ? 24 : 14;
        _subjectLeading.Constant = (nfloat)inset;
        _header.EdgeInsets = new NSEdgeInsets(state == ReaderWidthState.Wide ? 14 : 12, (nfloat)inset, 10, (nfloat)inset);
        foreach (var constraint in _headerWidths) constraint.Constant = (nfloat)(-2 * inset);
        _bodyLeading.Constant = (nfloat)inset;
        _bodyTrailing.Constant = (nfloat)(-inset);
        _bodyBottom.Constant = (nfloat)(-inset);
        _stripLeading.Constant = (nfloat)inset;
        _stripTrailing.Constant = (nfloat)(-inset);
        _tilesToTrailing.Constant = (nfloat)(-inset);
        _avatar.Hidden = state == ReaderWidthState.Compact;
        SetInvitationAnswersCompact(state != ReaderWidthState.Wide);
        SetReadReceiptCompact(state != ReaderWidthState.Wide);
    }

    // ---- Wino Intelligence hooks (MailRenderingPageViewController.Intelligence.cs) ----

    /// <summary>Returns the HTML the body shows: the translation while one is applied, otherwise <paramref name="html"/>.</summary>
    private partial Task<string> ResolveActiveHtmlAsync(string html);

    /// <summary>Builds the intelligence header inside <paramref name="host"/> (hidden, between the chips and the image banner).</summary>
    private partial void BuildIntelligenceHeader(NSView host);

    /// <summary>A new message is about to load into the reader.</summary>
    private partial void IntelligenceBeginItem(MailItemViewModel? item);

    /// <summary>The body HTML of the current message is being rendered; completes when the intelligence context is loaded.</summary>
    private partial Task IntelligenceHtmlRendered(string html);

    /// <summary>The rendered body was cleared (the reader went idle); any translation of it is dropped.</summary>
    private partial void IntelligenceContentCleared();

    /// <summary>The reader is leaving or being disposed. Must be safe to call more than once.</summary>
    private partial void IntelligenceDispose();

#if DEBUG
    /// <summary>
    /// Debug-bridge commands for the reader (DEBUG builds only): <c>reader-badges</c> (unsubscribe
    /// and S/MIME state with the status row), <c>reader-print</c> (opens the print panel sheet and
    /// returns at once so <c>snap</c> can capture it), <c>reader-pdf PATH</c> (exports the message;
    /// a relative path lands in the debug folder), <c>reader-source</c> (opens the message source sheet) and
    /// <c>reader-pointer X Y [click]</c> (moves the pointer to a point of the mail view, and clicks there, as the mouse does).
    /// </summary>
    private void RegisterReaderDebugCommands()
    {
        MacDebugBridge.Register("reader-badges", _ => ReaderDebugAsync(() =>
            $"canUnsubscribe={ViewModel.CanUnsubscribe} signed={ViewModel.IsSmimeSigned} valid={ViewModel.SmimeSignaturesValid} " +
            $"encrypted={ViewModel.IsSmimeEncrypted} | {_statusRow.Dump()} | printPresenter={(ViewModel.PrintPresenter is null ? "none" : "set")}"));
        MacDebugBridge.Register("reader-print", _ => ReaderDebugAsync(() =>
        {
            if (_disposedReader || ViewModel.PrintPresenter is not { } presenter) return "no print presenter";
            Observe(presenter.PrintAsync(new Wino.Core.Domain.Models.Printing.MailPrintRequest(string.IsNullOrWhiteSpace(ViewModel.Subject) ? Translator.MailItemNoSubject : ViewModel.Subject)));
            return "print panel requested";
        }));
        MacDebugBridge.Register("reader-pdf", async args =>
        {
            if (args.Length == 0) return "usage: reader-pdf PATH";
            var path = string.Join(' ', args);
            if (!Path.IsPathRooted(path)) path = Path.Combine(Path.GetTempPath(), "wino-debug", path);
            IMailPrintPresenter? presenter = null;
            await Dispatcher.ExecuteOnUIThread(() => presenter = _disposedReader ? null : ViewModel.PrintPresenter);
            if (presenter is null) return "no print presenter";
            var result = await presenter.ExportPdfAsync(path);
            return $"{result.Status} {path} {result.ErrorMessage}".TrimEnd();
        });
        MacDebugBridge.Register("reader-view", args => ReaderDebugAsync(() =>
        {
            if (args.Length > 0 && (args[0] == "on") != ViewModel.IsReaderViewEnabled) ToggleReaderView();
            return $"readerView={ViewModel.IsReaderViewEnabled} rendered={!string.IsNullOrWhiteSpace(_currentRenderedHtml)}";
        }));
        MacDebugBridge.Register("reader-recipients", args => ReaderDebugAsync(() =>
        {
            // "reader-recipients card" opens the sender's contact card.
            if (args.Length > 0 && args[0] == "card" && _senderLink is not null) ShowContactCard(ViewModel.FromName, ViewModel.FromAddress, _senderLink);
            return _recipientRows.Dump() + $" card={_personHub.IsShown}";
        }));
        // "reader-frames": frames drawn so far and whether the view counts as visible (animations run only then).
        MacDebugBridge.Register("reader-menu", _ => ReaderDebugAsync(() => $"{LastReaderMenu} theme={CreateMenu().Appearance?.Name} message={(_dark ? "dark" : "light")}"));
        MacDebugBridge.Register("reader-find", args => ReaderDebugAsync(() =>
        {
            ViewModel.OpenFind();
            ViewModel.FindQuery = string.Join(' ', args);
            return ViewModel.FindStatusText;
        }));
        MacDebugBridge.Register("reader-frames", _ => ReaderDebugAsync(() =>
            $"frames={_mailView.Controller.FrameCount} visible={_mailView.Controller.IsVisible} lastFrameMs={_mailView.Controller.LastFrameMs:F1}"));
        MacDebugBridge.Register("reader-pointer", args => ReaderDebugAsync(() =>
        {
            var point = new Wino.Tuval.Primitives.PxPoint(float.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture));
            string? hovered = null;
            void OnHover(object? sender, Wino.Tuval.LinkHoverEventArgs e) => hovered = e.Link?.Effective ?? "none";
            _mailView.LinkHoverChanged += OnHover;
            var controller = _mailView.Controller;
            controller.PointerMoved(point, Wino.Tuval.Platform.KeyModifiers.None);
            if (args.Length > 2 && args[2] is "press" or "click")
                controller.PointerPressed(point, Wino.Tuval.Platform.PointerButtons.Left, Wino.Tuval.Platform.KeyModifiers.None, Wino.Tuval.Platform.PointerKind.Mouse, 1);
            if (args.Length > 2 && args[2] == "click")
                controller.PointerReleased(point, Wino.Tuval.Platform.PointerButtons.Left, Wino.Tuval.Platform.KeyModifiers.None);

            _mailView.LinkHoverChanged -= OnHover;
            return $"hover={hovered ?? "unchanged"} targetBar={(_linkTarget.Hidden ? "hidden" : "shown")}";
        }));
        // "reader-key NAME": an engine key such as Tab, Enter or Space in the body.
        MacDebugBridge.Register("reader-key", args => ReaderDebugAsync(() =>
        {
            View.Window?.MakeFirstResponder(_mailView);
            return _mailView.Controller.KeyDown(Enum.Parse<Wino.Tuval.Platform.Key>(args[0]), Wino.Tuval.Platform.KeyModifiers.None) ? "handled" : "not handled";
        }));
        // "reader-more" lists the bar's More menu; "reader-more TITLE" runs the entry with that title.
        MacDebugBridge.Register("reader-more", args => ReaderDebugAsync(() => RunMenu(
            BuildMoreMenu(MailReaderCommandLayout.Build(ViewModel.MenuItems, _currentItem is not null, offerMove: false).Overflow), args)));
        // "reader-attachment N" lists the menu of the Nth attachment tile; "reader-attachment N TITLE" runs the entry with that title.
        MacDebugBridge.Register("reader-attachment", args => ReaderDebugAsync(() =>
            args.Length > 0 && int.TryParse(args[0], out var tile) && _attachmentTiles.ArrangedSubviews.ElementAtOrDefault(tile)?.Menu is { } menu
                ? RunMenu(menu, args[1..])
                : "no such attachment"));
        MacDebugBridge.Register("reader-source", _ => ReaderDebugAsync(() =>
        {
            var item = ViewModel.MenuItems.OfType<MailOperationMenuItem>().FirstOrDefault(candidate => candidate.Operation == MailOperation.ViewMessageSource);
            if (item is null) return "no message source operation";
            Observe(ViewModel.OperationClickedCommand.ExecuteAsync(item));
            return "message source requested";
        }));
    }

    private static string RunMenu(NSMenu menu, string[] title)
    {
        if (title.Length == 0) return string.Join(" | ", menu.Items.Select(item => item.IsSeparatorItem ? "-" : item.Title));
        var name = string.Join(' ', title);
        var index = Array.FindIndex(menu.Items, item => item.Title == name);
        if (index < 0) return "no item " + name;
        menu.PerformActionForItem(index);
        return "ran " + name;
    }

    private async Task<string> ReaderDebugAsync(Func<string> read)
    {
        var result = string.Empty;
        await Dispatcher.ExecuteOnUIThread(() => result = read());
        return result;
    }
#endif

    private void CloseRequested(object? sender, EventArgs args)
    {
        // A popped-out reader closes its own window (Windows CloseHostedInstance); the pane goes idle otherwise.
        if (ClosePopOutWindow()) return;
        WeakReferenceMessenger.Default.Send(new DisposeRenderingFrameRequested());
    }

    private async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { ReportError(exception); }
    }

    protected override async Task DeactivateAsync()
    {
        ViewModel.CloseRequested -= CloseRequested;
        ViewModel.ComposeRequested -= ComposeRequested;
        CloseContactCard();
        ViewModel.PreferencesService.PreferenceChanged -= PreferenceChanged;
        ViewModel.MessageReader = null;
        ViewModel.PrintPresenter = null!;
        ViewModel.OnNavigatedFrom(NavigationMode.New, null);
        FindDispose();
        IntelligenceDispose();
        InvitationDispose();
        ReadReceiptDispose();
        SuggestionsDispose();
        await DisposeReaderAsync();
    }

    private void PreferenceChanged(object? sender, string name)
    {
        if (name is nameof(IPreferencesService.IsReaderFoldingEnabled) or nameof(IPreferencesService.IsConversationFoldingEnabled)
            or nameof(IPreferencesService.ReaderFont) or nameof(IPreferencesService.ReaderFontSize))
        {
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => ReaderPreferenceChanged(name));
            return;
        }

        if (name != nameof(IPreferencesService.IsShowActionLabelsEnabled)) return;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() => _commandBar.ShowsLabels = ViewModel.PreferencesService.IsShowActionLabelsEnabled);
    }

    private async Task DisposeReaderAsync()
    {
        if (_reader is null || _disposedReader) return;
        _disposedReader = true;
        _replyBubbles?.StopWatching();
        _systemColorsChanged?.Dispose();
        _linkTarget.Clear();
        ViewModel.PrintPresenter = null!;
        try { await _reader.ClearAsync(); _reader.Detach(); }
        catch (Exception exception) { ReportError(exception); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ViewModel.CloseRequested -= CloseRequested;
            ViewModel.ComposeRequested -= ComposeRequested;
            ViewModel.PreferencesService.PreferenceChanged -= PreferenceChanged;
            FindDispose();
            IntelligenceDispose();
            InvitationDispose();
            ReadReceiptDispose();
            SuggestionsDispose();
            if (!_disposedReader && _reader is not null) _ = DisposeReaderAsync();
        }
        base.Dispose(disposing);
    }

    private const double AttachmentTileHeight = 48;

    /// <summary>The tile strip; its trailing edge fades out while more tiles lie beyond it.</summary>
    private sealed class AttachmentStripScrollView : NSScrollView
    {
        private const double FadeWidth = 36;
        private readonly CoreAnimation.CAGradientLayer _fade = new()
        {
            StartPoint = new CGPoint(0, 0.5),
            EndPoint = new CGPoint(1, 0.5),
            Colors = [NSColor.Black.CGColor, NSColor.Black.CGColor, NSColor.Clear.CGColor]
        };

        public AttachmentStripScrollView() => WantsLayer = true;

        public override void Layout()
        {
            base.Layout();
            UpdateFade();
        }

        public override void ReflectScrolledClipView(NSClipView clipView)
        {
            base.ReflectScrolledClipView(clipView);
            UpdateFade();
        }

        private void UpdateFade()
        {
            if (Layer is not { } layer) return;
            var width = Bounds.Width;
            bool more = width > FadeWidth && (DocumentView?.Frame.Width ?? 0) - ContentView.Bounds.GetMaxX() > 1;
            if (!more)
            {
                if (layer.Mask is not null) layer.Mask = null;
                return;
            }
            CoreAnimation.CATransaction.Begin();
            CoreAnimation.CATransaction.DisableActions = true;
            _fade.Frame = Bounds;
            _fade.Locations = [Foundation.NSNumber.FromDouble(0), Foundation.NSNumber.FromDouble((width - FadeWidth) / width), Foundation.NSNumber.FromDouble(1)];
            layer.Mask = _fade;
            CoreAnimation.CATransaction.Commit();
        }
    }

    /// <summary>Attachment tile: click opens, right-click shows Open, Copy and Save.</summary>
    private sealed class AttachmentTile : WinoSurfaceView
    {
        public event EventHandler? Opened;

        public AttachmentTile()
        {
            AccessibilityElement = true;
            AccessibilityRole = NSAccessibilityRoles.ButtonRole;
        }

        public override void MouseUp(NSEvent theEvent)
        {
            if (Bounds.Contains(ConvertPointFromView(theEvent.LocationInWindow, null))) Opened?.Invoke(this, EventArgs.Empty);
        }

        public override void MouseDown(NSEvent theEvent)
        {
        }

        public override bool AccessibilityPerformPress()
        {
            Opened?.Invoke(this, EventArgs.Empty);
            return true;
        }
    }
}
