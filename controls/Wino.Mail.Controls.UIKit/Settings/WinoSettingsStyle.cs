using CoreGraphics;
using UIKit;
using Wino.Core.Domain.Enums;
using Wino.Presentation.UIKit;

namespace Wino.Mail.Controls.UIKit.Settings;

/// <summary>
/// Settings surface tokens for iOS and iPadOS (design/tokens.json, the <c>ios-*</c> colours, type, spacing and radii).
/// Every colour is a dynamic light and dark pair; the accent is the default only and an application theme's accent
/// replaces it through <see cref="WinoStyle.AccentOverride"/>.
/// </summary>
public static class WinoSettingsStyle
{
    // Colours (ios-bg, ios-group, ios-label, ios-label-2, ios-label-3, ios-separator, ios-fill, ios-seg-on, ios-accent, ios-red).
    public static UIColor PageFill => WinoStyle.Dynamic(WinoStyle.Hex(0xF2F2F7), WinoStyle.Hex(0x000000));
    public static UIColor GroupFill => WinoStyle.Dynamic(WinoStyle.Hex(0xFFFFFF), WinoStyle.Hex(0x1C1C1E));
    public static UIColor Label => WinoStyle.Dynamic(WinoStyle.Hex(0x000000), WinoStyle.Hex(0xFFFFFF));
    public static UIColor SecondaryLabel => WinoStyle.Dynamic(WinoStyle.Hex(0x6C6C70), WinoStyle.Hex(0x98989F));
    public static UIColor Chevron => WinoStyle.Dynamic(WinoStyle.Hex(0xC4C4C7), WinoStyle.Hex(0x48484A));
    public static UIColor RowSeparator => WinoStyle.Dynamic(WinoStyle.Hex(0xC6C6C8), WinoStyle.Hex(0x38383A));
    public static UIColor Fill => WinoStyle.Dynamic(WinoStyle.Hex(0xE3E3E8), WinoStyle.Hex(0x39393D));
    public static UIColor SegmentOn => WinoStyle.Dynamic(WinoStyle.Hex(0xFFFFFF), WinoStyle.Hex(0x636366));
    public static UIColor Red => WinoStyle.Dynamic(WinoStyle.Hex(0xD70015), WinoStyle.Hex(0xFF6961));
    public static UIColor Warning => WinoStyle.Dynamic(WinoStyle.Hex(0xA15C00), WinoStyle.Hex(0xFFB340));
    public static UIColor OnTile => WinoStyle.Hex(0xFFFFFF);

    /// <summary>The accent for action rows, checkmarks and links: the theme accent when one is set, else ios-accent.</summary>
    public static UIColor Accent => WinoStyle.AccentOverride ?? WinoStyle.Dynamic(WinoStyle.Hex(0x0062CB), WinoStyle.Hex(0x5AA9FF));

    /// <summary>Root icon tiles by family (ios-tile-*).</summary>
    public static UIColor TileColor(string family) => family switch
    {
        "red" => WinoStyle.Hex(0xFF3B30),
        "blue" => WinoStyle.Hex(0x0A7AFF),
        "indigo" => WinoStyle.Hex(0x5856D6),
        "green" => WinoStyle.Hex(0x30B158),
        "orange" => WinoStyle.Hex(0xF08C00),
        "teal" => WinoStyle.Hex(0x1F9DB3),
        "purple" => WinoStyle.Hex(0xA550D8),
        _ => WinoStyle.Hex(0x8E8E93),
    };

    // Type (ios-body, ios-subhead, ios-footnote, ios-nav-title, ios-intro-title, ios-large-title).
    public static UIFont Body => WinoStyle.Scaled(17);
    public static UIFont Subhead => WinoStyle.Scaled(15);
    public static UIFont Footnote => WinoStyle.Scaled(13);
    public static UIFont NavTitle => WinoStyle.Scaled(17, UIFontWeight.Semibold);
    public static UIFont IntroTitle => WinoStyle.Scaled(22, UIFontWeight.Bold);
    public static UIFont LargeTitle => WinoStyle.Scaled(34, UIFontWeight.Bold);

    // Spacing and radii (space-*, row-ios, radius-ios-*).
    public const double RowMinHeight = 44;
    public const double RowVerticalInset = 11;
    public const double SideInset = 16;
    public const double TitleGap = 12;
    public const double SectionGap = 22;
    public const double GroupRadius = 20;
    public const double TileSize = 29;
    public const double TileRadius = 7;
    public const double ControlRadius = 9;
    public const double DisabledAlpha = 0.45;

    /// <summary>The inset group surface (the Settings list card).</summary>
    public static UIColor CardFill => GroupFill;

    /// <summary>The hairline of a group surface: none; the group colour alone separates it from the page.</summary>
    public static UIColor GroupStroke => WinoStyle.Dynamic(UIColor.Clear, WinoStyle.Hex(0xFFFFFF, 0.07));
    public static UIColor CardStroke => GroupStroke;
    public static UIColor SubtleFill => WinoStyle.Dynamic(WinoStyle.Hex(0x000000, 0.05), WinoStyle.Hex(0xFFFFFF, 0.08));
    public static UIColor SelectedFill => WinoStyle.Dynamic(WinoStyle.Hex(0x000000, 0.06), WinoStyle.Hex(0xFFFFFF, 0.10));
    public static UIColor PaneVeil => WinoStyle.Dynamic(WinoStyle.Hex(0xFFFFFF, 0.45), WinoStyle.Hex(0x14141A, 0.45));

    public static UIFont RowValue => WinoStyle.Scaled(16);
    public static UIFont SectionHeader => Footnote;
    public static UIFont SectionTitle => WinoStyle.Scaled(15, UIFontWeight.Semibold);
    public static UIFont GroupHeader => Footnote;
    public static UIFont PageTitle => WinoStyle.Scaled(28, UIFontWeight.Bold);
    public static UIFont CardTitle => Body;
    public static UIFont CardDescription => Footnote;

    /// <summary>A 29 pt root icon: the glyph in white on a rounded tile of its family colour.</summary>
    public static UIImage TileImage(WinoIconGlyph glyph, UIColor tile, double size = TileSize)
    {
        var format = UIGraphicsImageRendererFormat.DefaultFormat;
        format.Opaque = false;
        var renderer = new UIGraphicsImageRenderer(new CGSize(size, size), format);
        return renderer.CreateImage(context =>
        {
            var bounds = new CGRect(0, 0, size, size);
            tile.SetFill();
            UIBezierPath.FromRoundedRect(bounds, (nfloat)TileRadius).Fill();
            var glyphSize = size * 0.62;
            var glyphImage = WinoIcons.Image(glyph, glyphSize, OnTile);
            glyphImage.Draw(new CGRect((size - glyphSize) / 2, (size - glyphSize) / 2, glyphSize, glyphSize));
        });
    }

    // Existing names still read by the settings controls until every page is on the row components.
    public const double CardMinHeight = RowMinHeight;
    public const double NestedRowMinHeight = RowMinHeight;
    public const double CardRadius = GroupRadius;
    public const double CardPadding = SideInset;
    public const double CardVerticalPadding = 7;
    public const double IconSize = 22;
    public const double IconGap = TitleGap;
    public const double NestedIndent = CardPadding + IconSize + IconGap;
    public const double CardSpacing = 8;
    public const double GroupSpacing = SectionGap;
    public const double GroupSpacingBeforeHeader = 20;
    public const double PopUpMinWidth = 120;
    public const double RowWithSubtitleMinHeight = 58;
    public const double RowVerticalPadding = 6;
    public const double OptionRowHeight = 48;
}
