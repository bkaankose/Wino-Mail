using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Mail.Controls.AppKit.Calendar;
using Wino.Mail.Controls.AppKit.Extras;
using Wino.Presentation.AppKit;

namespace Wino.Mail.Controls.AppKit.Common;

/// <summary>
/// A small capsule toggle for one offered detail, such as a date read from typed text. Off it is an accent outline;
/// on it is filled with the accent and shows a checkmark, so the state does not rely on colour alone.
/// </summary>
public sealed class WinoPill : WinoPressableView
{
    public const double Height = 24;
    private const double SidePadding = 10;
    private const double CheckSpacing = 4;

    private static readonly NSFont TextFont = NSFont.SystemFontOfSize(12);

    private readonly NSTextField _label;
    private readonly NSImageView _check;
    private bool _isOn;
    private bool _hovered;

    public WinoPill(string text, string? description)
    {
        TranslatesAutoresizingMaskIntoConstraints = true;
        CornerRadius = Height / 2;
        _label = WinoStyle.Label(text, TextFont);
        _label.TranslatesAutoresizingMaskIntoConstraints = true;
        _label.UsesSingleLineMode = true;
        _label.Cell.Wraps = false;
        _check = new NSImageView { Image = WinoStyle.Symbol("checkmark", null, 9, NSFontWeight.Bold), Hidden = true };
        _label.AccessibilityElement = false;
        _check.AccessibilityElement = false;
        AddSubview(_check);
        AddSubview(_label);

        AccessibilityRole = NSAccessibilityRoles.CheckBoxRole;
        AccessibilitySubrole = NSAccessibilitySubroles.ToggleSubrole;
        AccessibilityLabel = description ?? text;
        ToolTip = description ?? text;

        AddTrackingArea(new NSTrackingArea(CGRect.Empty, NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.ActiveInKeyWindow | NSTrackingAreaOptions.InVisibleRect, this, null));
        WinoStyle.AccentWatchers.Add(this, static view => view.Refresh());
        Refresh();
    }

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value) return;
            _isOn = value;
            Refresh();
            NeedsLayout = true;
            if (Superview is { } bar) bar.NeedsLayout = true;
        }
    }

    public CGSize PreferredSize
    {
        get
        {
            var width = SidePadding * 2 + Math.Ceiling(LabelSize.Width);
            if (_isOn) width += CheckWidth + CheckSpacing;
            return new CGSize(width, Height);
        }
    }

    // A wrapping label's intrinsic width follows its last frame; the cell size is the whole text's.
    private CGSize LabelSize => _label.Cell.CellSize;

    private double CheckWidth => _check.Image?.Size.Width ?? 0;

    public override void Layout()
    {
        base.Layout();
        var x = SidePadding;
        if (_isOn)
        {
            var size = _check.Image?.Size ?? CGSize.Empty;
            _check.Frame = new CGRect(x, Math.Round((Bounds.Height - size.Height) / 2), size.Width, size.Height);
            x += size.Width + CheckSpacing;
        }
        var labelSize = LabelSize;
        var labelWidth = Math.Max(0, Math.Min(Math.Ceiling(labelSize.Width), Bounds.Width - x - SidePadding));
        _label.Frame = new CGRect(x, Math.Round((Bounds.Height - labelSize.Height) / 2), labelWidth, labelSize.Height);
    }

    public override void MouseEntered(NSEvent theEvent) { _hovered = true; Refresh(); }
    public override void MouseExited(NSEvent theEvent) { _hovered = false; Refresh(); }

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        Refresh();
    }

    // The border has the fill's colour when on, so the rounded ends show no seam between fill and border.
    private void Refresh()
    {
        var accent = WinoStyle.Accent;
        Stroke = accent;
        if (_isOn)
        {
            Fill = accent;
            NSColor text = NSColor.White;
            EffectiveAppearance.PerformAsCurrentDrawingAppearance(() => text = WinoCalendarItemView.ReadableTextColor(accent));
            _label.TextColor = text;
            _check.ContentTintColor = text;
        }
        else
        {
            Fill = _hovered && Enabled ? accent.ColorWithAlphaComponent((nfloat)0.1) : null;
            _label.TextColor = accent;
        }
        _check.Hidden = !_isOn;
        AccessibilityValue = NSNumber.FromInt32(_isOn ? 1 : 0);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) WinoStyle.AccentWatchers.Remove(this);
        base.Dispose(disposing);
    }
}
