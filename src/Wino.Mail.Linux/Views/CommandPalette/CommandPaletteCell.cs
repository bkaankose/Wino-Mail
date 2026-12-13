using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.ViewModels.CommandPalette;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;
using Wino.Presentation.Linux.Lists;

namespace Wino.Mail.Linux.Views.CommandPalette;

/// <summary>
/// One palette row: a group header (with the account's avatar and address for an account), the "Suggested" divider, or
/// an item with its glyph, title, subtitle, unread count, shortcut, switch or choice value, and pin button. The pin
/// button shows on hover, on the selected row and always on a pinned row. Clicks on the row go to the list's activation;
/// the switch only shows the state, so a click on it also runs the row.
/// </summary>
internal sealed class CommandPaletteCell : IWinoCell<CommandPaletteRowViewModel>, IDisposable
{
    private const int GlyphSize = 16;
    private const int IconBoxSize = 22;
    private const int AvatarSize = 20;
    private const int BadgeSize = 12;
    private const int PinSlotWidth = 28;

    private readonly IDispatcher _dispatcher;
    private readonly Action<Exception> _error;
    private readonly Action<CommandPaletteRowViewModel> _togglePin;
    private readonly Action<CommandPaletteRowViewModel, string> _choose;

    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Vertical, 0);

    private readonly Gtk.Box _header = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
    private readonly WinoAccountIcon _headerAvatar = new(AvatarSize);
    private readonly Gtk.Label _headerTitle = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _headerAddress = Gtk.Label.New(string.Empty);

    private readonly Gtk.Box _section = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
    private readonly Gtk.Label _sectionTitle = Gtk.Label.New(string.Empty);

    private readonly Gtk.Box _item = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
    private readonly Gtk.Box _pipe = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    private readonly Gtk.Label _glyph = WinoIcons.Label(string.Empty, GlyphSize);
    private readonly WinoAccountIcon _badge = new(BadgeSize);
    private readonly Gtk.Label _title = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _subtitle = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _unread = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _shortcut = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _value = Gtk.Label.New(string.Empty);
    private readonly Gtk.DropDown _choice = Gtk.DropDown.NewFromStrings([]);
    private readonly Gtk.Switch _switch = Gtk.Switch.New();
    private readonly Gtk.Button _pin = WinoIcons.Button(WinoIconGlyph.Pin, Translator.CommandPalette_Pin, 14);

    private readonly List<IDisposable> _subscriptions = [];
    private CommandPaletteRowViewModel? _row;
    private bool _hovered;
    private bool _applyingChoice;

    public CommandPaletteCell(IDispatcher dispatcher, Action<Exception> error, Action<CommandPaletteRowViewModel> togglePin, Action<CommandPaletteRowViewModel, string> choose)
    {
        _dispatcher = dispatcher;
        _error = error;
        _togglePin = togglePin;
        _choose = choose;

        BuildHeader();
        BuildSection();
        BuildItem();

        _root.Append(_header);
        _root.Append(_section);
        _root.Append(_item);

        var motion = Gtk.EventControllerMotion.New();
        _root.AddController(motion);
        _subscriptions.Add(GtkSignals.Connect<Gtk.EventControllerMotion, Gtk.EventControllerMotion.EnterSignalArgs>(
            h => motion.OnEnter += h, h => motion.OnEnter -= h, (_, _) => SetHovered(true)));
        _subscriptions.Add(GtkSignals.Connect<Gtk.EventControllerMotion>(h => motion.OnLeave += h, h => motion.OnLeave -= h, (_, _) => SetHovered(false)));
        _subscriptions.Add(GtkSignals.OnClicked(_pin, () =>
        {
            if (_row is { } row) _togglePin(row);
        }));
        _subscriptions.Add(GtkSignals.OnNotify(_choice, "selected", ChoiceSelected));
    }

    public Gtk.Widget Root => _root;

    /// <summary>True while the inline choice's list is open; keys then belong to the list.</summary>
    public bool IsChoicePopupOpen
    {
        get
        {
            for (var child = _choice.GetFirstChild(); child is not null; child = child.GetNextSibling())
            {
                if (child is Gtk.Popover popover && popover.GetVisible()) return true;
            }
            return false;
        }
    }

    public void Bind(CommandPaletteRowViewModel row, WinoCellBinding binding)
    {
        _row = row;
        var binder = new GtkBinder<CommandPaletteRowViewModel>(row, binding.Scope, _dispatcher, _error);
        _header.SetVisible(row.IsHeader);
        _section.SetVisible(row.IsSectionHeader);
        _item.SetVisible(row.IsItem);

        if (row.IsHeader)
        {
            _headerTitle.SetText(row.Title);
            _headerAvatar.Account = row.AccountIcon;
            _headerAvatar.Root.SetVisible(row.IsAccountHeader);
            _headerAddress.SetText(row.AccountAddress);
            _headerAddress.SetVisible(row.IsAccountHeader && row.AccountAddress.Length > 0 && row.AccountAddress != row.Title);
            binding.ListItem.SetAccessibleLabel(row.IsAccountHeader ? $"{row.Title}, {row.AccountAddress}" : row.Title);
            return;
        }

        if (row.IsSectionHeader)
        {
            _sectionTitle.SetText(row.Title);
            binding.ListItem.SetAccessibleLabel(row.Title);
            return;
        }

        WinoIcons.SetGlyph(_glyph, WinoIcons.Glyph(row.Glyph));
        _badge.Account = row.AccountIcon;
        _badge.Root.SetVisible(row.HasAccountIcon);
        _subtitle.SetText(row.Subtitle);
        _subtitle.SetVisible(row.HasSubtitle);
        _unread.SetText(row.UnreadCount.ToString(System.Globalization.CultureInfo.CurrentCulture));
        _unread.SetVisible(row.HasUnreadCount);
        _shortcut.SetText(row.ShortcutText);
        _shortcut.SetVisible(row.HasShortcut);
        _switch.SetVisible(row.IsToggle);
        SetClass(_item, CommandPaletteStyle.Disabled, !row.IsEnabled);

        _applyingChoice = true;
        try { _choice.SetModel(Gtk.StringList.New(row.Options.Select(static option => option.Title).ToArray())); }
        finally { _applyingChoice = false; }
        WinoA11y.Label(_choice, row.Title);

        binder.Bind(nameof(CommandPaletteRowViewModel.Title), static r => r.Title, title =>
        {
            _title.SetText(title);
            binding.ListItem.SetAccessibleLabel(row.HasSubtitle ? $"{title}, {row.Subtitle}" : title);
        });
        binder.Bind(nameof(CommandPaletteRowViewModel.IsOn), static r => r.IsOn, on => _switch.SetActive(on));
        binder.Bind(nameof(CommandPaletteRowViewModel.SelectedOption), static r => r.SelectedOption, option =>
        {
            _value.SetText(option?.Title ?? string.Empty);
            var index = option is null ? -1 : row.Options.IndexOf(option);
            _applyingChoice = true;
            try { _choice.SetSelected(index < 0 ? Gtk.Constants.INVALID_LIST_POSITION : (uint)index); }
            finally { _applyingChoice = false; }
        });
        binder.Bind(nameof(CommandPaletteRowViewModel.IsEditingChoice), static r => r.IsEditingChoice, _ => UpdateChoice());
        binder.Bind(nameof(CommandPaletteRowViewModel.IsSelected), static r => r.IsSelected, _ => UpdateSelection());
        binder.Bind(nameof(CommandPaletteRowViewModel.IsPinned), static r => r.IsPinned, _ => UpdatePin());
    }

    public void Unbind()
    {
        _row = null;
        _hovered = false;
        _headerAvatar.Account = null;
        _badge.Account = null;
    }

    /// <summary>Shows the inline list of the row being edited, focuses it and opens it.</summary>
    public void FocusChoice()
    {
        if (_row is not { IsChoice: true }) return;
        UpdateChoice();
        _choice.GrabFocus();
        _choice.Activate();
    }

    /// <summary>Moves the inline choice by <paramref name="delta"/> options; the value applies at once.</summary>
    public void StepChoice(int delta)
    {
        if (_row is not { IsChoice: true } row || row.Options.Count == 0) return;
        var current = _choice.GetSelected();
        var index = current == Gtk.Constants.INVALID_LIST_POSITION ? 0 : Math.Clamp((int)current + delta, 0, row.Options.Count - 1);
        _choice.SetSelected((uint)index);
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        _row = null;
    }

    private void BuildHeader()
    {
        _header.AddCssClass(CommandPaletteStyle.Header);
        _headerAvatar.Root.SetValign(Gtk.Align.Center);
        _headerTitle.AddCssClass("dim-label");
        _headerTitle.SetXalign(0);
        _headerTitle.SetEllipsize(Pango.EllipsizeMode.End);
        _headerAddress.AddCssClass("dim-label");
        _headerAddress.SetXalign(0);
        _headerAddress.SetHexpand(true);
        _headerAddress.SetEllipsize(Pango.EllipsizeMode.End);
        _headerAddress.AddCssClass(CommandPaletteStyle.Address);
        _header.Append(_headerAvatar.Root);
        _header.Append(_headerTitle);
        _header.Append(_headerAddress);
    }

    private void BuildSection()
    {
        _section.AddCssClass(CommandPaletteStyle.Section);
        _sectionTitle.AddCssClass("dim-label");
        _sectionTitle.SetXalign(0);
        var line = Gtk.Separator.New(Gtk.Orientation.Horizontal);
        line.SetHexpand(true);
        line.SetValign(Gtk.Align.Center);
        _section.Append(_sectionTitle);
        _section.Append(line);
    }

    private void BuildItem()
    {
        _item.AddCssClass(CommandPaletteStyle.Item);
        _pipe.AddCssClass(CommandPaletteStyle.Pipe);
        _pipe.SetOpacity(0);

        _glyph.AddCssClass("dim-label");
        _glyph.SetHalign(Gtk.Align.Center);
        _glyph.SetValign(Gtk.Align.Center);
        var icon = Gtk.Overlay.New();
        icon.SetSizeRequest(IconBoxSize, IconBoxSize);
        icon.SetValign(Gtk.Align.Center);
        icon.SetChild(_glyph);
        _badge.Root.AddCssClass(CommandPaletteStyle.Badge);
        _badge.Root.SetHalign(Gtk.Align.End);
        _badge.Root.SetValign(Gtk.Align.End);
        _badge.Root.SetVisible(false);
        icon.AddOverlay(_badge.Root);

        _title.SetXalign(0);
        _title.SetEllipsize(Pango.EllipsizeMode.End);
        _subtitle.SetXalign(0);
        _subtitle.SetEllipsize(Pango.EllipsizeMode.End);
        _subtitle.AddCssClass("caption");
        _subtitle.AddCssClass("dim-label");
        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        text.Append(_title);
        text.Append(_subtitle);

        _unread.AddCssClass("caption");
        _unread.AddCssClass("accent");
        _unread.AddCssClass("numeric");
        _unread.SetValign(Gtk.Align.Center);
        _shortcut.AddCssClass("caption");
        _shortcut.AddCssClass("dim-label");
        _shortcut.SetValign(Gtk.Align.Center);
        _value.AddCssClass("caption");
        _value.AddCssClass(CommandPaletteStyle.Value);
        _value.SetValign(Gtk.Align.Center);
        _value.SetVisible(false);
        _choice.SetValign(Gtk.Align.Center);
        _choice.SetVisible(false);
        _switch.SetValign(Gtk.Align.Center);
        _switch.SetCanTarget(false);
        _switch.SetFocusable(false);
        _switch.AccessibleRole = Gtk.AccessibleRole.Presentation;
        _pin.SetValign(Gtk.Align.Center);
        _pin.SetFocusable(false);
        _pin.SetFocusOnClick(false);
        _pin.SetVisible(false);

        _item.Append(_pipe);
        _item.Append(icon);
        _item.Append(text);
        _item.Append(_unread);
        _item.Append(_shortcut);
        _item.Append(_value);
        _item.Append(_choice);
        _item.Append(_switch);
        // The slot keeps its width while the pin is hidden, so hovering a row does not move its shortcut or value.
        var pinSlot = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        pinSlot.SetSizeRequest(PinSlotWidth, -1);
        pinSlot.SetValign(Gtk.Align.Center);
        _pin.SetHalign(Gtk.Align.Center);
        pinSlot.Append(_pin);
        _item.Append(pinSlot);
    }

    private void ChoiceSelected()
    {
        if (_applyingChoice || _row is not { IsChoice: true, IsEditingChoice: true } row) return;
        var index = _choice.GetSelected();
        if (index >= row.Options.Count) return;
        var option = row.Options[(int)index];
        if (option.Value != row.SelectedOptionValue) _choose(row, option.Value);
    }

    private void SetHovered(bool hovered)
    {
        _hovered = hovered;
        UpdatePin();
    }

    private void UpdateChoice()
    {
        var editing = _row is { IsChoice: true, IsEditingChoice: true };
        _choice.SetVisible(editing);
        _value.SetVisible(_row is { IsChoice: true } && !editing);
    }

    private void UpdateSelection()
    {
        var selected = _row is { IsItem: true, IsSelected: true };
        SetClass(_item, CommandPaletteStyle.Selected, selected);
        _pipe.SetOpacity(selected ? 1 : 0);
        UpdatePin();
    }

    private void UpdatePin()
    {
        if (_row is not { IsItem: true } row)
        {
            _pin.SetVisible(false);
            return;
        }
        _pin.SetVisible(row.CanPin && (row.IsPinned || row.IsSelected || _hovered));
        SetClass(_pin, "accent", row.IsPinned);
        WinoA11y.LabelWithTooltip(_pin, row.PinToolTip);
    }

    private static void SetClass(Gtk.Widget widget, string cssClass, bool on)
    {
        if (on) widget.AddCssClass(cssClass);
        else widget.RemoveCssClass(cssClass);
    }
}
