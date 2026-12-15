using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.CommandPalette;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;
using Wino.Presentation.Linux.Lists;

namespace Wino.Mail.Linux.Views.CommandPalette;

/// <summary>
/// The palette's content (Windows CommandPaletteView, macOS CommandPaletteViewController): a search entry that keeps the
/// focus, the rows of <see cref="CommandPaletteViewModel.Rows"/> below it (headers cannot be activated) and the footer.
/// Keys of the entry go to <see cref="CommandPaletteViewModel.HandleKey"/>; the row selection is the ViewModel's, drawn by
/// the cells, so the list never takes the focus. Lives as long as its host.
/// </summary>
internal sealed class CommandPaletteView : IDisposable
{
    private const int PaletteWidth = 620;
    private const int MaximumListHeight = 440;

    private readonly CommandPaletteViewModel _viewModel;
    private readonly ICommandPaletteService _service;
    private readonly IMessenger _messenger;
    private readonly BindingScope _scope = new();
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    private readonly Gtk.SearchEntry _entry = Gtk.SearchEntry.New();
    private readonly Gtk.Label _scopeChip = Gtk.Label.New(string.Empty);
    private readonly ObservableListModel<CommandPaletteRowViewModel> _model;
    private readonly WinoCellFactory<CommandPaletteCell, CommandPaletteRowViewModel> _cells;
    private readonly Gtk.NoSelection _selection;
    private readonly Gtk.ListView _list;
    private readonly Gtk.ScrolledWindow _scroller = Gtk.ScrolledWindow.New();
    private readonly Gtk.Label _empty = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _footer = Gtk.Label.New(string.Empty);
    private CommandPaletteRowViewModel? _editingRow;
    private bool _disposed;

    public CommandPaletteView(CommandPaletteViewModel viewModel, ICommandPaletteService service, IMessenger messenger, IDispatcher dispatcher)
    {
        _viewModel = viewModel;
        _service = service;
        _messenger = messenger;
        CommandPaletteStyle.Ensure();
        static void Error(Exception exception) => Serilog.Log.Error(exception, "The command palette view failed.");

        _root.AddCssClass(CommandPaletteStyle.Card);
        _root.SetSizeRequest(PaletteWidth, -1);
        _root.SetOverflow(Gtk.Overflow.Hidden);

        var search = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        search.AddCssClass(CommandPaletteStyle.Search);
        _entry.SetHexpand(true);
        _entry.SetPlaceholderText(viewModel.Placeholder);
        WinoA11y.Label(_entry, Translator.CommandPalette_Title);
        _scopeChip.AddCssClass(CommandPaletteStyle.Chip);
        _scopeChip.SetValign(Gtk.Align.Center);
        search.Append(_entry);
        search.Append(_scopeChip);

        _model = new ObservableListModel<CommandPaletteRowViewModel>(dispatcher, Error);
        _selection = Gtk.NoSelection.New(_model.Store);
        _cells = new WinoCellFactory<CommandPaletteCell, CommandPaletteRowViewModel>(
            () => new CommandPaletteCell(dispatcher, Error, row => _ = TogglePinAsync(row), (row, value) => _ = ApplyChoiceAsync(row, value)), Error)
        {
            IsSelectable = static row => row.IsItem,
            Setup = static (_, item) => item.SetFocusable(false),
            Teardown = static cell => cell.Dispose(),
        };
        _list = Gtk.ListView.New(_selection, _cells.Factory);
        _list.SetSingleClickActivate(true);
        _list.SetShowSeparators(false);
        _list.SetFocusable(false);
        _list.AddCssClass(CommandPaletteStyle.List);
        WinoA11y.Label(_list, Translator.CommandPalette_ResultsName);
        var list = _list;
        _scope.Own(GtkSignals.Connect<Gtk.ListView, Gtk.ListView.ActivateSignalArgs>(
            h => list.OnActivate += h, h => list.OnActivate -= h, (_, args) => Activate(args.Position)));

        _scroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        _scroller.SetPropagateNaturalHeight(true);
        _scroller.SetMaxContentHeight(MaximumListHeight);
        _scroller.SetChild(_list);

        _empty.AddCssClass(CommandPaletteStyle.Empty);
        _empty.AddCssClass("dim-label");
        _empty.SetXalign(0);
        _empty.SetWrap(true);

        _footer.AddCssClass(CommandPaletteStyle.Footer);
        _footer.AddCssClass("dim-label");
        _footer.SetXalign(0);
        _footer.SetWrap(true);
        _footer.SetMaxWidthChars(1);

        _root.Append(search);
        _root.Append(_scroller);
        _root.Append(_empty);
        _root.Append(_footer);

        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        _root.AddController(keys);
        _scope.Own(GtkSignals.Connect<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
            h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h, (_, args) => KeyPressed(args.Keyval, args.Keycode, args.State)));

        var binder = new GtkBinder<CommandPaletteViewModel>(viewModel, _scope, dispatcher, Error);
        binder.BindText(_entry, nameof(CommandPaletteViewModel.Query), static vm => vm.Query, static (vm, text) => vm.Query = text);
        binder.BindText(_scopeChip, nameof(CommandPaletteViewModel.ScopeLabel), static vm => vm.ScopeLabel);
        binder.BindVisible(_scopeChip, nameof(CommandPaletteViewModel.HasScope), static vm => vm.HasScope);
        binder.BindText(_empty, nameof(CommandPaletteViewModel.EmptyText), static vm => vm.EmptyText);
        binder.Bind(nameof(CommandPaletteViewModel.IsEmpty), static vm => vm.IsEmpty, isEmpty =>
        {
            _empty.SetVisible(isEmpty);
            _scroller.SetVisible(!isEmpty);
        });
        binder.BindText(_footer, nameof(CommandPaletteViewModel.FooterText), static vm => vm.FooterText);
        binder.BindCssClass(_footer, "warning", nameof(CommandPaletteViewModel.HasFooterWarning), static vm => vm.HasFooterWarning);
        binder.Bind(nameof(CommandPaletteViewModel.HasFooterWarning), static vm => vm.HasFooterWarning, isWarning =>
        {
            _footer.SetWrap(isWarning);
            _footer.SetEllipsize(isWarning ? Pango.EllipsizeMode.None : Pango.EllipsizeMode.End);
        });
        binder.Bind(nameof(CommandPaletteViewModel.Selected), static vm => vm.Selected, _ => ScrollToSelected());
        binder.Bind(nameof(CommandPaletteViewModel.IsEditingChoice), static vm => vm.IsEditingChoice, editing =>
        {
            if (!editing) _editingRow = null;
        });

        _model.Changed += ModelChanged;
        _model.Attach(viewModel.Rows);
        viewModel.ChoiceEditRequested += ChoiceEditRequested;
        viewModel.FocusSearchRequested += FocusSearchRequested;
        _scope.Own(new ActionDisposable(() =>
        {
            viewModel.ChoiceEditRequested -= ChoiceEditRequested;
            viewModel.FocusSearchRequested -= FocusSearchRequested;
        }));
    }

    public Gtk.Widget Root => _root;

    internal ObservableListModel<CommandPaletteRowViewModel> Model => _model;

    internal CommandPaletteCell? CellOf(CommandPaletteRowViewModel row) => _cells.CellOf(row);

    /// <summary>Called after the window is shown: the entry takes the focus and the list starts at the top.</summary>
    public void Shown()
    {
        _model.Flush();
        FocusSearch();
        if (_model.Count > 0) ListViews.ScrollTo(_list, 0);
    }

    /// <summary>The click path of a row, also used by Debug actions.</summary>
    internal void Activate(uint position)
    {
        if (position >= _model.Count) return;
        var row = _model[(int)position];
        if (row.IsItem) _ = ActivateAsync(row);
    }

    /// <summary>The key path of the palette; Debug actions send keys through it.</summary>
    internal bool KeyPressed(uint keyval, uint keycode, Gdk.ModifierType state)
    {
        var modifiers = ShortcutKeys.Modifiers(state);
        var stored = ShortcutKeys.KeyName(ShortcutKeys.LayoutIndependent(_root.GetDisplay(), keyval, keycode));
        if (stored is not null && modifiers != ModifierKeys.None && _service.IsPaletteGesture(stored, modifiers))
        {
            _messenger.Send(new CommandPaletteToggleRequested());
            return true;
        }

        var name = Gdk.Functions.KeyvalName(keyval);
        if (_viewModel.IsEditingChoice) return ChoiceKeyPressed(name, modifiers);
        if (Map(name, stored, modifiers) is not { } key || !_viewModel.HandleKey(key)) return false;
        if (!_viewModel.IsEditingChoice) KeepSearchFocus();
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _model.Changed -= ModelChanged;
        _scope.Dispose();
        _list.SetModel(null);
        _list.SetFactory(null);
        _cells.Dispose();
        _model.Dispose();
    }

    private bool ChoiceKeyPressed(string? name, ModifierKeys modifiers)
    {
        var cell = _editingRow is { } row ? _cells.CellOf(row) : null;
        if (cell?.IsChoicePopupOpen == true || modifiers != ModifierKeys.None) return false;
        switch (name)
        {
            case "Escape":
                return _viewModel.HandleKey(CommandPaletteKey.Escape);
            case "Return" or "KP_Enter" or "ISO_Enter":
                return _viewModel.HandleKey(CommandPaletteKey.Enter);
            case "Up" or "KP_Up":
                cell?.StepChoice(-1);
                return true;
            case "Down" or "KP_Down":
                cell?.StepChoice(1);
                return true;
            default:
                return false;
        }
    }

    private static CommandPaletteKey? Map(string? name, string? stored, ModifierKeys modifiers)
    {
        if (modifiers == ModifierKeys.Control && stored == "P") return CommandPaletteKey.TogglePin;
        if (modifiers == ModifierKeys.Alt)
        {
            return name switch
            {
                "Up" or "KP_Up" => CommandPaletteKey.MovePinUp,
                "Down" or "KP_Down" => CommandPaletteKey.MovePinDown,
                _ => null
            };
        }
        if (modifiers != ModifierKeys.None) return null;
        return name switch
        {
            "Up" or "KP_Up" => CommandPaletteKey.Up,
            "Down" or "KP_Down" => CommandPaletteKey.Down,
            "Page_Up" or "KP_Page_Up" => CommandPaletteKey.PageUp,
            "Page_Down" or "KP_Page_Down" => CommandPaletteKey.PageDown,
            "Return" or "KP_Enter" or "ISO_Enter" => CommandPaletteKey.Enter,
            "Escape" => CommandPaletteKey.Escape,
            "Tab" => CommandPaletteKey.Tab,
            _ => null
        };
    }

    private async Task ActivateAsync(CommandPaletteRowViewModel row)
    {
        try { await _viewModel.ActivateAsync(row); }
        catch (Exception exception) { Serilog.Log.Error(exception, "A command palette row failed to run."); }
        if (!_disposed && !_viewModel.IsEditingChoice) KeepSearchFocus();
    }

    private async Task TogglePinAsync(CommandPaletteRowViewModel row)
    {
        try { await _viewModel.TogglePinAsync(row); }
        catch (Exception exception) { Serilog.Log.Error(exception, "A command palette pin failed."); }
        if (!_disposed && !_viewModel.IsEditingChoice) KeepSearchFocus();
    }

    private async Task ApplyChoiceAsync(CommandPaletteRowViewModel row, string value)
    {
        try { await _viewModel.ApplyChoiceAsync(row, value); }
        catch (Exception exception) { Serilog.Log.Error(exception, "A command palette choice failed."); }
    }

    private void ChoiceEditRequested(object? sender, CommandPaletteRowViewModel row)
    {
        _editingRow = row;
        _model.Flush();
        GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
        {
            if (!_disposed && ReferenceEquals(_editingRow, row)) _cells.CellOf(row)?.FocusChoice();
            return false;
        });
    }

    private void FocusSearchRequested(object? sender, EventArgs args) => FocusSearch();

    private void KeepSearchFocus()
    {
        if (_root.GetRoot() is Gtk.Window window && window.GetFocus() is { } focus && (ReferenceEquals(focus, _entry) || focus.IsAncestor(_entry))) return;
        FocusSearch();
    }

    private void FocusSearch()
    {
        if (_disposed) return;
        _entry.GrabFocus();
        _entry.SetPosition(-1);
    }

    private void ModelChanged(ListChange change) => ScrollToSelected();

    private void ScrollToSelected()
    {
        if (_disposed || _viewModel.Selected is not { } selected) return;
        var index = _model.IndexOf(selected);
        if (index < 0) return;
        // The first item keeps the headers above it in view.
        var first = true;
        for (var position = 0; position < index && first; position++) first = !_model[position].IsItem;
        ListViews.ScrollTo(_list, first ? 0u : (uint)index);
    }
}
