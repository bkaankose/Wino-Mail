using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Mail.Controls.Core.AccountIcon;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Lays its subviews out as equal tiles that wrap (Windows UniformGridLayout: at least <see cref="MinItemWidth"/> wide,
/// <see cref="ItemHeight"/> tall, stretched to fill the row) and keeps its own height in step with the row count.
/// </summary>
internal sealed class WrappingTileGrid : NSView
{
    private readonly NSLayoutConstraint _height;

    public WrappingTileGrid()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        _height = HeightAnchor.ConstraintEqualTo((nfloat)56);
        _height.Active = true;
    }

    public double MinItemWidth { get; init; } = 240;
    public double ItemHeight { get; init; } = 56;
    public double Spacing { get; init; } = 8;

    public override bool IsFlipped => true;

    public void Add(NSView tile)
    {
        tile.TranslatesAutoresizingMaskIntoConstraints = true;
        AddSubview(tile);
        NeedsLayout = true;
    }

    public void Clear()
    {
        foreach (var view in Subviews) view.RemoveFromSuperview();
        NeedsLayout = true;
    }

    public override void SetFrameSize(CGSize newSize)
    {
        base.SetFrameSize(newSize);
        NeedsLayout = true;
    }

    public override void Layout()
    {
        base.Layout();
        var width = (double)Bounds.Width;
        var tiles = Subviews;
        var columns = Math.Max(1, (int)Math.Floor((width + Spacing) / (MinItemWidth + Spacing)));
        columns = Math.Max(1, Math.Min(columns, Math.Max(1, tiles.Length)));
        var itemWidth = Math.Max(0, (width - (columns - 1) * Spacing) / columns);
        for (var index = 0; index < tiles.Length; index++)
        {
            var column = index % columns;
            var row = index / columns;
            tiles[index].Frame = new CGRect(column * (itemWidth + Spacing), row * (ItemHeight + Spacing), itemWidth, ItemHeight);
        }

        var rows = tiles.Length == 0 ? 1 : (tiles.Length + columns - 1) / columns;
        var height = rows * ItemHeight + (rows - 1) * Spacing;
        if (Math.Abs(_height.Constant - height) > 0.5) _height.Constant = (nfloat)height;
    }
}

/// <summary>
/// One tile of the virtual folder editor's account picker (Windows VirtualFolderAccountChoice): "All accounts" with a
/// generic people glyph, or an account with its avatar, name and address like the account menu row. Toggles on click,
/// Return or Space; selected tiles get the accent stroke and a check mark.
/// </summary>
internal sealed class VirtualFolderAccountTile : NSView
{
    private readonly WinoSurfaceView _surface;
    private readonly WinoIconView _check;
    private readonly WinoSurfaceView? _allBadge;
    private bool _isSelected;
    private bool _pressed;

    public VirtualFolderAccountTile(string name, string? address, IAccountIconInfo? account)
    {
        _surface = new WinoSurfaceView
        {
            Fill = WinoSettingsStyle.CardFill,
            Stroke = WinoSettingsStyle.CardStroke,
            StrokeWidth = 1,
            CornerRadius = WinoStyle.ControlRadius,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Fill(_surface, this);

        NSView leading;
        if (account is null)
        {
            // "All accounts": the People glyph on a tinted circle, the account icon's size.
            _allBadge = new WinoSurfaceView { CornerRadius = 14, TranslatesAutoresizingMaskIntoConstraints = false };
            var glyph = new WinoIconView(WinoIconGlyph.People, 14, WinoStyle.Accent) { Colorful = false };
            WinoLayout.Size(glyph, 14, 14);
            _allBadge.AddSubview(glyph);
            glyph.CenterXAnchor.ConstraintEqualTo(_allBadge.CenterXAnchor).Active = true;
            glyph.CenterYAnchor.ConstraintEqualTo(_allBadge.CenterYAnchor).Active = true;
            leading = _allBadge;
        }
        else
        {
            leading = new WinoAccountIconView(28) { Account = account, TranslatesAutoresizingMaskIntoConstraints = false };
        }
        WinoLayout.Size(leading, 28, 28);

        var title = WinoStyle.Label(name, WinoStyle.Body, WinoStyle.PrimaryText);
        title.LineBreakMode = NSLineBreakMode.TruncatingTail;
        var text = WinoLayout.VStack(0, title);
        text.Alignment = NSLayoutAttribute.Leading;
        if (!string.IsNullOrEmpty(address))
        {
            var addressLabel = WinoStyle.Label(address, WinoStyle.Caption, WinoStyle.SecondaryText);
            addressLabel.LineBreakMode = NSLineBreakMode.TruncatingTail;
            text.AddArrangedSubview(addressLabel);
            addressLabel.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal);
        }
        title.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal);
        text.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal);
        text.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);

        _check = new WinoIconView(WinoIconGlyph.Checkmark, 14, WinoStyle.Accent) { Colorful = false };
        WinoLayout.Size(_check, 14, 14);

        var row = WinoLayout.HStack(10, leading, text, _check);
        row.Alignment = NSLayoutAttribute.CenterY;
        row.Distribution = NSStackViewDistribution.Fill;
        WinoLayout.Fill(row, _surface, 8, 12, 8, 12);

        ToolTip = string.IsNullOrEmpty(address) ? name : address;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.CheckBoxRole;
        AccessibilityLabel = string.IsNullOrEmpty(address) || address == name ? name : $"{name}, {address}";
        Apply();
    }

    public event EventHandler? Activated;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            Apply();
        }
    }

    public override bool AcceptsFirstResponder() => true;
    public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

    public override void MouseDown(NSEvent theEvent)
    {
        _pressed = true;
        AlphaValue = 0.8f;
    }

    public override void MouseUp(NSEvent theEvent)
    {
        if (!_pressed) { base.MouseUp(theEvent); return; }
        _pressed = false;
        AlphaValue = 1;
        if (Bounds.Contains(ConvertPointFromView(theEvent.LocationInWindow, null))) Activated?.Invoke(this, EventArgs.Empty);
    }

    public override void KeyDown(NSEvent theEvent)
    {
        if (theEvent.Characters is "\r" or " ") { Activated?.Invoke(this, EventArgs.Empty); return; }
        base.KeyDown(theEvent);
    }

    public override bool AccessibilityPerformPress()
    {
        Activated?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        Apply();
    }

    private void Apply()
    {
        _surface.Stroke = _isSelected ? WinoStyle.Accent : WinoSettingsStyle.CardStroke;
        _surface.StrokeWidth = _isSelected ? 2 : 1;
        _surface.Fill = _isSelected ? WinoStyle.Accent.ColorWithAlphaComponent(0.08f) : WinoSettingsStyle.CardFill;
        if (_allBadge is not null) _allBadge.Fill = WinoStyle.Accent.ColorWithAlphaComponent(0.16f);
        _check.Hidden = !_isSelected;
        AccessibilityValue = new NSNumber(_isSelected ? 1 : 0);
    }
}
