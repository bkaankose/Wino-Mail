using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Contacts;

/// <summary>
/// The person hub (Windows PersonHubPanel): picture, name and secondary line over a segmented control with
/// Overview, Messages and Files. Lists follow the view model's collections row by row. The controller is
/// created once with its view model and reused for every person; <see cref="PersonHubPresenter"/> loads and detaches it.
/// </summary>
public sealed class PersonHubViewController : NSViewController
{
    public const double HubWidth = 400;
    public const double HubHeight = 560;

    private readonly PersonHubViewModel _viewModel;
    private readonly MacSenderPictureProvider _pictures;
    private readonly IWinoLogger _logger;
    private readonly List<IDisposable> _lists = new();

    private WinoContactPicture _picture = null!;
    private NSTextField _name = null!;
    private NSTextField _secondary = null!;
    private NSTextField _address = null!;
    private NSProgressIndicator _loading = null!;
    private NSSegmentedControl _tabs = null!;
    private NSScrollView[] _pages = null!;

    private NSView _contactSection = null!;
    private NSButton _sendMail = null!;
    private NSButton _openInContacts = null!;
    private NSButton _addToContacts = null!;
    private NSTextField _recentMessagesEmpty = null!;
    private NSButton _seeAllMessages = null!;
    private NSTextField _recentFilesEmpty = null!;
    private NSButton _seeAllFiles = null!;
    private NSView _meetingsSection = null!;
    private PersonHubRowList<PersonHubMeetingRowViewModel> _meetings = null!;
    private PersonHubRowList<PersonHubMessageRowViewModel> _recentMessages = null!;
    private PersonHubRowList<PersonHubMessageRowViewModel> _messages = null!;
    private PersonHubRowList<PersonHubFileRowViewModel> _recentFiles = null!;
    private PersonHubRowList<PersonHubFileRowViewModel> _files = null!;

    private NSTextField _messagesEmpty = null!;
    private NSView _gatherRow = null!;
    private NSProgressIndicator _gatherSpinner = null!;
    private NSTextField _gatherText = null!;
    private NSTextField _filesEmpty = null!;
    private NSButton _lookInOlderMail = null!;
    private bool _disposed;

    public PersonHubViewController(PersonHubViewModel viewModel, MacSenderPictureProvider pictures, IWinoLogger logger)
    {
        _viewModel = viewModel;
        _pictures = pictures;
        _logger = logger;
    }

    public PersonHubViewModel ViewModel => _viewModel;

    public override void LoadView()
    {
        var root = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        root.WidthAnchor.ConstraintEqualTo((nfloat)HubWidth).Active = true;
        root.HeightAnchor.ConstraintEqualTo((nfloat)HubHeight).Active = true;

        _picture = new WinoContactPicture(48);
        _name = WinoStyle.Label(string.Empty, NSFont.SystemFontOfSize(15, NSFontWeight.Semibold));
        _name.Selectable = true;
        _name.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        _secondary = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
        _secondary.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        _address = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
        _address.Selectable = true;
        _address.LineBreakMode = NSLineBreakMode.TruncatingMiddle;
        _address.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        var identity = WinoLayout.VStack(1, _name, _secondary, _address);
        identity.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        _loading = new NSProgressIndicator { Style = NSProgressIndicatorStyle.Spinning, Indeterminate = true, ControlSize = NSControlSize.Small, IsDisplayedWhenStopped = false, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(_loading, 16, 16);
        var header = WinoLayout.HStack(12, _picture, identity, _loading);

        _tabs = new NSSegmentedControl
        {
            SegmentCount = 3,
            TrackingMode = NSSegmentSwitchTracking.SelectOne,
            SegmentDistribution = NSSegmentDistribution.FillEqually,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        _tabs.SetLabel(Translator.PersonHub_TabOverview, 0);
        _tabs.SetLabel(Translator.PersonHub_TabMessages, 1);
        _tabs.SetLabel(Translator.PersonHub_TabFiles, 2);
        WinoStyle.UseAccentSelection(_tabs);
        _tabs.Activated += (_, _) => _viewModel.SelectedTabIndex = (int)_tabs.SelectedSegment;

        var content = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        _pages = [BuildOverview(), BuildMessages(), BuildFiles()];
        foreach (var page in _pages) WinoLayout.Fill(page, content);

        var top = WinoLayout.VStack(12, header, _tabs);
        header.WidthAnchor.ConstraintEqualTo(top.WidthAnchor).Active = true;
        _tabs.WidthAnchor.ConstraintEqualTo(top.WidthAnchor).Active = true;
        root.AddSubview(top);
        root.AddSubview(content);
        content.TranslatesAutoresizingMaskIntoConstraints = false;
        NSLayoutConstraint.ActivateConstraints(
        [
            top.TopAnchor.ConstraintEqualTo(root.TopAnchor, 14),
            top.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor, 16),
            top.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor, -16),
            content.TopAnchor.ConstraintEqualTo(top.BottomAnchor, 8),
            content.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            content.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
            content.BottomAnchor.ConstraintEqualTo(root.BottomAnchor)
        ]);
        View = root;

        _viewModel.PropertyChanged += ViewModelPropertyChanged;
        ApplyAll();
    }

    // ---- Pages ----

    private NSScrollView BuildOverview()
    {
        _contactSection = Section(Translator.PersonHub_ContactSection, null, out var contactBody);
        _contactLines = Track(new PersonHubRowList<PersonHubContactLineViewModel>(_viewModel.ContactLines,
            line => new PersonHubContactLineRow(line, CopyValue, SendMailTo)));
        AddFull(contactBody, _contactLines.Stack);

        _sendMail = new NSButton { Title = Translator.ContactAction_SendMail, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        _sendMail.Image = WinoIcons.Image(WinoIconGlyph.Mail, 14);
        _sendMail.ImagePosition = NSCellImagePosition.ImageLeading;
        _sendMail.BezelColor = WinoStyle.Accent;
        _sendMail.KeyEquivalent = string.Empty;
        _sendMail.Activated += (_, _) => Run(_viewModel.SendMailCommand.ExecuteAsync(null));
        _openInContacts = new NSButton { Title = Translator.PersonHub_OpenInContacts, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        _openInContacts.Image = WinoIcons.Image(WinoIconGlyph.People, 14);
        _openInContacts.ImagePosition = NSCellImagePosition.ImageLeading;
        _openInContacts.Activated += (_, _) => Run(_viewModel.OpenInContactsCommand.ExecuteAsync(null));
        _addToContacts = new NSButton { Title = Translator.PersonHub_AddToContacts, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        _addToContacts.Image = WinoIcons.Image(WinoIconGlyph.PersonAdd, 14);
        _addToContacts.ImagePosition = NSCellImagePosition.ImageLeading;
        _addToContacts.Activated += (_, _) => Run(_viewModel.AddToContactsCommand.ExecuteAsync(null));
        var actions = WinoLayout.HStack(8, _sendMail, _openInContacts, _addToContacts);

        _seeAllMessages = Link(Translator.PersonHub_SeeAllMessages, () => _viewModel.SelectTabCommand.Execute(PersonHubTab.Messages));
        var recentMessagesSection = Section(Translator.PersonHub_RecentMessages, _seeAllMessages, out var recentMessagesBody);
        _recentMessages = MessageList(_viewModel.RecentMessages);
        _recentMessagesEmpty = EmptyLabel();
        AddFull(recentMessagesBody, _recentMessages.Stack);
        AddFull(recentMessagesBody, _recentMessagesEmpty);

        _seeAllFiles = Link(Translator.PersonHub_SeeAllFiles, () => _viewModel.SelectTabCommand.Execute(PersonHubTab.Files));
        var recentFilesSection = Section(Translator.PersonHub_RecentFiles, _seeAllFiles, out var recentFilesBody);
        _recentFiles = FileList(_viewModel.RecentFiles);
        _recentFilesEmpty = EmptyLabel();
        AddFull(recentFilesBody, _recentFiles.Stack);
        AddFull(recentFilesBody, _recentFilesEmpty);

        _meetingsSection = Section(Translator.PersonHub_Meetings, null, out var meetingsBody);
        _meetings = Track(new PersonHubRowList<PersonHubMeetingRowViewModel>(_viewModel.Meetings, meeting =>
        {
            var row = new PersonHubMeetingRow(meeting);
            row.Invoked = () => Run(_viewModel.OpenMeetingCommand.ExecuteAsync(meeting));
            return row;
        }));
        _meetings.Changed += (_, _) => RefreshMeetingGroups();
        AddFull(meetingsBody, _meetings.Stack);

        return Page(_contactSection, actions, recentMessagesSection, recentFilesSection, _meetingsSection);
    }

    private PersonHubRowList<PersonHubContactLineViewModel> _contactLines = null!;

    private NSScrollView BuildMessages()
    {
        _messages = MessageList(_viewModel.Messages);
        _messagesEmpty = EmptyLabel();
        _recentMessages.Changed += (_, _) => ApplyMessagesState();
        _messages.Changed += (_, _) => ApplyMessagesState();
        return Page(_messages.Stack, _messagesEmpty);
    }

    private NSScrollView BuildFiles()
    {
        _gatherSpinner = new NSProgressIndicator { Style = NSProgressIndicatorStyle.Spinning, Indeterminate = true, ControlSize = NSControlSize.Small, IsDisplayedWhenStopped = false, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(_gatherSpinner, 16, 16);
        _gatherText = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        _gatherRow = WinoLayout.HStack(8, _gatherSpinner, _gatherText);
        _files = FileList(_viewModel.Files);
        _filesEmpty = EmptyLabel();
        _lookInOlderMail = new NSButton { Title = Translator.PersonHub_LookInOlderMail, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        _lookInOlderMail.Image = WinoIcons.Image(WinoIconGlyph.History, 14);
        _lookInOlderMail.ImagePosition = NSCellImagePosition.ImageLeading;
        _lookInOlderMail.Activated += (_, _) => Run(_viewModel.LookInOlderMailCommand.ExecuteAsync(null));
        var olderRow = WinoLayout.HStack(0, WinoLayout.Spacer(), _lookInOlderMail, WinoLayout.Spacer());
        _lookInOlderMailRow = olderRow;
        _recentFiles.Changed += (_, _) => ApplyFilesState();
        _files.Changed += (_, _) => ApplyFilesState();
        return Page(_gatherRow, _files.Stack, _filesEmpty, olderRow);
    }

    private NSView _lookInOlderMailRow = null!;

    private PersonHubRowList<PersonHubMessageRowViewModel> MessageList(System.Collections.ObjectModel.ObservableCollection<PersonHubMessageRowViewModel> items)
        => Track(new PersonHubRowList<PersonHubMessageRowViewModel>(items, message =>
        {
            var row = new PersonHubMessageRow(message, _viewModel.ShowAccountNames);
            row.Invoked = () => Run(_viewModel.OpenMailCommand.ExecuteAsync(message));
            return row;
        }));

    private PersonHubRowList<PersonHubFileRowViewModel> FileList(System.Collections.ObjectModel.ObservableCollection<PersonHubFileRowViewModel> items)
        => Track(new PersonHubRowList<PersonHubFileRowViewModel>(items, file => new PersonHubFileRow(file, _viewModel.ShowAccountNames,
            row => Run(_viewModel.OpenFileCommand.ExecuteAsync(row)),
            row => Run(_viewModel.SaveFileCommand.ExecuteAsync(row)),
            row => Run(_viewModel.OpenFileMailCommand.ExecuteAsync(row)))));

    private T Track<T>(T list) where T : IDisposable
    {
        _lists.Add(list);
        return list;
    }

    private static NSScrollView Page(params NSView[] children)
    {
        var stack = WinoLayout.VStack(16);
        var document = new FlippedView();
        document.AddSubview(stack);
        var scroll = new NSScrollView
        {
            DocumentView = document,
            HasVerticalScroller = true,
            AutohidesScrollers = true,
            DrawsBackground = false,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        NSLayoutConstraint.ActivateConstraints(
        [
            document.WidthAnchor.ConstraintEqualTo(scroll.ContentView.WidthAnchor),
            stack.LeadingAnchor.ConstraintEqualTo(document.LeadingAnchor, 10),
            stack.TrailingAnchor.ConstraintEqualTo(document.TrailingAnchor, -10),
            stack.TopAnchor.ConstraintEqualTo(document.TopAnchor, 8),
            stack.BottomAnchor.ConstraintEqualTo(document.BottomAnchor, -14)
        ]);
        foreach (var child in children) AddFull(stack, child);
        return scroll;
    }

    private static NSView Section(string title, NSView? accessory, out NSStackView body)
    {
        var heading = WinoStyle.Label(title, WinoStyle.CaptionStrong, WinoStyle.SecondaryText);
        heading.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        var headerRow = accessory is null ? WinoLayout.HStack(0, heading) : WinoLayout.HStack(8, heading, accessory);
        body = WinoLayout.VStack(2);
        var section = WinoLayout.VStack(4);
        section.EdgeInsets = new NSEdgeInsets(0, 0, 0, 0);
        AddFull(section, headerRow, 6);
        AddFull(section, body);
        return section;
    }

    private static void AddFull(NSStackView stack, NSView child, double inset = 0)
    {
        stack.AddArrangedSubview(child);
        child.LeadingAnchor.ConstraintEqualTo(stack.LeadingAnchor, (nfloat)inset).Active = true;
        child.TrailingAnchor.ConstraintEqualTo(stack.TrailingAnchor, (nfloat)(-inset)).Active = true;
    }

    private static NSTextField EmptyLabel()
    {
        var label = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        label.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        return label;
    }

    private NSButton Link(string title, Action action)
    {
        var link = new NSButton { Bordered = false, TranslatesAutoresizingMaskIntoConstraints = false };
        link.SetButtonType(NSButtonType.MomentaryChange);
        link.AttributedTitle = LinkTitle(title);
        WinoAccessibility.Label(link, title);
        link.SetContentCompressionResistancePriority(760, NSLayoutConstraintOrientation.Horizontal);
        link.Activated += (_, _) => action();
        return link;
    }

    private static Foundation.NSAttributedString LinkTitle(string title)
        => new(title, new NSStringAttributes { ForegroundColor = WinoStyle.Accent, Font = WinoStyle.Caption });

    // ---- State ----

    /// <summary>Shows the first page with its lists scrolled to the top, for the next person.</summary>
    public void PrepareForPerson()
    {
        if (!ViewLoaded) _ = View;
        foreach (var page in _pages) page.ContentView.ScrollToPoint(new CGPoint(0, 0));
        foreach (var page in _pages) page.ReflectScrolledClipView(page.ContentView);
        RefreshPicture();
    }

    /// <summary>The sender picture provider found or dropped a picture for this address (null: every address).</summary>
    public void PictureChanged(string? address)
    {
        if (!ViewLoaded || _disposed) return;
        if (address is null || string.Equals(address, _viewModel.PrimaryAddress, StringComparison.OrdinalIgnoreCase)) RefreshPicture();
    }

    /// <summary>Follows the theme accent (the presenter forwards the static event; the controller lives as long as the app).</summary>
    public void RefreshAccent()
    {
        if (!ViewLoaded || _disposed) return;
        _sendMail.BezelColor = WinoStyle.Accent;
        _seeAllMessages.AttributedTitle = LinkTitle(Translator.PersonHub_SeeAllMessages);
        _seeAllFiles.AttributedTitle = LinkTitle(Translator.PersonHub_SeeAllFiles);
        foreach (var row in _recentMessages.Rows.Concat(_messages.Rows).OfType<PersonHubMessageRow>()) row.RefreshAccent();
    }

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!Foundation.NSThread.IsMain)
        {
            BeginInvokeOnMainThread(() => Apply(args.PropertyName));
            return;
        }
        Apply(args.PropertyName);
    }

    private void Apply(string? property)
    {
        if (_disposed) return;
        switch (property)
        {
            case nameof(PersonHubViewModel.DisplayName):
            case nameof(PersonHubViewModel.PrimaryAddress):
            case nameof(PersonHubViewModel.SecondaryLine):
                ApplyIdentity();
                ApplyActions();
                break;
            case nameof(PersonHubViewModel.SelectedTab):
            case nameof(PersonHubViewModel.SelectedTabIndex):
                ApplyTab();
                break;
            case nameof(PersonHubViewModel.IsLoading):
                ApplyLoading();
                break;
            case nameof(PersonHubViewModel.IsSavedContact):
            case nameof(PersonHubViewModel.Contact):
                ApplyActions();
                break;
            case nameof(PersonHubViewModel.IsGathering):
            case nameof(PersonHubViewModel.GatherStatusText):
            case nameof(PersonHubViewModel.HasMoreToSearch):
                ApplyFilesState();
                ApplyActions();
                break;
            case nameof(PersonHubViewModel.ShowAccountNames):
                ApplyAccountNames();
                break;
            case nameof(PersonHubViewModel.HasMessages):
            case nameof(PersonHubViewModel.MessagesEmptyText):
                ApplyMessagesState();
                break;
            case nameof(PersonHubViewModel.HasFiles):
            case nameof(PersonHubViewModel.FilesEmptyText):
                ApplyFilesState();
                break;
            case nameof(PersonHubViewModel.HasMeetings):
                _meetingsSection.Hidden = !_viewModel.HasMeetings;
                break;
            case nameof(PersonHubViewModel.HasContactLines):
                _contactSection.Hidden = !_viewModel.HasContactLines;
                break;
            case nameof(PersonHubViewModel.PendingCount):
            case nameof(PersonHubViewModel.ProcessedCount):
                break;
            default:
                ApplyAll();
                break;
        }
    }

    private void ApplyAll()
    {
        if (_disposed) return;
        ApplyIdentity();
        ApplyTab();
        ApplyLoading();
        ApplyActions();
        ApplyMessagesState();
        ApplyFilesState();
        ApplyAccountNames();
        _contactSection.Hidden = !_viewModel.HasContactLines;
        _meetingsSection.Hidden = !_viewModel.HasMeetings;
        RefreshMeetingGroups();
    }

    private void ApplyIdentity()
    {
        var name = string.IsNullOrWhiteSpace(_viewModel.DisplayName) ? _viewModel.PrimaryAddress : _viewModel.DisplayName;
        _name.StringValue = name ?? string.Empty;
        _secondary.StringValue = _viewModel.SecondaryLine ?? string.Empty;
        _secondary.Hidden = string.IsNullOrWhiteSpace(_viewModel.SecondaryLine);
        _address.StringValue = _viewModel.PrimaryAddress ?? string.Empty;
        _address.Hidden = string.IsNullOrWhiteSpace(_viewModel.PrimaryAddress) || string.Equals(name, _viewModel.PrimaryAddress, StringComparison.OrdinalIgnoreCase);
        WinoAccessibility.Label(View, name);
        RefreshPicture();
    }

    private void RefreshPicture()
    {
        var name = string.IsNullOrWhiteSpace(_viewModel.DisplayName) ? _viewModel.PrimaryAddress : _viewModel.DisplayName;
        _picture.SetIdentity(name, _viewModel.PrimaryAddress);
        _picture.Image = _pictures.Get(_viewModel.PrimaryAddress);
    }

    private void ApplyTab()
    {
        var index = Math.Clamp(_viewModel.SelectedTabIndex, 0, _pages.Length - 1);
        if (_tabs.SelectedSegment != index) _tabs.SelectedSegment = index;
        for (int page = 0; page < _pages.Length; page++) _pages[page].Hidden = page != index;
    }

    private void ApplyLoading()
    {
        if (_viewModel.IsLoading) _loading.StartAnimation(null);
        else _loading.StopAnimation(null);
        ApplyMessagesState();
        ApplyFilesState();
    }

    private void ApplyActions()
    {
        _sendMail.Enabled = _viewModel.SendMailCommand.CanExecute(null);
        _openInContacts.Hidden = !_viewModel.IsSavedContact;
        _openInContacts.Enabled = _viewModel.OpenInContactsCommand.CanExecute(null);
        _addToContacts.Hidden = _viewModel.IsSavedContact;
        _addToContacts.Enabled = _viewModel.AddToContactsCommand.CanExecute(null);
        _lookInOlderMail.Enabled = _viewModel.LookInOlderMailCommand.CanExecute(null);
    }

    private void ApplyMessagesState()
    {
        // While the first snapshot loads there is nothing to say yet; the header spinner covers it.
        bool showEmpty = !_viewModel.HasMessages && !_viewModel.IsLoading;
        _messagesEmpty.StringValue = _viewModel.MessagesEmptyText ?? string.Empty;
        _messagesEmpty.Hidden = !showEmpty;
        _recentMessagesEmpty.StringValue = _viewModel.MessagesEmptyText ?? string.Empty;
        _recentMessagesEmpty.Hidden = !showEmpty;
        _seeAllMessages.Hidden = _viewModel.Messages.Count <= _viewModel.RecentMessages.Count;
    }

    private void ApplyFilesState()
    {
        bool gathering = _viewModel.IsGathering;
        _gatherRow.Hidden = !gathering || string.IsNullOrWhiteSpace(_viewModel.GatherStatusText);
        _gatherText.StringValue = _viewModel.GatherStatusText ?? string.Empty;
        if (gathering) _gatherSpinner.StartAnimation(null);
        else _gatherSpinner.StopAnimation(null);

        bool showEmpty = !_viewModel.HasFiles && !_viewModel.IsLoading;
        _filesEmpty.StringValue = _viewModel.FilesEmptyText ?? string.Empty;
        _filesEmpty.Hidden = !showEmpty;
        _recentFilesEmpty.StringValue = _viewModel.FilesEmptyText ?? string.Empty;
        _recentFilesEmpty.Hidden = !showEmpty;
        _seeAllFiles.Hidden = _viewModel.Files.Count <= _viewModel.RecentFiles.Count;
        _lookInOlderMailRow.Hidden = !_viewModel.HasMoreToSearch;
        _lookInOlderMail.Enabled = _viewModel.LookInOlderMailCommand.CanExecute(null);
    }

    private void ApplyAccountNames()
    {
        bool show = _viewModel.ShowAccountNames;
        foreach (var row in _recentMessages.Rows.Concat(_messages.Rows).OfType<PersonHubMessageRow>()) row.SetShowAccount(show);
        foreach (var row in _recentFiles.Rows.Concat(_files.Rows).OfType<PersonHubFileRow>()) row.SetShowAccount(show);
    }

    private void RefreshMeetingGroups()
    {
        string? previous = null;
        foreach (var row in _meetings.Rows.OfType<PersonHubMeetingRow>())
        {
            row.ShowsGroup = !string.Equals(previous, row.Meeting.GroupTitle, StringComparison.Ordinal);
            previous = row.Meeting.GroupTitle;
        }
    }

    private void CopyValue(string value) => Run(_viewModel.CopyAddressCommand.ExecuteAsync(value));

    private void SendMailTo(string address) => Run(_viewModel.SendMailCommand.ExecuteAsync(address));

    private async void Run(Task task)
    {
        try { await task; }
        catch (Exception exception) { _logger.CaptureException(exception, nameof(PersonHubViewController)); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _viewModel.PropertyChanged -= ViewModelPropertyChanged;
            foreach (var list in _lists) list.Dispose();
            _lists.Clear();
        }
        base.Dispose(disposing);
    }

    private sealed class FlippedView : NSView
    {
        public FlippedView() => TranslatesAutoresizingMaskIntoConstraints = false;
        public override bool IsFlipped => true;
    }
}
