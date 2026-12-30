using AppKit;
using CoreGraphics;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels.CommandPalette;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.CommandPalette;

/// <summary>A group title, an account (avatar, name and address) or the "Suggested" divider with its rule.</summary>
internal sealed class PaletteHeaderCell : NSTableCellView
{
    public const string CellIdentifier = "CommandPaletteHeader";
    public const double HeaderHeight = 28;
    public const double AccountHeaderHeight = 32;
    public const double SectionHeight = 30;

    private readonly WinoAccountIconView _avatar = new(20);
    private readonly NSTextField _title = WinoStyle.Label(string.Empty, WinoStyle.CaptionStrong, WinoStyle.SecondaryText);
    private readonly NSTextField _address = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
    private readonly NSBox _rule = new() { BoxType = NSBoxType.NSBoxSeparator, TranslatesAutoresizingMaskIntoConstraints = false };

    public PaletteHeaderCell()
    {
        Identifier = CellIdentifier;
        _title.SetContentCompressionResistancePriority(750, NSLayoutConstraintOrientation.Horizontal);
        _title.SetContentHuggingPriorityForOrientation(751, NSLayoutConstraintOrientation.Horizontal);
        _address.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        _rule.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        _rule.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal);

        var row = WinoLayout.HStack(8, _avatar, _title, _address, _rule);
        row.DetachesHiddenViews = true;
        row.Alignment = NSLayoutAttribute.CenterY;
        AddSubview(row);
        NSLayoutConstraint.ActivateConstraints(
        [
            row.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, 16),
            row.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, -16),
            row.BottomAnchor.ConstraintEqualTo(BottomAnchor, -4)
        ]);
    }

    public void Configure(CommandPaletteRowViewModel row)
    {
        _title.StringValue = row.Title;
        _avatar.Hidden = !row.IsAccountHeader;
        _avatar.Account = row.IsAccountHeader ? row.AccountIcon : null;
        _title.TextColor = row.IsAccountHeader ? WinoStyle.PrimaryText : WinoStyle.SecondaryText;
        _address.StringValue = row.AccountAddress;
        _address.Hidden = !row.IsAccountHeader || string.IsNullOrEmpty(row.AccountAddress);
        _rule.Hidden = !row.IsSectionHeader;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.StaticTextRole;
        WinoAccessibility.Label(this, _address.Hidden ? row.Title : $"{row.Title}, {row.AccountAddress}");
    }
}

/// <summary>
/// An item: its glyph (with the account's small avatar on folders in Pinned and Recent), title and subtitle, then
/// the unread count, the shortcut, the switch of a toggle, the value of a choice (an inline list while it is being
/// edited) and the pin button, which shows on hover, on the selected row and always on a pinned row.
/// </summary>
internal sealed partial class PaletteItemCell : NSTableCellView
{
    public const string CellIdentifier = "CommandPaletteItem";
    public const double Height = 40;

    private readonly CommandPaletteViewController _owner;
    private readonly NSView _content;
    private readonly WinoIconView _glyph = new(WinoIconGlyph.None, 16, WinoStyle.SecondaryText);
    private readonly WinoAccountIconView _badge = new(13);
    private readonly NSTextField _title = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.PrimaryText);
    private readonly NSTextField _subtitle = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
    private readonly NSTextField _unread = WinoStyle.Label(string.Empty, WinoStyle.CaptionStrong, WinoStyle.Accent);
    private readonly NSTextField _shortcut = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
    private readonly WinoSurfaceView _value = new() { Stroke = WinoStyle.GroupStroke, StrokeWidth = 1, CornerRadius = 4, TranslatesAutoresizingMaskIntoConstraints = false };
    private readonly NSTextField _valueLabel = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
    private readonly NSPopUpButton _choices = new(new CGRect(0, 0, 180, 22), false) { ControlSize = NSControlSize.Small, TranslatesAutoresizingMaskIntoConstraints = false, RefusesFirstResponder = true };
    private readonly WinoSwitch _switch = new() { ControlSize = NSControlSize.Small, TranslatesAutoresizingMaskIntoConstraints = false, RefusesFirstResponder = true };
    private readonly NSButton _pin;
    private CommandPaletteRowViewModel? _row;
    private string[] _choiceTitles = [];
    private bool _isHovered;

    public PaletteItemCell(CommandPaletteViewController owner)
    {
        _owner = owner;
        Identifier = CellIdentifier;

        var glyphBox = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(glyphBox, 22, 22);
        glyphBox.AddSubview(_glyph);
        glyphBox.AddSubview(_badge);
        NSLayoutConstraint.ActivateConstraints(
        [
            _glyph.CenterXAnchor.ConstraintEqualTo(glyphBox.CenterXAnchor),
            _glyph.CenterYAnchor.ConstraintEqualTo(glyphBox.CenterYAnchor),
            _badge.TrailingAnchor.ConstraintEqualTo(glyphBox.TrailingAnchor, 5),
            _badge.BottomAnchor.ConstraintEqualTo(glyphBox.BottomAnchor, 4)
        ]);

        foreach (var label in new[] { _title, _subtitle })
            label.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        var text = WinoLayout.VStack(1, _title, _subtitle);
        text.Alignment = NSLayoutAttribute.Leading;
        text.DetachesHiddenViews = true;
        text.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        text.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);

        WinoLayout.Fill(_valueLabel, _value, 2, 8, 2, 8);
        _choices.Activated += ChoiceActivated;
        _switch.Activated += SwitchActivated;

        _pin = new NSButton
        {
            Bordered = false,
            ImagePosition = NSCellImagePosition.ImageOnly,
            RefusesFirstResponder = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        _pin.Activated += PinActivated;
        var pinSlot = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(pinSlot, 24, 24);
        WinoLayout.Fill(_pin, pinSlot);

        foreach (var view in new NSView[] { _unread, _shortcut, _value, _choices, _switch, pinSlot })
        {
            view.SetContentCompressionResistancePriority(750, NSLayoutConstraintOrientation.Horizontal);
            view.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
        }

        var row = WinoLayout.HStack(10, glyphBox, text, WinoLayout.Spacer(), _unread, _shortcut, _value, _choices, _switch, pinSlot);
        row.DetachesHiddenViews = true;
        row.Alignment = NSLayoutAttribute.CenterY;
        _content = row;
        AddSubview(row);
        NSLayoutConstraint.ActivateConstraints(
        [
            row.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, 18),
            row.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, -10),
            row.CenterYAnchor.ConstraintEqualTo(CenterYAnchor)
        ]);
    }

    public bool IsHovered
    {
        get => _isHovered;
        set
        {
            if (_isHovered == value) return;
            _isHovered = value;
            UpdatePin();
        }
    }

    public void Configure(CommandPaletteRowViewModel row)
    {
        _row = row;
        _isHovered = false;
        Refresh();
    }

    public void Refresh()
    {
        if (_row is not { } row) return;

        _glyph.Icon = row.Glyph;
        _badge.Hidden = !row.HasAccountIcon;
        _badge.Account = row.AccountIcon;
        _title.StringValue = row.Title;
        _subtitle.StringValue = row.Subtitle;
        _subtitle.Hidden = !row.HasSubtitle;
        _unread.StringValue = row.HasUnreadCount ? row.UnreadCount.ToString() : string.Empty;
        _unread.Hidden = !row.HasUnreadCount;
        _shortcut.StringValue = row.ShortcutText;
        _shortcut.Hidden = !row.HasShortcut;

        _switch.Hidden = !row.IsToggle;
        _switch.State = row.IsOn ? 1 : 0;
        _switch.Enabled = row.IsEnabled;
        WinoAccessibility.Label(_switch, row.Title);

        var editing = row.IsChoice && row.IsEditingChoice;
        _value.Hidden = !row.IsChoice || editing || string.IsNullOrEmpty(row.SelectedOptionTitle);
        _valueLabel.StringValue = row.SelectedOptionTitle;
        _choices.Hidden = !editing;
        if (editing) FillChoices(row);

        _content.AlphaValue = row.IsEnabled ? 1 : (nfloat)0.5;
        UpdatePin();

        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.StaticTextRole;
        WinoAccessibility.Label(this, AccessibilityText(row));
        ToolTip = row.IsEnabled ? null : row.DisabledReason;
    }

    public NSMenu? ChoiceMenu => _choices.Menu;

    /// <summary>Opens the inline list's menu; picking a value applies it at once.</summary>
    public void OpenChoiceMenu()
    {
        if (_row is not { IsEditingChoice: true } || _choices.Hidden || Window is null) return;
        _choices.PerformClick(_choices);
    }

    private void FillChoices(CommandPaletteRowViewModel row)
    {
        var titles = row.Options.Select(option => option.Title).ToArray();
        if (!_choiceTitles.SequenceEqual(titles))
        {
            _choices.RemoveAllItems();
            _choices.AddItems(titles);
            _choiceTitles = titles;
        }

        var index = row.SelectedOption is { } selected ? row.Options.FindIndex(option => option.Value == selected.Value) : -1;
        if (index >= 0 && _choices.IndexOfSelectedItem != index) _choices.SelectItem(index);
        WinoAccessibility.Label(_choices, row.Title);
    }

    private void UpdatePin()
    {
        if (_row is not { } row) return;
        _pin.Hidden = !row.CanPin || !(row.IsPinned || row.IsSelected || _isHovered);
        _pin.Image = WinoIcons.Image(WinoIconGlyph.Pin, 14, row.IsPinned ? WinoStyle.Accent : WinoStyle.SecondaryText, row.PinToolTip);
        _pin.ContentTintColor = row.IsPinned ? WinoStyle.Accent : WinoStyle.SecondaryText;
        _pin.ToolTip = row.PinToolTip;
        WinoAccessibility.Label(_pin, row.PinToolTip);
    }

    private void ChoiceActivated(object? sender, EventArgs e)
    {
        if (_row is not { IsEditingChoice: true } row) return;
        var index = (int)_choices.IndexOfSelectedItem;
        if (index < 0 || index >= row.Options.Count) return;
        _owner.ApplyChoice(row, row.Options[index].Value);
    }

    private void SwitchActivated(object? sender, EventArgs e)
    {
        if (_row is not { } row) return;
        _switch.State = row.IsOn ? 1 : 0;
        _owner.Activate(row);
    }

    private void PinActivated(object? sender, EventArgs e)
    {
        if (_row is { } row) _owner.TogglePin(row);
    }

    private static string AccessibilityText(CommandPaletteRowViewModel row)
    {
        var parts = new List<string> { row.Title };
        if (row.HasSubtitle) parts.Add(row.Subtitle);
        if (row.IsChoice && row.SelectedOptionTitle.Length > 0) parts.Add(row.SelectedOptionTitle);
        if (row.HasUnreadCount) parts.Add(row.UnreadCount.ToString());
        if (row.HasShortcut) parts.Add(row.ShortcutText);
        if (row.IsPinned) parts.Add(row.PinToolTip);
        if (!row.IsEnabled && row.DisabledReason.Length > 0) parts.Add(row.DisabledReason);
        return string.Join(", ", parts);
    }
}
