using System.ComponentModel;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Mail;

/// <summary>
/// The person hub (Mac PersonHubView, Windows PersonHubPanel) over <see cref="PersonHubViewModel"/>: the header with the
/// picture, name, address with Copy, job line and the Send mail and Open in People or Add to People icon buttons, a
/// segmented control for Overview, Messages and Files, and one scroll page per tab. Overview holds the saved contact's
/// other lines (tap copies), the five most recent messages and files, and the upcoming and past meetings; Messages lists
/// up to twenty messages; Files lists the gathered files with the
/// gathering progress and "Look in older mail". Rows follow the ViewModel's collections change by change
/// (<see cref="PersonHubRowList{T}"/>). <see cref="PersonHubPresenter"/> presents it and calls <see cref="Load"/>; the
/// hub detaches its ViewModel when it is dismissed (popover tap-out, sheet swipe, or a command's CloseRequested).
/// </summary>
public sealed partial class PersonHubViewController : UIViewController
{
    private const double PictureSize = 52;

    private readonly PersonHubViewModel _viewModel;
    private readonly IDispatcher _dispatcher;
    private readonly IWinoLogger _logger;
    private readonly UIKitSenderPictureProvider _pictures;
    private readonly Action _released;
    private readonly List<IDisposable> _lists = [];

    private readonly WinoContactPicture _picture = new(PictureSize);
    private readonly UILabel _name = WinoStyle.Label(string.Empty, WinoStyle.Scaled(20, UIFontWeight.Semibold), WinoStyle.PrimaryText, 2);
    private readonly UILabel _secondary = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.SecondaryText, 2);
    private readonly UILabel _address = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.SecondaryText);
    private readonly UIButton _copyAddress = IconButton(WinoIconGlyph.Copy, 14, 32, WinoStyle.SecondaryText);
    private readonly UIStackView _addressRow = WinoLayout.HStack(2);
    private readonly UIActivityIndicatorView _loading = new(UIActivityIndicatorViewStyle.Medium) { TranslatesAutoresizingMaskIntoConstraints = false, HidesWhenStopped = true };
    private readonly UISegmentedControl _tabs = new(Translator.PersonHub_TabOverview, Translator.PersonHub_TabMessages, Translator.PersonHub_TabFiles)
    {
        TranslatesAutoresizingMaskIntoConstraints = false,
        SelectedSegment = 0
    };
    private readonly UIScrollView[] _pages = [NewPage(), NewPage(), NewPage()];

    private readonly UIButton _sendMail = IconButton(WinoIconGlyph.NewMail, 20, 44, WinoStyle.Accent);
    private readonly UIButton _contactsAction = IconButton(WinoIconGlyph.ContactCard, 20, 44, WinoStyle.Accent);
    private readonly UIStackView _contactLines = RowStack();
    private UIView _contactCard = null!;
    private readonly UIStackView _recentMessages = RowStack();
    private readonly UILabel _recentMessagesEmpty = EmptyLabel();
    private readonly UIStackView _recentFiles = RowStack();
    private readonly UILabel _recentFilesEmpty = EmptyLabel();
    private readonly UIView _upcomingMeetingsSection = new();
    private readonly UIStackView _upcomingMeetings = RowStack();
    private readonly UIView _pastMeetingsSection = new();
    private readonly UIStackView _pastMeetings = RowStack();

    private readonly UIStackView _messages = RowStack();
    private readonly UILabel _messagesEmpty = EmptyLabel();

    private readonly UIStackView _files = RowStack();
    private readonly UILabel _filesEmpty = EmptyLabel();
    private readonly UIActivityIndicatorView _gatherSpinner = new(UIActivityIndicatorViewStyle.Medium) { TranslatesAutoresizingMaskIntoConstraints = false };
    private readonly UILabel _gatherText = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.SecondaryText, 0);
    private readonly UIStackView _gatherRow = WinoLayout.HStack(8);
    private readonly UIButton _lookOlder = new(UIButtonType.System) { TranslatesAutoresizingMaskIntoConstraints = false };

    private bool _isReleased;

    internal PersonHubViewController(PersonHubViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger, UIKitSenderPictureProvider pictures, Action released)
    {
        _viewModel = viewModel;
        _dispatcher = dispatcher;
        _logger = logger;
        _pictures = pictures;
        _released = released;
        _viewModel.PropertyChanged += ViewModelPropertyChanged;
        _viewModel.CloseRequested += ViewModelCloseRequested;
        _pictures.PictureChanged += PictureChanged;
    }

    public PersonHubViewModel ViewModel => _viewModel;

    /// <summary>Starts loading the person; called by the presenter once the hub is presented.</summary>
    public void Load(string? address, string? name, AccountContact? contact, Guid? accountId)
        => Observe(_viewModel.LoadAsync(address, name, contact, accountId));

    public override void LoadView()
    {
        var root = new UIView { BackgroundColor = UIColor.SystemGroupedBackground };
        WinoAccessibility.Label(root, Translator.PersonHub_ShowPerson);

        _name.AccessibilityTraits = UIAccessibilityTrait.Header;
        _address.LineBreakMode = UILineBreakMode.MiddleTruncation;
        WinoLayout.Priorities(_address, UILayoutConstraintAxis.Horizontal, 1, 250);
        _copyAddress.PrimaryActionTriggered += (_, _) => Observe(_viewModel.CopyAddressCommand.ExecuteAsync(null));
        _addressRow.Alignment = UIStackViewAlignment.Center;
        _addressRow.AddArrangedSubview(_address);
        _addressRow.AddArrangedSubview(_copyAddress);
        var names = WinoLayout.VStack(2, _name, _addressRow, _secondary);
        names.Alignment = UIStackViewAlignment.Leading;
        WinoLayout.Priorities(names, UILayoutConstraintAxis.Horizontal, 1, 250);
        _sendMail.PrimaryActionTriggered += (_, _) => Observe(_viewModel.SendMailCommand.ExecuteAsync(null));
        WinoAccessibility.Label(_sendMail, Translator.ContactAction_SendMail);
        _contactsAction.PrimaryActionTriggered += (_, _) =>
        {
            if (_viewModel.IsSavedContact) Observe(_viewModel.OpenInContactsCommand.ExecuteAsync(null));
            else Observe(_viewModel.AddToContactsCommand.ExecuteAsync(null));
        };
        var actions = WinoLayout.HStack(0, _loading, _sendMail, _contactsAction);
        actions.Alignment = UIStackViewAlignment.Center;
        var headerRow = WinoLayout.HStack(12, _picture, names, WinoLayout.Spacer(), actions);
        headerRow.Alignment = UIStackViewAlignment.Top;
        var header = WinoLayout.Insets(headerRow, 20, 16, 8, 12);

        _tabs.ValueChanged += (_, _) => _viewModel.SelectedTabIndex = (int)_tabs.SelectedSegment;
        var tabsRow = WinoLayout.Insets(WinoLayout.VStack(0, _tabs), 4, 16, 8, 16);
        tabsRow.Alignment = UIStackViewAlignment.Fill;

        var pages = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        foreach (var page in _pages) WinoLayout.Fill(page, pages);
        BuildOverview(_pages[0]);
        BuildMessages(_pages[1]);
        BuildFiles(_pages[2]);

        var column = WinoLayout.VStack(0, header, tabsRow, pages);
        column.Alignment = UIStackViewAlignment.Fill;
        pages.SetContentHuggingPriority(1, UILayoutConstraintAxis.Vertical);
        pages.SetContentCompressionResistancePriority(1, UILayoutConstraintAxis.Vertical);
        root.AddSubview(column);
        NSLayoutConstraint.ActivateConstraints(
        [
            column.LeadingAnchor.ConstraintEqualTo(root.SafeAreaLayoutGuide.LeadingAnchor),
            column.TrailingAnchor.ConstraintEqualTo(root.SafeAreaLayoutGuide.TrailingAnchor),
            column.TopAnchor.ConstraintEqualTo(root.SafeAreaLayoutGuide.TopAnchor),
            column.BottomAnchor.ConstraintEqualTo(root.BottomAnchor)
        ]);
        View = root;

        BindLists();
        ApplyAll();
    }

    public override void ViewDidDisappear(bool animated)
    {
        base.ViewDidDisappear(animated);
        if (IsBeingDismissed || PresentingViewController is null) Release();
    }

    // ------------------------------------------------------------ pages

    private void BuildOverview(UIScrollView page)
    {
        _contactCard = Card(_contactLines);

        var seeMessages = LinkButton(Translator.PersonHub_SeeAllMessages, () => _viewModel.SelectTabCommand.Execute(PersonHubTab.Messages));
        var recentMessages = Section(new UIView(), Translator.PersonHub_RecentMessages, Card(_recentMessages, _recentMessagesEmpty), seeMessages);

        var seeFiles = LinkButton(Translator.PersonHub_SeeAllFiles, () => _viewModel.SelectTabCommand.Execute(PersonHubTab.Files));
        var recentFiles = Section(new UIView(), Translator.PersonHub_RecentFiles, Card(_recentFiles, _recentFilesEmpty), seeFiles);

        Section(_upcomingMeetingsSection, Translator.PersonHub_MeetingsUpcoming, Card(_upcomingMeetings), null);
        Section(_pastMeetingsSection, Translator.PersonHub_MeetingsPast, Card(_pastMeetings), null);

        Fill(page, _contactCard, recentMessages, recentFiles, _upcomingMeetingsSection, _pastMeetingsSection);
    }

    private void BuildMessages(UIScrollView page)
        => Fill(page, Card(_messages, _messagesEmpty));

    private void BuildFiles(UIScrollView page)
    {
        _gatherSpinner.StartAnimating();
        _gatherText.SetContentHuggingPriority(1, UILayoutConstraintAxis.Horizontal);
        _gatherRow.AddArrangedSubview(_gatherSpinner);
        _gatherRow.AddArrangedSubview(_gatherText);
        WinoLayout.Insets(_gatherRow, 0, 4, 0, 4);

        var configuration = UIButtonConfiguration.GrayButtonConfiguration;
        configuration.Title = Translator.PersonHub_LookInOlderMail;
        configuration.Image = WinoIcons.TemplateImage(WinoIconGlyph.Find, 16);
        configuration.ImagePadding = 8;
        configuration.CornerStyle = UIButtonConfigurationCornerStyle.Large;
        _lookOlder.Configuration = configuration;
        _lookOlder.PrimaryActionTriggered += (_, _) => Observe(_viewModel.LookInOlderMailCommand.ExecuteAsync(null));
        _lookOlder.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;

        Fill(page, _gatherRow, Card(_files, _filesEmpty), _lookOlder);
    }

    private void BindLists()
    {
        _lists.Add(new PersonHubRowList<PersonHubContactLineViewModel>(_viewModel.ContactLines, _contactLines, ContactLineRow, ListChanged));
        _lists.Add(new PersonHubRowList<PersonHubMessageRowViewModel>(_viewModel.RecentMessages, _recentMessages, message => MessageRow(message, showSender: true), ListChanged));
        _lists.Add(new PersonHubRowList<PersonHubFileRowViewModel>(_viewModel.RecentFiles, _recentFiles, FileRow, ListChanged));
        _lists.Add(new PersonHubRowList<PersonHubMeetingRowViewModel>(_viewModel.UpcomingMeetings, _upcomingMeetings, MeetingRow, ListChanged));
        _lists.Add(new PersonHubRowList<PersonHubMeetingRowViewModel>(_viewModel.PastMeetings, _pastMeetings, MeetingRow, ListChanged));
        _lists.Add(new PersonHubRowList<PersonHubMessageRowViewModel>(_viewModel.Messages, _messages, message => MessageRow(message, showSender: false), ListChanged));
        _lists.Add(new PersonHubRowList<PersonHubFileRowViewModel>(_viewModel.Files, _files, FileRow, ListChanged));
    }

    // ------------------------------------------------------------ state

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_isReleased) return;
        if (!NSThread.IsMain)
        {
            _ = _dispatcher.ExecuteOnUIThread(() => Apply(args.PropertyName));
            return;
        }
        Apply(args.PropertyName);
    }

    private void Apply(string? propertyName)
    {
        if (_isReleased || !IsViewLoaded) return;
        switch (propertyName)
        {
            case nameof(PersonHubViewModel.DisplayName):
            case nameof(PersonHubViewModel.PrimaryAddress):
            case nameof(PersonHubViewModel.SecondaryLine):
                ApplyIdentity();
                ApplyActions();
                break;
            case nameof(PersonHubViewModel.IsSavedContact):
            case nameof(PersonHubViewModel.Contact):
                ApplyActions();
                break;
            case nameof(PersonHubViewModel.SelectedTabIndex):
            case nameof(PersonHubViewModel.SelectedTab):
                ApplyTab();
                break;
            case nameof(PersonHubViewModel.IsLoading):
                ApplyLoading();
                break;
            case nameof(PersonHubViewModel.IsGathering):
            case nameof(PersonHubViewModel.GatherStatusText):
            case nameof(PersonHubViewModel.HasMoreToSearch):
                ApplyGathering();
                break;
            case nameof(PersonHubViewModel.HasMessages):
            case nameof(PersonHubViewModel.HasFiles):
            case nameof(PersonHubViewModel.HasUpcomingMeetings):
            case nameof(PersonHubViewModel.HasPastMeetings):
            case nameof(PersonHubViewModel.HasContactLines):
            case nameof(PersonHubViewModel.MessagesEmptyText):
            case nameof(PersonHubViewModel.FilesEmptyText):
                ApplyEmptyStates();
                break;
            case null or "":
                ApplyAll();
                break;
        }
    }

    private void ApplyAll()
    {
        ApplyIdentity();
        ApplyActions();
        ApplyTab();
        ApplyLoading();
        ApplyGathering();
        ApplyEmptyStates();
    }

    private void ApplyIdentity()
    {
        var name = string.IsNullOrWhiteSpace(_viewModel.DisplayName) ? _viewModel.PrimaryAddress : _viewModel.DisplayName;
        _name.Text = name;
        _address.Text = _viewModel.PrimaryAddress;
        _addressRow.Hidden = string.IsNullOrWhiteSpace(_viewModel.PrimaryAddress);
        WinoAccessibility.Label(_copyAddress, string.Format(Translator.PersonHub_CopyValue, _viewModel.PrimaryAddress));
        _secondary.Text = _viewModel.SecondaryLine;
        _secondary.Hidden = string.IsNullOrWhiteSpace(_viewModel.SecondaryLine);
        _picture.SetIdentity(name, _viewModel.PrimaryAddress);
        _picture.Image = _pictures.Get(_viewModel.PrimaryAddress);
        Title = name;
    }

    private void ApplyActions()
    {
        _sendMail.Enabled = _viewModel.SendMailCommand.CanExecute(null);
        var saved = _viewModel.IsSavedContact;
        if (_contactsAction.Configuration is { } configuration)
        {
            configuration.Image = WinoIcons.TemplateImage(saved ? WinoIconGlyph.ContactCard : WinoIconGlyph.PersonAdd, 20);
            _contactsAction.Configuration = configuration;
        }
        WinoAccessibility.Label(_contactsAction, saved ? Translator.PersonHub_OpenInContacts : Translator.PersonHub_AddToContacts);
        _contactsAction.Enabled = saved ? _viewModel.OpenInContactsCommand.CanExecute(null) : _viewModel.AddToContactsCommand.CanExecute(null);
    }

    private void ApplyTab()
    {
        var index = Math.Clamp(_viewModel.SelectedTabIndex, 0, _pages.Length - 1);
        if (_tabs.SelectedSegment != index) _tabs.SelectedSegment = index;
        for (int page = 0; page < _pages.Length; page++) _pages[page].Hidden = page != index;
    }

    private void ApplyLoading()
    {
        if (_viewModel.IsLoading) _loading.StartAnimating();
        else _loading.StopAnimating();
    }

    private void ApplyGathering()
    {
        _gatherRow.Hidden = !_viewModel.IsGathering || string.IsNullOrEmpty(_viewModel.GatherStatusText);
        _gatherText.Text = _viewModel.GatherStatusText;
        _lookOlder.Hidden = !_viewModel.HasMoreToSearch;
        _lookOlder.Enabled = _viewModel.LookInOlderMailCommand.CanExecute(null);
    }

    private void ApplyEmptyStates()
    {
        _contactCard.Hidden = !_viewModel.HasContactLines;
        _upcomingMeetingsSection.Hidden = !_viewModel.HasUpcomingMeetings;
        _pastMeetingsSection.Hidden = !_viewModel.HasPastMeetings;

        _recentMessagesEmpty.Text = _viewModel.MessagesEmptyText;
        _recentMessagesEmpty.Hidden = _viewModel.RecentMessages.Count > 0;
        _messagesEmpty.Text = _viewModel.MessagesEmptyText;
        _messagesEmpty.Hidden = _viewModel.Messages.Count > 0;

        _recentFilesEmpty.Text = _viewModel.FilesEmptyText;
        _recentFilesEmpty.Hidden = _viewModel.RecentFiles.Count > 0;
        _filesEmpty.Text = _viewModel.FilesEmptyText;
        _filesEmpty.Hidden = _viewModel.Files.Count > 0;
    }

    private void ListChanged() => ApplyEmptyStates();

    private void PictureChanged(object? sender, string? address)
    {
        if (_isReleased || !IsViewLoaded) return;
        if (address is null || string.Equals(address, _viewModel.PrimaryAddress, StringComparison.OrdinalIgnoreCase))
            _picture.Image = _pictures.Get(_viewModel.PrimaryAddress);
    }

    private void ViewModelCloseRequested(object? sender, EventArgs args)
    {
        if (_isReleased) return;
        if (PresentingViewController is not null) DismissViewController(true, null);
    }

    // ------------------------------------------------------------ commands

    private async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { _logger.CaptureException(exception, nameof(PersonHubViewController)); }
    }

    // ------------------------------------------------------------ lifetime

    /// <summary>Stops following the ViewModel and detaches it; gathering goes on in the shared service.</summary>
    private void Release()
    {
        if (_isReleased) return;
        _isReleased = true;
        _viewModel.PropertyChanged -= ViewModelPropertyChanged;
        _viewModel.CloseRequested -= ViewModelCloseRequested;
        _pictures.PictureChanged -= PictureChanged;
        foreach (var list in _lists) list.Dispose();
        _lists.Clear();
        _viewModel.Detach();
        _released();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Release();
        base.Dispose(disposing);
    }

    // ------------------------------------------------------------ layout helpers

    private static UIScrollView NewPage() => new()
    {
        TranslatesAutoresizingMaskIntoConstraints = false,
        AlwaysBounceVertical = true,
        KeyboardDismissMode = UIScrollViewKeyboardDismissMode.OnDrag
    };

    private static UIStackView RowStack()
    {
        var stack = WinoLayout.VStack(0);
        stack.Alignment = UIStackViewAlignment.Fill;
        return stack;
    }

    private static UILabel EmptyLabel() => new PaddedLabel
    {
        Font = WinoStyle.Description,
        TextColor = WinoStyle.SecondaryText,
        Lines = 0,
        TextAlignment = UITextAlignment.Center,
        AdjustsFontForContentSizeCategory = true,
        TranslatesAutoresizingMaskIntoConstraints = false
    };

    /// <summary>A grouped card around the rows; <paramref name="empty"/> shows in it while the rows are empty.</summary>
    private static UIView Card(UIStackView rows, UILabel? empty = null)
    {
        var card = new WinoSurfaceView { Fill = WinoStyle.GroupFill, CornerRadius = 12 };
        var content = WinoLayout.VStack(0, rows);
        content.Alignment = UIStackViewAlignment.Fill;
        if (empty is not null) content.AddArrangedSubview(empty);
        WinoLayout.Fill(content, card, 4, 0, 4, 0);
        return card;
    }

    /// <summary>A section title (with an optional trailing link) over its card, built into <paramref name="host"/>.</summary>
    private static UIView Section(UIView host, string title, UIView card, UIButton? accessory)
    {
        host.TranslatesAutoresizingMaskIntoConstraints = false;
        var label = WinoStyle.Label(title, WinoStyle.Scaled(15, UIFontWeight.Semibold), WinoStyle.PrimaryText);
        label.AccessibilityTraits = UIAccessibilityTrait.Header;
        WinoLayout.Priorities(label, UILayoutConstraintAxis.Horizontal, 1, 250);
        var titleRow = accessory is null ? WinoLayout.HStack(8, label) : WinoLayout.HStack(8, label, WinoLayout.Spacer(), accessory);
        WinoLayout.Insets(titleRow, 0, 4, 0, 4);
        var stack = WinoLayout.VStack(6, titleRow, card);
        stack.Alignment = UIStackViewAlignment.Fill;
        WinoLayout.Fill(stack, host);
        return host;
    }

    private static void Fill(UIScrollView page, params UIView[] views)
    {
        var stack = WinoLayout.Insets(WinoLayout.VStack(20, views), 4, 16, 28, 16);
        stack.Alignment = UIStackViewAlignment.Fill;
        page.AddSubview(stack);
        NSLayoutConstraint.ActivateConstraints(
        [
            stack.TopAnchor.ConstraintEqualTo(page.ContentLayoutGuide.TopAnchor),
            stack.BottomAnchor.ConstraintEqualTo(page.ContentLayoutGuide.BottomAnchor),
            stack.LeadingAnchor.ConstraintEqualTo(page.ContentLayoutGuide.LeadingAnchor),
            stack.TrailingAnchor.ConstraintEqualTo(page.ContentLayoutGuide.TrailingAnchor),
            stack.WidthAnchor.ConstraintEqualTo(page.FrameLayoutGuide.WidthAnchor)
        ]);
    }

    private static UIButton IconButton(WinoIconGlyph glyph, double glyphSize, double size, UIColor color)
    {
        var configuration = UIButtonConfiguration.PlainButtonConfiguration;
        configuration.Image = WinoIcons.TemplateImage(glyph, glyphSize);
        configuration.BaseForegroundColor = color;
        configuration.ContentInsets = new NSDirectionalEdgeInsets(0, 0, 0, 0);
        var button = new UIButton { Configuration = configuration, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(button, size, size);
        WinoLayout.Priorities(button, UILayoutConstraintAxis.Horizontal, 1000, 1000);
        return button;
    }

    private static UIButton LinkButton(string title, Action run)
    {
        var configuration = UIButtonConfiguration.PlainButtonConfiguration;
        configuration.AttributedTitle = new NSAttributedString(title, new UIStringAttributes { Font = WinoStyle.Description });
        configuration.BaseForegroundColor = WinoStyle.Accent;
        configuration.ContentInsets = new NSDirectionalEdgeInsets(4, 4, 4, 4);
        var button = new UIButton { Configuration = configuration, TranslatesAutoresizingMaskIntoConstraints = false };
        button.SetContentCompressionResistancePriority(1000, UILayoutConstraintAxis.Horizontal);
        button.PrimaryActionTriggered += (_, _) => run();
        return button;
    }

    /// <summary>The empty text of a card, inset inside it, so hiding the label collapses its row.</summary>
    private sealed class PaddedLabel : UILabel
    {
        private static readonly UIEdgeInsets Padding = new(14, 16, 14, 16);

        public override void DrawText(CoreGraphics.CGRect rect) => base.DrawText(Padding.InsetRect(rect));

        public override CoreGraphics.CGRect TextRectForBounds(CoreGraphics.CGRect bounds, nint numberOfLines)
        {
            var inner = base.TextRectForBounds(Padding.InsetRect(bounds), numberOfLines);
            return new CoreGraphics.CGRect(inner.X - Padding.Left, inner.Y - Padding.Top,
                inner.Width + Padding.Left + Padding.Right, inner.Height + Padding.Top + Padding.Bottom);
        }
    }
}
