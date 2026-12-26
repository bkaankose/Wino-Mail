using CoreAnimation;
using CoreGraphics;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Account;

/// <summary>The decorative pieces the purchase sheet and the sheet after a purchase share. VoiceOver skips the tiles.</summary>
internal static class PurchaseTiles
{
    private const double TileSize = 52;
    private const double TileRadius = 12;

    /// <summary>The user's accounts, then the account they want to add: dashed before the purchase, checked after it.</summary>
    public static UIView Row(MailAccount[] accounts, bool isPurchased)
    {
        var row = WinoLayout.HStack(8);
        foreach (var account in accounts)
        {
            var provider = account.IsLocalOnly ? WinoIconGlyph.Laptop : MailProviderGlyphs.GetGlyph(account.ProviderType, account.SpecialImapProvider);
            row.AddArrangedSubview(Tile(new WinoIconView(provider == WinoIconGlyph.None ? WinoIconGlyph.IMAP : provider, 28), WinoStyle.Separator, 1));
        }
        row.AddArrangedSubview(isPurchased
            ? Tile(new WinoIconView(WinoIconGlyph.Checkmark, 20, WinoStyle.Success) { Colorful = false }, WinoStyle.Success, 1.5)
            : new AddTile());
        row.AddArrangedSubview(WinoLayout.Spacer());
        row.AccessibilityElementsHidden = true;
        return row;
    }

    public static UIStackView Features(string[] features)
    {
        var list = WinoLayout.VStack(8);
        list.Alignment = UIStackViewAlignment.Fill;
        foreach (var feature in features)
        {
            var check = new WinoIconView(WinoIconGlyph.Checkmark, 14, WinoStyle.Success) { Colorful = false };
            WinoLayout.Size(check, 14, 20);
            var line = WinoLayout.HStack(8, check, WinoStyle.Label(feature, WinoStyle.Subheadline, WinoStyle.PrimaryText, 0));
            line.Alignment = UIStackViewAlignment.Top;
            list.AddArrangedSubview(line);
        }
        return list;
    }

    public static UIStackView Heading(string title, string? message)
    {
        var label = WinoStyle.Label(title, WinoStyle.Heading, WinoStyle.PrimaryText, 0);
        label.AccessibilityTraits |= UIAccessibilityTrait.Header;
        var heading = WinoLayout.VStack(4, label);
        heading.Alignment = UIStackViewAlignment.Fill;
        if (message is not null) heading.AddArrangedSubview(WinoStyle.Label(message, WinoStyle.Subheadline, WinoStyle.SecondaryText, 0));
        return heading;
    }

    private static WinoSurfaceView Tile(WinoIconView icon, UIColor stroke, double strokeWidth)
    {
        var tile = new WinoSurfaceView { Fill = WinoSettingsStyle.SubtleFill, Stroke = stroke, StrokeWidth = strokeWidth, CornerRadius = TileRadius };
        WinoLayout.Size(tile, TileSize, TileSize);
        Center(icon, tile);
        return tile;
    }

    private static void Center(WinoIconView icon, UIView tile)
    {
        tile.AddSubview(icon);
        NSLayoutConstraint.ActivateConstraints(
        [
            icon.CenterXAnchor.ConstraintEqualTo(tile.CenterXAnchor),
            icon.CenterYAnchor.ConstraintEqualTo(tile.CenterYAnchor)
        ]);
    }

    private sealed class AddTile : UIView
    {
        public AddTile()
        {
            BackgroundColor = UIColor.Clear;
            ContentMode = UIViewContentMode.Redraw;
            WinoLayout.Size(this, TileSize, TileSize);
            Center(new WinoIconView(WinoIconGlyph.Add, 20, WinoStyle.Accent) { Colorful = false }, this);
            WinoTraits.OnAppearanceChanged(this, static view => view.SetNeedsDisplay());
        }

        public override void Draw(CGRect rect)
        {
            var path = UIBezierPath.FromRoundedRect(Bounds.Inset(1, 1), (nfloat)TileRadius);
            path.LineWidth = 1.5f;
            path.SetLineDash([4.5f, 3], 0);
            WinoStyle.Accent.SetStroke();
            path.Stroke();
        }
    }
}
