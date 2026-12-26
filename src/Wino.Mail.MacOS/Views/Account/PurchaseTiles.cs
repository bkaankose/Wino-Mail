using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Presentation;
using Wino.Presentation.AppKit;
using WinoSettingsStyle = Wino.Mail.Controls.AppKit.Settings.WinoSettingsStyle;

namespace Wino.Mail.MacOS.Views.Account;

/// <summary>The decorative pieces the purchase sheet and the sheet after a purchase share. Screen readers skip the tiles.</summary>
internal static class PurchaseTiles
{
    private const double TileSize = 52;
    private const double TileRadius = 12;

    /// <summary>The user's accounts, then the account they want to add: dashed before the purchase, checked after it.</summary>
    public static NSView Row(MailAccount[] accounts, bool isPurchased)
    {
        var row = WinoLayout.HStack(8);
        row.AccessibilityElement = false;
        foreach (var account in accounts)
        {
            var provider = account.IsLocalOnly ? WinoIconGlyph.Laptop : MailProviderGlyphs.GetGlyph(account.ProviderType, account.SpecialImapProvider);
            row.AddArrangedSubview(Tile(new WinoIconView(provider == WinoIconGlyph.None ? WinoIconGlyph.IMAP : provider, 28), WinoSettingsStyle.CardStroke, 1));
        }
        row.AddArrangedSubview(isPurchased
            ? Tile(new WinoIconView(WinoIconGlyph.Checkmark, 20, WinoStyle.Success) { Colorful = false }, WinoStyle.Success, 1.5)
            : new AddTile());
        return row;
    }

    public static NSStackView Features(string[] features, double width)
    {
        var list = WinoLayout.VStack(6);
        foreach (var feature in features)
        {
            var check = new WinoIconView(WinoIconGlyph.Checkmark, 12, WinoStyle.Success) { Colorful = false, AccessibilityElement = false };
            WinoLayout.Size(check, 12, 16);
            var line = WinoLayout.HStack(8, check, Text(feature, WinoStyle.Body, WinoStyle.PrimaryText, width - 20));
            line.Alignment = NSLayoutAttribute.Top;
            list.AddArrangedSubview(line);
        }
        return list;
    }

    public static NSTextField Text(string text, NSFont font, NSColor color, double width)
    {
        var label = WinoStyle.Label(text, font, color, 0);
        label.PreferredMaxLayoutWidth = (nfloat)width;
        return label;
    }

    private static WinoSurfaceView Tile(WinoIconView icon, NSColor stroke, double strokeWidth)
    {
        var tile = new WinoSurfaceView { Fill = WinoSettingsStyle.CardFill, Stroke = stroke, StrokeWidth = strokeWidth, CornerRadius = TileRadius, AccessibilityElement = false };
        WinoLayout.Size(tile, TileSize, TileSize);
        Center(icon, tile);
        return tile;
    }

    private static void Center(WinoIconView icon, NSView tile)
    {
        icon.AccessibilityElement = false;
        tile.AddSubview(icon);
        NSLayoutConstraint.ActivateConstraints(
        [
            icon.CenterXAnchor.ConstraintEqualTo(tile.CenterXAnchor),
            icon.CenterYAnchor.ConstraintEqualTo(tile.CenterYAnchor)
        ]);
    }

    private sealed class AddTile : NSView
    {
        public AddTile()
        {
            AccessibilityElement = false;
            WinoLayout.Size(this, TileSize, TileSize);
            Center(new WinoIconView(WinoIconGlyph.Add, 20, WinoStyle.Accent) { Colorful = false }, this);
        }

        public override void DrawRect(CGRect dirtyRect)
        {
            var path = NSBezierPath.FromRoundedRect(Bounds.Inset(1, 1), (nfloat)TileRadius, (nfloat)TileRadius);
            path.LineWidth = 1.5f;
            path.SetLineDash([4.5f, 3], 0);
            WinoStyle.Accent.SetStroke();
            path.Stroke();
        }
    }
}
