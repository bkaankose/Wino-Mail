using System.Collections.Specialized;
using System.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Extras;

/// <summary>
/// The daily briefing as open items (Windows BriefingOpenItemsPanel over the shared
/// <see cref="BriefingOpenItemsPanelViewModel"/>): a header with close, the sign-in code card, the To do, Waiting, Good to
/// know and Done categories (a dot marks unseen items, Waiting shows its count), then the selected category's time
/// sections of one-row cards and an Undo bar. A card opens its mail; its typed action and its Done circle are buttons;
/// the context menu adds the copy values. Created once by <see cref="DailyBriefingPresenter"/> and kept.
/// </summary>
internal sealed class BriefingOpenItemsPanel : IDisposable
{
    public const int PanelWidth = 400;

    private readonly BriefingOpenItemsPanelViewModel _viewModel;
    private readonly IDispatcher _dispatcher;
    private readonly IWinoLogger _logger;
    private readonly LinuxSenderPictureProvider _pictures;
    private readonly Func<Action?> _close;
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    private readonly Gtk.Box _codeCard = Gtk.Box.New(Gtk.Orientation.Horizontal, 4);
    private readonly Gtk.Label _codeDetails = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _code = Gtk.Label.New(string.Empty);
    private readonly Category[] _categories;
    private readonly Gtk.Box _list = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    private readonly Gtk.ScrolledWindow _scroll = Gtk.ScrolledWindow.New();
    private readonly Gtk.Label _empty = Gtk.Label.New(string.Empty);
    private readonly Gtk.Revealer _undo = Gtk.Revealer.New();
    private readonly Gtk.Label _undoMessage = Gtk.Label.New(string.Empty);
    private readonly List<IDisposable> _subscriptions = [];
    private readonly List<IDisposable> _rowSubscriptions = [];
    private readonly List<(BriefingOpenItemSectionViewModel Section, NotifyCollectionChangedEventHandler Items, PropertyChangedEventHandler Changed)> _watched = [];
    private readonly List<(string? Address, WinoContactPicture Picture)> _rowPictures = [];
    private readonly List<(BriefingOpenItemViewModel Item, Gtk.ListBoxRow Row)> _rows = [];
    private readonly List<(BriefingOpenItemSectionViewModel Section, Gtk.Button? MarkAll, Gtk.Button? Toggle)> _sectionHeaders = [];
    private readonly PropertyChangedEventHandler _propertyChanged;
    private readonly NotifyCollectionChangedEventHandler _sectionsChanged;
    private readonly EventHandler _closeRequested;
    private readonly EventHandler<string?> _pictureChanged;
    private bool _shown;
    private bool _applying;
    private bool _rebuildPending;
    private bool _disposed;

    public BriefingOpenItemsPanel(BriefingOpenItemsPanelViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger,
        LinuxSenderPictureProvider pictures, Func<Action?> close)
    {
        WinoLiveObjects.Track(this);
        _viewModel = viewModel;
        _dispatcher = dispatcher;
        _logger = logger;
        _pictures = pictures;
        _close = close;
        _root.AddCssClass("wino-briefing-panel");
        _root.SetSizeRequest(PanelWidth, -1);
        WinoA11y.Label(_root, Translator.DailyBriefing_Title);

        _root.Append(Header());
        _root.Append(CodeCard());

        _categories =
        [
            new Category(BriefingLineGroup.ToDo, Translator.BriefingOpenItems_GroupToDo, WinoIconGlyph.TaskList, "todo"),
            new Category(BriefingLineGroup.Waiting, Translator.BriefingOpenItems_GroupWaiting, WinoIconGlyph.Clock, "waiting"),
            new Category(BriefingLineGroup.GoodToKnow, Translator.BriefingOpenItems_GroupGoodToKnow, WinoIconGlyph.Lightbulb, "goodtoknow"),
            new Category(BriefingLineGroup.Done, Translator.BriefingOpenItems_GroupDone, WinoIconGlyph.Checkmark, "done"),
        ];
        var bar = Gtk.Box.New(Gtk.Orientation.Horizontal, 2);
        bar.SetHomogeneous(true);
        bar.SetHalign(Gtk.Align.Center);
        bar.AddCssClass("wino-briefing-categories");
        WinoA11y.Label(bar, Translator.BriefingOpenItems_Categories);
        Gtk.ToggleButton? group = null;
        foreach (var category in _categories)
        {
            if (group is null) group = category.Button;
            else category.Button.SetGroup(group);
            var captured = category;
            _subscriptions.Add(GtkSignals.OnToggled(category.Button, () =>
            {
                if (_applying || !captured.Button.GetActive() || _viewModel.SelectedGroup == captured.Group) return;
                _viewModel.SelectedGroup = captured.Group;
                _scroll.GetVadjustment()?.SetValue(0);
            }));
            bar.Append(category.Button);
        }
        _root.Append(bar);

        _list.AddCssClass("wino-briefing-sections");
        _scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        _scroll.SetVexpand(true);
        _scroll.SetChild(_list);
        _empty.SetWrap(true);
        _empty.SetXalign(0);
        _empty.SetValign(Gtk.Align.Start);
        _empty.AddCssClass("dim-label");
        _empty.AddCssClass("wino-briefing-empty");
        var content = Gtk.Overlay.New();
        content.SetVexpand(true);
        content.SetChild(_scroll);
        content.AddOverlay(_empty);
        _root.Append(content);
        _root.Append(UndoBar());

        _propertyChanged = (_, args) => Ui(() => PropertyChanged(args.PropertyName));
        _sectionsChanged = (_, _) => Ui(ScheduleRebuild);
        _closeRequested = (_, _) => Ui(() => _close()?.Invoke());
        _pictureChanged = (_, address) => Ui(() => RefreshPictures(address));
        _viewModel.PropertyChanged += _propertyChanged;
        _viewModel.Sections.CollectionChanged += _sectionsChanged;
        _viewModel.CloseRequested += _closeRequested;
        _pictures.PictureChanged += _pictureChanged;
        SyncAll();
        Rebuild();
    }

    public Gtk.Widget Root => _root;

    public BriefingOpenItemsPanelViewModel ViewModel => _viewModel;

    public bool IsShown => _shown;

    /// <summary>The shell showed (true) or hid (false) the panel: showing loads and marks the open category seen.</summary>
    public void SetShown(bool shown)
    {
        if (_disposed || shown == _shown) return;
        _shown = shown;
        if (shown) Observe(_viewModel.InitializeAsync());
        else _viewModel.OnClosed();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _viewModel.PropertyChanged -= _propertyChanged;
        _viewModel.Sections.CollectionChanged -= _sectionsChanged;
        _viewModel.CloseRequested -= _closeRequested;
        _pictures.PictureChanged -= _pictureChanged;
        ClearRows();
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        _viewModel.Dispose();
    }

    private Gtk.Widget Header()
    {
        var title = Gtk.Label.New(Translator.DailyBriefing_Title);
        title.AddCssClass("heading");
        title.SetXalign(0);
        title.SetHexpand(true);
        title.SetValign(Gtk.Align.Center);
        var close = WinoIcons.Button(WinoIconGlyph.Dismiss, Translator.DailyBriefing_ClosePane, 14);
        close.SetTooltipText(Translator.DailyBriefing_ClosePane);
        close.SetValign(Gtk.Align.Center);
        _subscriptions.Add(GtkSignals.OnClicked(close, () => _close()?.Invoke()));
        var header = Gtk.Box.New(Gtk.Orientation.Horizontal, 4);
        header.AddCssClass("wino-briefing-header");
        header.Append(title);
        header.Append(close);
        return header;
    }

    private Gtk.Widget CodeCard()
    {
        _codeDetails.SetXalign(0);
        _codeDetails.SetEllipsize(Pango.EllipsizeMode.End);
        _codeDetails.AddCssClass("caption");
        _codeDetails.AddCssClass("dim-label");
        _code.SetXalign(0);
        _code.SetSelectable(true);
        _code.SetDirection(Gtk.TextDirection.Ltr);
        _code.AddCssClass("title-2");
        _code.AddCssClass("wino-briefing-code");
        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        text.Append(_codeDetails);
        text.Append(_code);

        var copy = Gtk.Button.NewWithLabel(Translator.BriefingOpenItems_Copy);
        copy.SetValign(Gtk.Align.Center);
        WinoA11y.Label(copy, Translator.BriefingOpenItems_CopyCode);
        _subscriptions.Add(GtkSignals.OnClicked(copy, () => _viewModel.CopyCodeCommand.Execute(null)));
        var hide = WinoIcons.Button(WinoIconGlyph.Dismiss, Translator.BriefingOpenItems_HideCode, 12);
        hide.SetTooltipText(Translator.BriefingOpenItems_HideCode);
        hide.SetValign(Gtk.Align.Center);
        _subscriptions.Add(GtkSignals.OnClicked(hide, () => _viewModel.DismissCodeCommand.Execute(null)));

        _codeCard.AddCssClass("card");
        _codeCard.AddCssClass("wino-briefing-code-card");
        _codeCard.Append(text);
        _codeCard.Append(copy);
        _codeCard.Append(hide);
        return _codeCard;
    }

    private Gtk.Widget UndoBar()
    {
        _undoMessage.SetXalign(0);
        _undoMessage.SetHexpand(true);
        _undoMessage.SetWrap(true);
        var undo = Gtk.Button.NewWithLabel(Translator.BriefingOpenItems_Undo);
        undo.SetValign(Gtk.Align.Center);
        WinoA11y.Label(undo, Translator.BriefingOpenItems_Undo);
        _subscriptions.Add(GtkSignals.OnClicked(undo, () => _viewModel.UndoCommand.Execute(null)));
        var bar = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        bar.AddCssClass("card");
        bar.AddCssClass("wino-briefing-undo");
        bar.Append(_undoMessage);
        bar.Append(undo);

        // The bar stays while the pointer or the keyboard is on it, so Undo cannot run out under the user.
        var motion = Gtk.EventControllerMotion.New();
        motion.OnEnter += (_, _) => _viewModel.HoldUndo(true);
        motion.OnLeave += (_, _) => _viewModel.HoldUndo(false);
        bar.AddController(motion);
        var focus = Gtk.EventControllerFocus.New();
        focus.OnEnter += (_, _) => _viewModel.HoldUndo(true);
        focus.OnLeave += (_, _) => _viewModel.HoldUndo(false);
        bar.AddController(focus);

        _undo.SetTransitionType(Gtk.RevealerTransitionType.SlideUp);
        _undo.SetChild(bar);
        return _undo;
    }

    private void PropertyChanged(string? name)
    {
        switch (name)
        {
            case nameof(BriefingOpenItemsPanelViewModel.HasCode):
            case nameof(BriefingOpenItemsPanelViewModel.Code):
            case nameof(BriefingOpenItemsPanelViewModel.CodeDetails):
                SyncCode();
                break;
            case nameof(BriefingOpenItemsPanelViewModel.IsUndoVisible):
            case nameof(BriefingOpenItemsPanelViewModel.UndoMessage):
                SyncUndo();
                break;
            case nameof(BriefingOpenItemsPanelViewModel.IsEmpty):
            case nameof(BriefingOpenItemsPanelViewModel.EmptyText):
                SyncEmpty();
                break;
            default:
                SyncCategories();
                break;
        }
    }

    private void SyncAll()
    {
        SyncCode();
        SyncUndo();
        SyncEmpty();
        SyncCategories();
    }

    private void SyncCode()
    {
        var vm = _viewModel;
        _codeCard.SetVisible(vm.HasCode);
        _code.SetText(vm.Code);
        _codeDetails.SetText(vm.CodeDetails);
        _codeDetails.SetVisible(vm.CodeDetails.Length > 0);
        WinoA11y.Label(_code, vm.Code);
    }

    private void SyncUndo()
    {
        _undoMessage.SetText(_viewModel.UndoMessage);
        _undo.SetRevealChild(_viewModel.IsUndoVisible);
    }

    private void SyncEmpty()
    {
        _empty.SetText(_viewModel.EmptyText);
        _empty.SetVisible(_viewModel.IsEmpty);
    }

    private void SyncCategories()
    {
        var vm = _viewModel;
        _applying = true;
        try
        {
            foreach (var category in _categories)
            {
                category.Button.SetActive(vm.SelectedGroup == category.Group);
                switch (category.Group)
                {
                    case BriefingLineGroup.ToDo: category.Apply(vm.ToDoName, vm.HasNewToDo, null, false); break;
                    case BriefingLineGroup.Waiting: category.Apply(vm.WaitingName, false, vm.HasWaitingCount ? vm.WaitingCountText : null, vm.IsWaitingCountNew); break;
                    case BriefingLineGroup.GoodToKnow: category.Apply(vm.GoodToKnowName, vm.HasNewGoodToKnow, null, false); break;
                    default: category.Apply(Translator.BriefingOpenItems_GroupDone, false, null, false); break;
                }
            }
        }
        finally { _applying = false; }
    }

    private void ScheduleRebuild()
    {
        if (_rebuildPending || _disposed) return;
        _rebuildPending = true;
        MainLoop.Post(() =>
        {
            _rebuildPending = false;
            if (!_disposed) Rebuild();
        });
    }

    /// <summary>A category holds a few dozen lines at most, so the list is rebuilt whole when a section changes.</summary>
    private void Rebuild()
    {
        var focusedId = FocusedItem()?.Id;
        ClearRows();
        foreach (var section in _viewModel.Sections.ToList())
        {
            NotifyCollectionChangedEventHandler items = (_, _) => Ui(ScheduleRebuild);
            PropertyChangedEventHandler changed = (_, args) =>
            {
                if (args.PropertyName == nameof(BriefingOpenItemSectionViewModel.IsExpanded)) Ui(ScheduleRebuild);
            };
            section.CollectionChanged += items;
            ((INotifyPropertyChanged)section).PropertyChanged += changed;
            _watched.Add((section, items, changed));

            _list.Append(SectionHeader(section));
            if (section.Count == 0) continue;
            var listBox = Gtk.ListBox.New();
            listBox.SetSelectionMode(Gtk.SelectionMode.None);
            listBox.SetActivateOnSingleClick(true);
            listBox.AddCssClass("wino-briefing-list");
            WinoA11y.Label(listBox, section.HasTitle ? section.Title : Translator.DailyBriefing_Title);
            foreach (var item in section.ToList())
            {
                var row = Row(item);
                listBox.Append(row);
                _rows.Add((item, row));
            }
            _rowSubscriptions.Add(GtkSignals.Connect<Gtk.ListBox, Gtk.ListBox.RowActivatedSignalArgs>(
                h => listBox.OnRowActivated += h, h => listBox.OnRowActivated -= h, (_, args) =>
                {
                    if (ItemOf(args.Row) is { } activated) _viewModel.OpenMailCommand.Execute(activated);
                }));
            var keys = Gtk.EventControllerKey.New();
            keys.OnKeyPressed += (_, args) =>
            {
                if ((args.State & Gdk.ModifierType.ControlMask) == 0 || args.Keyval is not (Gdk.Constants.KEY_d or Gdk.Constants.KEY_D)) return false;
                if (FocusedItem() is not { } focused) return false;
                _viewModel.ToggleDoneCommand.Execute(focused);
                return true;
            };
            listBox.AddController(keys);
            _list.Append(listBox);
        }

        if (focusedId is not null && _rows.Find(r => r.Item.Id == focusedId) is { Row: { } again }) again.GrabFocus();
    }

    private Gtk.Widget SectionHeader(BriefingOpenItemSectionViewModel section)
    {
        var header = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        header.AddCssClass("wino-briefing-section-header");
        header.SetVisible(section.HasTitle);
        Gtk.Button? toggle = null;
        Gtk.Button? markAll = null;
        if (section.IsCollapsible)
        {
            toggle = Gtk.Button.New();
            toggle.AddCssClass("flat");
            toggle.AddCssClass("wino-briefing-section-toggle");
            var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
            var chevron = WinoIcons.Label(section.IsExpanded ? WinoIconGlyph.ChevronDown : WinoIconGlyph.ChevronRight, 10);
            var label = SectionTitle(section);
            content.Append(chevron);
            content.Append(label);
            toggle.SetChild(content);
            toggle.SetHexpand(true);
            toggle.SetHalign(Gtk.Align.Start);
            WinoA11y.Label(toggle, section.Title);
            SetExpanded(toggle, section.IsExpanded);
            _rowSubscriptions.Add(GtkSignals.OnClicked(toggle, () => _viewModel.ToggleSectionCommand.Execute(section)));
            header.Append(toggle);
        }
        else
        {
            var title = SectionTitle(section);
            title.SetHexpand(true);
            title.AccessibleRole = Gtk.AccessibleRole.Heading;
            header.Append(title);
        }

        if (section.CanMarkAllDone)
        {
            markAll = Gtk.Button.New();
            markAll.AddCssClass("flat");
            markAll.AddCssClass("wino-briefing-mark-all");
            markAll.SetChild(WinoIcons.ButtonContent(WinoIconGlyph.CheckmarkCircle, Translator.BriefingOpenItems_MarkAllDone, 12));
            markAll.SetValign(Gtk.Align.Center);
            WinoA11y.Label(markAll, Translator.BriefingOpenItems_MarkAllDone);
            _rowSubscriptions.Add(GtkSignals.OnClicked(markAll, () => _viewModel.MarkSectionDoneCommand.Execute(section)));
            header.Append(markAll);
        }
        _sectionHeaders.Add((section, markAll, toggle));
        return header;
    }

    private static void SetExpanded(Gtk.Widget widget, bool expanded)
    {
        using var value = new GObject.Value(expanded);
        using var values = GObject.Internal.ValueArray2OwnedHandle.Create([value]);
        Gtk.Internal.Accessible.UpdateState(widget.Handle.DangerousGetHandle(), 1, [Gtk.AccessibleState.Expanded], values);
    }

    private static Gtk.Label SectionTitle(BriefingOpenItemSectionViewModel section)
    {
        var title = Gtk.Label.New(section.Title);
        title.SetXalign(0);
        title.SetWrap(true);
        title.AddCssClass("caption-heading");
        title.AddCssClass(section.IsOverdue ? "warning" : "dim-label");
        return title;
    }

    private Gtk.ListBoxRow Row(BriefingOpenItemViewModel item)
    {
        var picture = new WinoContactPicture(28);
        picture.SetIdentity(item.SenderName, item.SenderAddress);
        if (_pictures.IsEnabled) picture.Picture = _pictures.Get(item.SenderAddress);
        picture.Root.SetValign(Gtk.Align.Center);
        _rowPictures.Add((LinuxSenderPictureProvider.Normalize(item.SenderAddress), picture));

        var title = Gtk.Label.New(item.Title);
        title.SetXalign(0);
        title.SetWrap(true);
        title.SetWrapMode(Pango.WrapMode.WordChar);
        title.SetLines(2);
        title.SetEllipsize(Pango.EllipsizeMode.End);
        title.AddCssClass(item.IsDone ? "dim-label" : "wino-briefing-title");

        var meta = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        if (item.HasSender)
        {
            var sender = Gtk.Label.New(item.SenderName);
            sender.SetXalign(0);
            sender.SetEllipsize(Pango.EllipsizeMode.End);
            sender.AddCssClass("caption");
            sender.AddCssClass("dim-label");
            meta.Append(sender);
        }
        if (item.HasSenderAndDate)
        {
            var dot = Gtk.Label.New("·");
            dot.AddCssClass("caption");
            dot.AddCssClass("dim-label");
            dot.SetMarginStart(5);
            dot.SetMarginEnd(5);
            meta.Append(dot);
        }
        if (item.HasDate)
        {
            var date = Gtk.Label.New(item.DateText);
            date.AddCssClass("caption");
            if (item.IsDateOverdue)
            {
                date.AddCssClass("error");
                date.AddCssClass("heading");
            }
            else
            {
                date.AddCssClass("dim-label");
            }
            meta.Append(date);
        }
        meta.SetVisible(item.HasSender || item.HasDate);

        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 1);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        text.Append(title);
        text.Append(meta);

        var card = Gtk.Box.New(Gtk.Orientation.Horizontal, 9);
        card.AddCssClass("wino-briefing-card");
        card.Append(picture.Root);
        card.Append(text);

        if (item.HasAction)
        {
            var action = Gtk.Button.New();
            var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
            var glyph = WinoIcons.Label(item.ActionGlyph, 13);
            glyph.AddCssClass("accent");
            var label = Gtk.Label.New(item.ActionButtonLabel);
            label.SetEllipsize(Pango.EllipsizeMode.End);
            label.SetMaxWidthChars(14);
            content.Append(glyph);
            content.Append(label);
            action.SetChild(content);
            action.AddCssClass("wino-briefing-action");
            action.SetValign(Gtk.Align.Center);
            action.SetTooltipText(item.ActionToolTip);
            WinoA11y.Label(action, item.ActionToolTip);
            _rowSubscriptions.Add(GtkSignals.OnClicked(action, () => _viewModel.ExecuteActionCommand.Execute(item)));
            card.Append(action);
        }

        var done = Gtk.Button.New();
        var check = WinoIcons.Label(WinoIconGlyph.Checkmark, 12);
        done.SetChild(check);
        done.AddCssClass("circular");
        done.AddCssClass("wino-briefing-done");
        if (item.IsDone) done.AddCssClass("wino-briefing-done-checked");
        done.SetValign(Gtk.Align.Center);
        done.SetTooltipText(item.ToggleLabel);
        WinoA11y.Label(done, item.ToggleLabel);
        _rowSubscriptions.Add(GtkSignals.OnClicked(done, () => _viewModel.ToggleDoneCommand.Execute(item)));
        card.Append(done);

        var row = Gtk.ListBoxRow.New();
        row.SetChild(card);
        row.AddCssClass("wino-briefing-row");
        WinoA11y.Label(row, item.AutomationName);
        _rowSubscriptions.Add(ContextMenu.Attach(row, menu =>
        {
            menu.Item(Translator.DailyBriefing_ActionOpen, () => _viewModel.OpenMailCommand.Execute(item), icon: WinoIconGlyph.Open);
            if (item.HasAction) menu.Item(item.ActionToolTip, () => _viewModel.ExecuteActionCommand.Execute(item), icon: new WinoMenuIcon(item.ActionGlyph));
            menu.Item(item.ToggleLabel, () => _viewModel.ToggleDoneCommand.Execute(item), accelerator: "<Control>d", icon: WinoIconGlyph.CheckmarkCircle);
            if (item.Values.Length > 0)
            {
                menu.Separator();
                foreach (var value in item.Values) menu.Item(value.MenuText, () => _viewModel.CopyValueCommand.Execute(value), icon: WinoIconGlyph.Copy);
            }
        }));
        return row;
    }

    private BriefingOpenItemViewModel? ItemOf(Gtk.ListBoxRow? row)
        => row is null ? null : _rows.Find(r => ReferenceEquals(r.Row, row)).Item;

    private BriefingOpenItemViewModel? FocusedItem()
    {
        if (_root.GetRoot() is not Gtk.Window window || window.GetFocus() is not { } focus) return null;
        foreach (var (item, row) in _rows)
        {
            if (ReferenceEquals(focus, row) || focus.IsAncestor(row)) return item;
        }
        return null;
    }

    private void RefreshPictures(string? address)
    {
        if (!_pictures.IsEnabled) return;
        foreach (var (key, picture) in _rowPictures)
        {
            if (address is null || key == address) picture.Picture = _pictures.Get(key);
        }
    }

    private void ClearRows()
    {
        foreach (var (section, items, changed) in _watched)
        {
            section.CollectionChanged -= items;
            ((INotifyPropertyChanged)section).PropertyChanged -= changed;
        }
        _watched.Clear();
        foreach (var subscription in _rowSubscriptions) subscription.Dispose();
        _rowSubscriptions.Clear();
        _rowPictures.Clear();
        _rows.Clear();
        _sectionHeaders.Clear();
        while (_list.GetFirstChild() is { } child) _list.Remove(child);
    }

    private void Ui(Action action) => _ = _dispatcher.ExecuteOnUIThread(() =>
    {
        if (!_disposed) action();
    });

    private async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { _logger.CaptureException(exception, nameof(BriefingOpenItemsPanel)); }
    }

    /// <summary>A category button: its icon on a tinted circle, the unseen dot or the Waiting count, and its name below.</summary>
    private sealed class Category
    {
        private readonly Gtk.Box _dot = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        private readonly Gtk.Label _count = Gtk.Label.New(string.Empty);

        public Category(BriefingLineGroup group, string name, WinoIconGlyph icon, string css)
        {
            Group = group;
            Button = Gtk.ToggleButton.New();
            Button.AddCssClass("flat");
            Button.AddCssClass("wino-briefing-category");
            Button.AddCssClass($"wino-briefing-cat-{css}");
            Button.SetTooltipText(name);

            var glyph = WinoIcons.Label(icon, 17);
            glyph.AddCssClass("wino-briefing-category-glyph");
            glyph.SetHalign(Gtk.Align.Center);
            glyph.SetValign(Gtk.Align.Center);
            var circle = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
            circle.AddCssClass("wino-briefing-circle");
            circle.SetHalign(Gtk.Align.Center);
            circle.Append(glyph);
            glyph.SetHexpand(true);

            _dot.AddCssClass("wino-briefing-dot");
            _dot.SetHalign(Gtk.Align.End);
            _dot.SetValign(Gtk.Align.Start);
            _dot.SetVisible(false);
            _count.AddCssClass("wino-briefing-count");
            _count.SetHalign(Gtk.Align.End);
            _count.SetValign(Gtk.Align.Start);
            _count.SetVisible(false);
            var badge = Gtk.Overlay.New();
            badge.SetHalign(Gtk.Align.Center);
            badge.SetChild(circle);
            badge.AddOverlay(_dot);
            badge.AddOverlay(_count);
            badge.SetMeasureOverlay(_count, false);

            var label = Gtk.Label.New(name);
            label.AddCssClass("caption");
            label.SetJustify(Gtk.Justification.Center);
            label.SetWrap(true);
            label.SetLines(2);
            label.SetEllipsize(Pango.EllipsizeMode.End);
            label.SetMaxWidthChars(10);

            var content = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
            content.Append(badge);
            content.Append(label);
            Button.SetChild(content);
            WinoA11y.Label(Button, name);
        }

        public BriefingLineGroup Group { get; }

        public Gtk.ToggleButton Button { get; }

        public void Apply(string accessibleName, bool hasNew, string? count, bool countIsNew)
        {
            WinoA11y.Rename(Button, accessibleName);
            _dot.SetVisible(hasNew && count is null);
            _count.SetText(count ?? string.Empty);
            _count.SetVisible(count is not null);
            if (countIsNew) _count.AddCssClass("wino-briefing-count-new");
            else _count.RemoveCssClass("wino-briefing-count-new");
        }

        public string Describe() => $"{Group}:active={Button.GetActive()} dot={_dot.GetVisible()} count={(_count.GetVisible() ? _count.GetText() : "-")}{(_count.HasCssClass("wino-briefing-count-new") ? "(new)" : string.Empty)}";
    }

#if DEBUG
    public string Describe()
    {
        var vm = _viewModel;
        var sections = string.Join(" | ", vm.Sections.Select(s => $"{s.Kind}:{s.Count}{(s.IsCollapsible ? (s.IsExpanded ? "(open)" : "(closed)") : string.Empty)}"));
        var rows = string.Join("\n", _rows.Select((r, i) => $"  [{i}] {r.Item.AutomationName} action={(r.Item.HasAction ? r.Item.ActionLabel : "-")} done={r.Item.IsDone}"));
        return $"shown={_shown} group={vm.SelectedGroup} empty={vm.IsEmpty}:'{vm.EmptyText}' code={vm.HasCode}:'{vm.Code}' undo={vm.IsUndoVisible}:'{vm.UndoMessage}'\n"
            + $"categories={string.Join(" ", _categories.Select(static c => c.Describe()))}\nsections={sections}\nrows={_rows.Count}\n{rows}";
    }

    internal void DebugSelect(BriefingLineGroup group) => _categories.First(c => c.Group == group).Button.SetActive(true);

    internal void DebugActivateRow(int index) => _rows[index].Row.Activate();

    internal void DebugDone(int index) => _viewModel.ToggleDoneCommand.Execute(_rows[index].Item);

    internal void DebugAction(int index) => _viewModel.ExecuteActionCommand.Execute(_rows[index].Item);

    internal void DebugMarkAll(int sectionIndex)
    {
        var markAll = _sectionHeaders.Where(static h => h.MarkAll is not null).Select(static h => h.MarkAll).ElementAt(sectionIndex);
        markAll?.Activate();
    }

    internal void DebugToggleOlder() => _sectionHeaders.FirstOrDefault(static h => h.Toggle is not null).Toggle?.Activate();

    internal void DebugUndo() => _viewModel.UndoCommand.Execute(null);

    internal void DebugHoldUndo(bool hold) => _viewModel.HoldUndo(hold);
#endif
}
