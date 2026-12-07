using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;
using Wino.Presentation.Linux.Lists;

namespace Wino.Mail.Linux.Views.PersonHub;

internal enum PersonHubViewMode
{
    /// <summary>The popover of the reader and the other entry points: header, contact lines and actions.</summary>
    Popover,

    /// <summary>Inside a page that shows the person itself (the contact detail): only the tabs, without header, contact lines and actions.</summary>
    Embedded,
}

/// <summary>
/// The person hub (Windows PersonHubPanel) over <see cref="PersonHubViewModel"/>: who the person is, and Overview,
/// Messages and Files in an <see cref="Adw.ViewStack"/> with an inline switcher. Every list follows its collection in
/// place, so a gathering update only touches the rows that changed. The host loads and detaches the ViewModel; this
/// view only renders it.
/// </summary>
internal sealed class PersonHubView : IDisposable
{
    public const int PopoverWidth = 400;
    // The tab area only; with the header the popover stays inside a 460 × 490 tile's reach on most anchors.
    public const int PopoverHeight = 360;
    private const int EmbeddedListHeight = 420;

    private static readonly string[] TabNames = ["overview", "messages", "files"];

    private readonly PersonHubViewModel _hub;
    private readonly IDispatcher _dispatcher;
    private readonly Action<Exception> _error;
    private readonly LinuxSenderPictureProvider _pictures;
    private readonly PersonHubViewMode _mode;
    private readonly BindingScope _scope = new();
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
    private readonly Adw.ViewStack _stack = Adw.ViewStack.New();
    private readonly WinoContactPicture _picture = new(44);
    private readonly ObservableListModel<PersonHubFileRowViewModel> _filesModel;
    private readonly WinoCellFactory<PersonHubFileRow, PersonHubFileRowViewModel> _fileCells;
    private bool _disposed;

    public PersonHubView(PersonHubViewModel hub, IDispatcher dispatcher, LinuxSenderPictureProvider pictures, Action<Exception> error, PersonHubViewMode mode)
    {
        WinoLiveObjects.Track(this);
        _hub = hub;
        _dispatcher = dispatcher;
        _pictures = pictures;
        _error = error;
        _mode = mode;
        var bind = new GtkBinder<PersonHubViewModel>(hub, _scope, dispatcher, error);

        _root.AddCssClass("wino-person-hub");
        if (mode == PersonHubViewMode.Popover)
        {
            _root.SetSizeRequest(PopoverWidth, -1);
            _root.SetMarginTop(12);
            _root.SetMarginBottom(10);
            _root.SetMarginStart(12);
            _root.SetMarginEnd(12);
            _root.Append(BuildHeader(bind));
        }

        _filesModel = _scope.Own(new ObservableListModel<PersonHubFileRowViewModel>(dispatcher, error));
        _fileCells = _scope.Own(new WinoCellFactory<PersonHubFileRow, PersonHubFileRowViewModel>(() => new PersonHubFileRow(hub, dispatcher, error), error));

        _stack.SetVhomogeneous(mode == PersonHubViewMode.Popover);
        _stack.SetEnableTransitions(false);
        _stack.AddTitled(BuildOverview(bind), TabNames[0], Translator.PersonHub_TabOverview);
        _stack.AddTitled(BuildMessages(bind), TabNames[1], Translator.PersonHub_TabMessages);
        _stack.AddTitled(BuildFiles(bind), TabNames[2], Translator.PersonHub_TabFiles);

        var switcher = Adw.InlineViewSwitcher.New();
        switcher.SetStack(_stack);
        switcher.SetDisplayMode(Adw.InlineViewSwitcherDisplayMode.Labels);
        switcher.SetHomogeneous(true);
        _root.Append(switcher);
        _root.Append(_stack);

        bind.Bind(nameof(PersonHubViewModel.SelectedTab), static vm => vm.SelectedTab, tab =>
        {
            var name = TabNames[Math.Clamp((int)tab, 0, TabNames.Length - 1)];
            if (_stack.GetVisibleChildName() != name) _stack.SetVisibleChildName(name);
        });
        _scope.Own(GtkSignals.OnNotify(_stack, "visible-child-name", () =>
        {
            var index = Array.IndexOf(TabNames, _stack.GetVisibleChildName());
            if (index >= 0 && (int)_hub.SelectedTab != index) _hub.SelectedTab = (PersonHubTab)index;
        }));

        EventHandler<string?> pictureChanged = (_, address) =>
        {
            if (!_disposed && (address is null || address == LinuxSenderPictureProvider.Normalize(_hub.PrimaryAddress))) _picture.Picture = _pictures.Get(_hub.PrimaryAddress);
        };
        _pictures.PictureChanged += pictureChanged;
        _scope.Own(new ActionDisposable(() => _pictures.PictureChanged -= pictureChanged));
    }

    public Gtk.Widget Root => _root;

    public PersonHubViewModel ViewModel => _hub;

    /// <summary>Puts the focus on the first tab, as a popover that opened with the keyboard expects.</summary>
    public bool FocusFirst() => !_disposed && _root.ChildFocus(Gtk.DirectionType.TabForward);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _scope.Dispose();
    }

    internal string Describe()
        => $"tab={_stack.GetVisibleChildName()} name=\"{_hub.DisplayName}\" address={_hub.PrimaryAddress} saved={_hub.IsSavedContact} loading={_hub.IsLoading} "
            + $"gathering={_hub.IsGathering} lines={_hub.ContactLines.Count} messages={_hub.Messages.Count} files={_hub.Files.Count} "
            + $"upcoming={_hub.UpcomingMeetings.Count} past={_hub.PastMeetings.Count} more={_hub.HasMoreToSearch} status=\"{_hub.GatherStatusText}\"";

    private Gtk.Widget BuildHeader(GtkBinder<PersonHubViewModel> bind)
    {
        _picture.Root.SetValign(Gtk.Align.Start);
        var name = Gtk.Label.New(string.Empty);
        name.AddCssClass("title-4");
        name.SetXalign(0);
        name.SetSelectable(true);
        name.SetFocusable(false);
        name.SetEllipsize(Pango.EllipsizeMode.End);
        var secondary = PersonHubRows.Caption(string.Empty);
        secondary.SetEllipsize(Pango.EllipsizeMode.End);
        var address = PersonHubRows.Caption(string.Empty);
        address.SetEllipsize(Pango.EllipsizeMode.Middle);
        address.SetSelectable(true);
        address.SetFocusable(false);
        var copy = WinoIcons.Button(WinoIconGlyph.Copy, Translator.PersonHub_CopyValue, 12);
        copy.SetValign(Gtk.Align.Center);
        _scope.Own(GtkSignals.OnClicked(copy, () => _hub.CopyAddressCommand.Execute(null)));
        var addressRow = Gtk.Box.New(Gtk.Orientation.Horizontal, 2);
        addressRow.Append(address);
        addressRow.Append(copy);
        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        text.Append(name);
        text.Append(addressRow);
        text.Append(secondary);

        var sendMail = WinoIcons.Button(WinoIconGlyph.Mail, Translator.ContactAction_SendMail, 14);
        bind.BindCommand(sendMail, _hub.SendMailCommand);
        var openInContacts = WinoIcons.Button(WinoIconGlyph.ContactCard, Translator.PersonHub_OpenInContacts, 14);
        bind.BindCommand(openInContacts, _hub.OpenInContactsCommand);
        var addToContacts = WinoIcons.Button(WinoIconGlyph.PersonAdd, Translator.PersonHub_AddToContacts, 14);
        bind.BindCommand(addToContacts, _hub.AddToContactsCommand);
        bind.Bind(nameof(PersonHubViewModel.IsSavedContact), static vm => vm.IsSavedContact, saved =>
        {
            openInContacts.SetVisible(saved);
            addToContacts.SetVisible(!saved);
        });
        var actions = Gtk.Box.New(Gtk.Orientation.Horizontal, 2);
        actions.SetValign(Gtk.Align.Start);
        actions.Append(sendMail);
        actions.Append(openInContacts);
        actions.Append(addToContacts);

        var identity = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        identity.SetHexpand(true);
        identity.Append(_picture.Root);
        identity.Append(text);
        var header = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        header.Append(identity);
        header.Append(actions);

        bind.BindAny(static vm => (vm.DisplayName, vm.PrimaryAddress), value =>
        {
            var display = string.IsNullOrWhiteSpace(value.DisplayName) ? value.PrimaryAddress : value.DisplayName;
            name.SetText(display ?? string.Empty);
            name.SetTooltipText(display);
            address.SetText(value.PrimaryAddress ?? string.Empty);
            addressRow.SetVisible(!string.IsNullOrEmpty(value.PrimaryAddress));
            WinoA11y.LabelWithTooltip(copy, string.Format(Translator.PersonHub_CopyValue, value.PrimaryAddress ?? string.Empty));
            _picture.SetIdentity(display, value.PrimaryAddress);
            _picture.Picture = _pictures.Get(value.PrimaryAddress);
            WinoA11y.Label(identity, string.IsNullOrEmpty(value.PrimaryAddress) ? display : $"{display}, {value.PrimaryAddress}");
        });
        bind.Bind(nameof(PersonHubViewModel.SecondaryLine), static vm => vm.SecondaryLine, line =>
        {
            secondary.SetText(line ?? string.Empty);
            secondary.SetVisible(!string.IsNullOrWhiteSpace(line));
        });
        return header;
    }

    private Gtk.Widget BuildOverview(GtkBinder<PersonHubViewModel> bind)
    {
        var column = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        column.SetMarginTop(4);
        column.SetMarginBottom(8);
        column.SetMarginEnd(4);

        column.Append(Loading(bind));

        if (_mode == PersonHubViewMode.Popover)
        {
            var lines = _scope.Own(new PersonHubRowList<PersonHubContactLineViewModel>(_hub.ContactLines,
                (line, scope) => PersonHubRows.ContactLine(_hub, line, scope), _dispatcher, _error, 2));
            column.Append(lines.Root);
            bind.BindVisible(lines.Root, nameof(PersonHubViewModel.HasContactLines), static vm => vm.HasContactLines);
        }

        var messagesTitle = PersonHubRows.SectionTitle(Translator.PersonHub_RecentMessages);
        var messages = _scope.Own(new PersonHubRowList<PersonHubMessageRowViewModel>(_hub.RecentMessages,
            (message, scope) => PersonHubRows.Message(_hub, message, scope, _dispatcher, _error, false), _dispatcher, _error));
        var allMessages = SeeAll(Translator.PersonHub_SeeAllMessages, PersonHubTab.Messages);
        var noMessages = Empty(bind, nameof(PersonHubViewModel.MessagesEmptyText), static vm => vm.MessagesEmptyText);
        column.Append(messagesTitle);
        column.Append(messages.Root);
        column.Append(noMessages);
        column.Append(allMessages);
        bind.BindAny(static vm => (vm.HasMessages, vm.IsLoading, vm.Messages.Count), value =>
        {
            messages.Root.SetVisible(value.HasMessages);
            noMessages.SetVisible(!value.HasMessages && !value.IsLoading);
            allMessages.SetVisible(value.Count > 5);
        });

        var filesTitle = PersonHubRows.SectionTitle(Translator.PersonHub_RecentFiles);
        var files = _scope.Own(new PersonHubRowList<PersonHubFileRowViewModel>(_hub.RecentFiles, (file, scope) =>
        {
            var row = new PersonHubFileRow(_hub, _dispatcher, _error);
            row.Bind(file, scope);
            return row.Root;
        }, _dispatcher, _error));
        var allFiles = SeeAll(Translator.PersonHub_SeeAllFiles, PersonHubTab.Files);
        var gathering = PersonHubRows.Caption(string.Empty);
        gathering.SetWrap(true);
        column.Append(filesTitle);
        column.Append(files.Root);
        column.Append(gathering);
        column.Append(allFiles);
        bind.BindAny(static vm => (vm.HasFiles, vm.IsGathering, vm.IsLoading, vm.GatherStatusText, vm.FilesEmptyText, vm.Files.Count), value =>
        {
            files.Root.SetVisible(value.HasFiles);
            gathering.SetText(value.IsGathering ? value.GatherStatusText ?? string.Empty : value.FilesEmptyText ?? string.Empty);
            gathering.SetVisible(!value.IsLoading && (value.IsGathering || !value.HasFiles));
            allFiles.SetVisible(value.Count > 5 || value.IsGathering);
        });

        var upcomingTitle = PersonHubRows.SectionTitle(Translator.PersonHub_MeetingsUpcoming);
        var upcoming = _scope.Own(new PersonHubRowList<PersonHubMeetingRowViewModel>(_hub.UpcomingMeetings,
            (meeting, scope) => PersonHubRows.Meeting(_hub, meeting, scope), _dispatcher, _error));
        column.Append(upcomingTitle);
        column.Append(upcoming.Root);
        bind.BindVisible(upcomingTitle, nameof(PersonHubViewModel.HasUpcomingMeetings), static vm => vm.HasUpcomingMeetings);
        bind.BindVisible(upcoming.Root, nameof(PersonHubViewModel.HasUpcomingMeetings), static vm => vm.HasUpcomingMeetings);

        var pastTitle = PersonHubRows.SectionTitle(Translator.PersonHub_MeetingsPast);
        var past = _scope.Own(new PersonHubRowList<PersonHubMeetingRowViewModel>(_hub.PastMeetings,
            (meeting, scope) => PersonHubRows.Meeting(_hub, meeting, scope), _dispatcher, _error));
        column.Append(pastTitle);
        column.Append(past.Root);
        bind.BindVisible(pastTitle, nameof(PersonHubViewModel.HasPastMeetings), static vm => vm.HasPastMeetings);
        bind.BindVisible(past.Root, nameof(PersonHubViewModel.HasPastMeetings), static vm => vm.HasPastMeetings);

        return Scroll(column, EmbeddedListHeight);
    }

    private Gtk.Widget BuildMessages(GtkBinder<PersonHubViewModel> bind)
    {
        var column = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        column.SetMarginTop(4);
        column.SetMarginBottom(8);
        column.SetMarginEnd(4);
        column.Append(Loading(bind));
        var messages = _scope.Own(new PersonHubRowList<PersonHubMessageRowViewModel>(_hub.Messages,
            (message, scope) => PersonHubRows.Message(_hub, message, scope, _dispatcher, _error, true), _dispatcher, _error));
        var empty = Empty(bind, nameof(PersonHubViewModel.MessagesEmptyText), static vm => vm.MessagesEmptyText);
        column.Append(messages.Root);
        column.Append(empty);
        bind.BindAny(static vm => (vm.HasMessages, vm.IsLoading), value =>
        {
            messages.Root.SetVisible(value.HasMessages);
            empty.SetVisible(!value.HasMessages && !value.IsLoading);
        });
        return Scroll(column, EmbeddedListHeight);
    }

    private Gtk.Widget BuildFiles(GtkBinder<PersonHubViewModel> bind)
    {
        var spinner = Adw.Spinner.New();
        spinner.SetSizeRequest(16, 16);
        var status = PersonHubRows.Caption(string.Empty);
        status.SetWrap(true);
        status.SetHexpand(true);
        var statusRow = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        statusRow.Append(spinner);
        statusRow.Append(status);
        var progress = Gtk.ProgressBar.New();
        WinoA11y.Label(progress, Translator.PersonHub_Gathering);
        var gathering = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        gathering.SetMarginTop(4);
        gathering.SetMarginBottom(4);
        gathering.Append(statusRow);
        gathering.Append(progress);
        bind.BindAny(static vm => (vm.IsGathering, vm.GatherStatusText, vm.PendingCount, vm.ProcessedCount), value =>
        {
            gathering.SetVisible(value.IsGathering);
            status.SetText(value.GatherStatusText ?? string.Empty);
            progress.SetVisible(value.PendingCount > 0);
            progress.SetFraction(value.PendingCount > 0 ? Math.Clamp(value.ProcessedCount / (double)value.PendingCount, 0, 1) : 0);
        });

        _filesModel.Attach(_hub.Files);
        var list = Gtk.ListView.New(Gtk.NoSelection.New(_filesModel.Store), _fileCells.Factory);
        list.SetShowSeparators(false);
        list.SetTabBehavior(Gtk.ListTabBehavior.Cell);
        list.AddCssClass("wino-person-hub-files");
        WinoA11y.Label(list, Translator.PersonHub_TabFiles);
        var scroller = Gtk.ScrolledWindow.New();
        scroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroller.SetChild(list);
        LimitHeight(scroller);

        var empty = Empty(bind, nameof(PersonHubViewModel.FilesEmptyText), static vm => vm.FilesEmptyText);
        var older = Gtk.Button.New();
        older.SetChild(WinoIcons.ButtonContent(WinoIconGlyph.History, Translator.PersonHub_LookInOlderMail, 14));
        older.SetHalign(Gtk.Align.Center);
        older.SetMarginTop(6);
        WinoA11y.Label(older, Translator.PersonHub_LookInOlderMail);
        bind.BindCommand(older, _hub.LookInOlderMailCommand);
        bind.BindVisible(older, nameof(PersonHubViewModel.HasMoreToSearch), static vm => vm.HasMoreToSearch);
        bind.BindAny(static vm => (vm.HasFiles, vm.IsLoading), value =>
        {
            scroller.SetVisible(value.HasFiles);
            empty.SetVisible(!value.HasFiles && !value.IsLoading);
        });

        var column = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
        column.SetMarginTop(4);
        column.SetMarginBottom(8);
        column.Append(Loading(bind));
        column.Append(gathering);
        column.Append(scroller);
        column.Append(empty);
        column.Append(older);
        return column;
    }

    private Gtk.Widget Loading(GtkBinder<PersonHubViewModel> bind)
    {
        var spinner = Adw.Spinner.New();
        spinner.SetSizeRequest(24, 24);
        spinner.SetHalign(Gtk.Align.Center);
        spinner.SetMarginTop(16);
        spinner.SetMarginBottom(16);
        WinoA11y.Label(spinner, Translator.ContactsShellMac_Loading);
        bind.BindVisible(spinner, nameof(PersonHubViewModel.IsLoading), static vm => vm.IsLoading);
        return spinner;
    }

    private static Gtk.Label Empty(GtkBinder<PersonHubViewModel> bind, string property, Func<PersonHubViewModel, string> read)
    {
        var label = PersonHubRows.Caption(string.Empty);
        label.SetWrap(true);
        label.SetMarginTop(4);
        label.SetMarginBottom(4);
        label.SetMarginStart(4);
        bind.BindText(label, property, read);
        return label;
    }

    private Gtk.Button SeeAll(string text, PersonHubTab tab)
    {
        var button = Gtk.Button.NewWithLabel(text);
        button.AddCssClass("flat");
        button.AddCssClass("caption");
        button.SetHalign(Gtk.Align.Start);
        WinoA11y.Label(button, text);
        _scope.Own(GtkSignals.OnClicked(button, () => _hub.SelectTabCommand.Execute(tab)));
        return button;
    }

    private Gtk.Widget Scroll(Gtk.Widget content, int embeddedMaximum)
    {
        var scroller = Gtk.ScrolledWindow.New();
        scroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroller.SetChild(content);
        LimitHeight(scroller, embeddedMaximum);
        return scroller;
    }

    // The popover asks for PopoverHeight but may shrink to what the screen leaves around its anchor: a fixed minimum
    // taller than that space makes the compositor dismiss the popup the moment it opens (rows low in the mail list).
    private void LimitHeight(Gtk.ScrolledWindow scroller, int embeddedMaximum = EmbeddedListHeight)
    {
        scroller.SetPropagateNaturalHeight(true);
        if (_mode == PersonHubViewMode.Popover)
        {
            scroller.SetVexpand(true);
            scroller.SetMinContentHeight(-1);
            scroller.SetMaxContentHeight(PopoverHeight);
        }
        else scroller.SetMaxContentHeight(embeddedMaximum);
    }
}
