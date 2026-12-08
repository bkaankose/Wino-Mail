using CoreGraphics;
using UIKit;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.AccountIcon;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Extras;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Tiles in equal columns that wrap onto new lines (the Windows UniformGridLayout / ItemsWrapGrid of the virtual folder
/// editor): as many columns as fit at <c>minimumTileWidth</c>, at most <c>maximumColumns</c>, the tiles of a line as tall
/// as its tallest one.
/// </summary>
internal sealed class VirtualFolderTileGrid : UIView
{
    private readonly double _minimumTileWidth;
    private readonly int _maximumColumns;
    private const double Spacing = 8;
    private nfloat _laidOutHeight = -1;
    private nfloat _measuredWidth = -1;
    private nfloat[] _lineHeights = [];

    public VirtualFolderTileGrid(double minimumTileWidth, int maximumColumns)
    {
        _minimumTileWidth = minimumTileWidth;
        _maximumColumns = maximumColumns;
        TranslatesAutoresizingMaskIntoConstraints = false;
        // Text size changes re-measure the tiles.
        RegisterForTraitChanges([typeof(UITraitPreferredContentSizeCategory)], (IUITraitEnvironment _, UITraitCollection _) =>
        {
            _measuredWidth = -1;
            SetNeedsLayout();
            InvalidateIntrinsicContentSize();
        });
    }

    public void SetTiles(IEnumerable<UIView> tiles)
    {
        foreach (var view in Subviews) view.RemoveFromSuperview();
        foreach (var tile in tiles)
        {
            tile.TranslatesAutoresizingMaskIntoConstraints = true;
            AddSubview(tile);
        }
        _measuredWidth = -1;
        SetNeedsLayout();
        InvalidateIntrinsicContentSize();
    }

    private (int Columns, nfloat TileWidth) Columns(nfloat width)
    {
        int columns = Math.Clamp((int)((width + Spacing) / (_minimumTileWidth + Spacing)), 1, Math.Max(1, _maximumColumns));
        return (columns, (nfloat)Math.Floor((width - (columns - 1) * Spacing) / columns));
    }

    private nfloat Measure(nfloat width)
    {
        var (columns, tileWidth) = Columns(width);
        var tiles = Subviews;
        int lines = (int)Math.Ceiling(tiles.Length / (double)columns);
        if (width != _measuredWidth || _lineHeights.Length != lines)
        {
            _measuredWidth = width;
            _lineHeights = new nfloat[lines];
            for (int index = 0; index < tiles.Length; index++)
            {
                var size = tiles[index].SystemLayoutSizeFittingSize(new CGSize(tileWidth, 0), (float)UILayoutPriority.Required, (float)UILayoutPriority.FittingSizeLevel);
                int line = index / columns;
                _lineHeights[line] = (nfloat)Math.Max(_lineHeights[line], Math.Ceiling(size.Height));
            }
        }
        return lines == 0 ? 0 : _lineHeights.Sum(static height => (double)height) is var total ? (nfloat)(total + (lines - 1) * Spacing) : 0;
    }

    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        if (Bounds.Width <= 0) return;
        var height = Measure(Bounds.Width);
        var (columns, tileWidth) = Columns(Bounds.Width);
        var tiles = Subviews;
        nfloat y = 0;
        for (int index = 0; index < tiles.Length; index++)
        {
            int line = index / columns, column = index % columns;
            if (column == 0 && line > 0) y += _lineHeights[line - 1] + (nfloat)Spacing;
            tiles[index].Frame = new CGRect(column * (tileWidth + Spacing), y, tileWidth, _lineHeights[line]);
        }
        if (height == _laidOutHeight) return;
        _laidOutHeight = height;
        InvalidateIntrinsicContentSize();
    }

    public override CGSize IntrinsicContentSize
        => new(NoIntrinsicMetric, Bounds.Width > 0 ? Measure(Bounds.Width) : (Subviews.Length == 0 ? 0 : 60));
}

/// <summary>
/// One tile of the editor: a card with a leading picture, a title and a secondary line. A selectable tile (the account
/// picker) shows its selection as the accent border and a check badge in its trailing corner, like the Windows ItemsView.
/// </summary>
internal sealed class VirtualFolderTile : WinoPressableView
{
    private readonly Action _activated;
    private readonly bool _selectable;
    private readonly WinoSurfaceView? _badge;
    private bool _isSelected;

    /// <param name="stacked">The picture above the text (preset tiles, whose text needs the full width) instead of beside it.</param>
    public VirtualFolderTile(UIView picture, string title, string? subtitle, bool selectable, Action activated, bool stacked = false)
    {
        _activated = activated;
        _selectable = selectable;
        CornerRadius = 10;

        var name = WinoStyle.Label(title, stacked ? WinoStyle.Subheadline : WinoStyle.Body, WinoStyle.PrimaryText, stacked ? 2 : 1);
        name.LineBreakMode = UILineBreakMode.TailTruncation;
        var detail = WinoStyle.Label(subtitle, WinoStyle.Caption, WinoStyle.SecondaryText, stacked ? 3 : 1);
        detail.LineBreakMode = UILineBreakMode.TailTruncation;
        detail.Hidden = string.IsNullOrEmpty(subtitle);
        WinoLayout.Priorities(picture, UILayoutConstraintAxis.Horizontal, 1000, 1000);
        UIStackView content;
        if (stacked)
        {
            // The glyph beside the title, the description under both at the full tile width.
            var titleRow = WinoLayout.HStack(8, picture, name);
            titleRow.Alignment = UIStackViewAlignment.Center;
            content = WinoLayout.VStack(4, titleRow, detail);
            content.Alignment = UIStackViewAlignment.Fill;
        }
        else
        {
            var text = WinoLayout.VStack(2, name, detail);
            text.Alignment = UIStackViewAlignment.Fill;
            WinoLayout.Priorities(text, UILayoutConstraintAxis.Horizontal, 1, 250);
            content = WinoLayout.HStack(10, picture, text);
            content.Alignment = UIStackViewAlignment.Center;
        }
        content.UserInteractionEnabled = false;
        if (stacked)
        {
            // Top-aligned, so tiles stretched to the tallest one keep their glyphs in a line.
            content.TranslatesAutoresizingMaskIntoConstraints = false;
            AddSubview(content);
            var bottom = content.BottomAnchor.ConstraintLessThanOrEqualTo(BottomAnchor, -10);
            NSLayoutConstraint.ActivateConstraints(
            [
                content.TopAnchor.ConstraintEqualTo(TopAnchor, 10),
                content.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, 12),
                content.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, -12),
                bottom
            ]);
        }
        else
            WinoLayout.Fill(content, this, 10, 12, 10, selectable ? 34 : 12);

        if (selectable)
        {
            _badge = new WinoSurfaceView { CornerRadius = 9, Fill = WinoStyle.Accent, Hidden = true, UserInteractionEnabled = false };
            WinoLayout.Size(_badge, 18, 18);
            var check = new WinoIconView(WinoIconGlyph.Checkmark, 11, UIColor.White) { Colorful = false };
            _badge.AddSubview(check);
            check.TranslatesAutoresizingMaskIntoConstraints = false;
            AddSubview(_badge);
            NSLayoutConstraint.ActivateConstraints(
            [
                check.CenterXAnchor.ConstraintEqualTo(_badge.CenterXAnchor),
                check.CenterYAnchor.ConstraintEqualTo(_badge.CenterYAnchor),
                _badge.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, -10),
                _badge.CenterYAnchor.ConstraintEqualTo(CenterYAnchor)
            ]);
        }

        IsAccessibilityElement = true;
        AccessibilityLabel = string.IsNullOrEmpty(subtitle) || subtitle == title ? title : $"{title}, {subtitle}";
        AccessibilityTraits = UIAccessibilityTrait.Button;
        Apply();
    }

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

    protected override void OnActivated() => _activated();

    private void Apply()
    {
        Fill = UIColor.SecondarySystemGroupedBackground;
        bool selected = _selectable && _isSelected;
        Stroke = selected ? WinoStyle.Accent : WinoSettingsStyle.CardStroke;
        StrokeWidth = selected ? 2 : 1;
        if (_badge is not null) _badge.Hidden = !selected;
        AccessibilityTraits = selected ? UIAccessibilityTrait.Button | UIAccessibilityTrait.Selected : UIAccessibilityTrait.Button;
    }

    /// <summary>The "All accounts" picture: a people glyph on an accent-tinted circle, the size of an account icon.</summary>
    public static UIView AllAccountsPicture()
    {
        var circle = new WinoSurfaceView { CornerRadius = 14, Fill = WinoStyle.Accent.ColorWithAlpha(0.15f), UserInteractionEnabled = false };
        WinoLayout.Size(circle, 28, 28);
        var glyph = new WinoIconView(WinoIconGlyph.People, 14, WinoStyle.Accent) { Colorful = false };
        circle.AddSubview(glyph);
        glyph.TranslatesAutoresizingMaskIntoConstraints = false;
        NSLayoutConstraint.ActivateConstraints([glyph.CenterXAnchor.ConstraintEqualTo(circle.CenterXAnchor), glyph.CenterYAnchor.ConstraintEqualTo(circle.CenterYAnchor)]);
        return circle;
    }

    /// <summary>The account's picture as in the account menu row (28pt).</summary>
    public static UIView AccountPicture(IAccountIconInfo icon)
    {
        var view = new WinoAccountIconView(28) { Account = icon, UserInteractionEnabled = false };
        WinoLayout.Size(view, 28, 28);
        return view;
    }

    /// <summary>A preset's glyph (22pt box).</summary>
    public static UIView GlyphPicture(WinoIconGlyph glyph)
    {
        var view = new WinoIconView(glyph, 18) { Colorful = false };
        WinoLayout.Size(view, 22, 22);
        return view;
    }
}
