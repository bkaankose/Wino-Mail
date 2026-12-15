using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.MacOS.Views.Settings;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Account;

/// <summary>
/// The Manage accounts page's Upgrade sheet (Windows UpgradeDialog): Wino Plus and Wino Pro side by side, each with its
/// own buy button; Pro is the default. A Plus owner sees Plus as unlocked and Pro as the upgrade. Cancel returns null.
/// </summary>
internal sealed class UpgradeSheet : WinoAccountSheet<WinoAddOnProductType?>
{
    private const double SheetWidth = 560;
    private static readonly nfloat CardInset = 14;
    private NSButton? _proButton;

    public UpgradeSheet(WinoUpgradeOffer offer) : base(SheetWidth)
    {
        Sheet.Title = Translator.WinoUpgradeDialog_Title;
        var heading = WinoStyle.Label(Translator.WinoUpgradeDialog_Title, WinoStyle.Heading, WinoStyle.PrimaryText, 0);
        var description = WinoStyle.Label(Translator.WinoUpgradeDialog_Description, WinoStyle.Body, WinoStyle.SecondaryText, 0);
        description.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 48);
        var header = WinoLayout.VStack(8, heading, description);
        header.Alignment = NSLayoutAttribute.Leading;
        description.WidthAnchor.ConstraintEqualTo(header.WidthAnchor).Active = true;
        AddRow(header);

        var plusAction = offer.CanBuyPlus
            ? BuyButton(offer.PlusButtonText, "UpgradeSheetPlusButton", WinoAddOnProductType.PLUS, isDefault: false)
            : IntelligenceSettingsViews.SuccessPill(offer.PlusOwnedText);
        var plus = Card(WinoIconGlyph.People, WinoStyle.Dynamic(WinoStyle.Hex(0xD97706), WinoStyle.Hex(0xFBBF24)),
            offer.PlusTitle, null, offer.PlusDescription, plusAction, emphasized: false);
        plus.AccessibilityIdentifier = "UpgradeSheetPlusCard";

        _proButton = BuyButton(offer.ProButtonText, "UpgradeSheetProButton", offer.ProProduct, isDefault: true);
        var pro = Card(WinoIconGlyph.Sparkle, WinoStyle.Accent, offer.ProTitle, offer.ProIncludesPlusText, offer.ProDescription, _proButton, emphasized: true);
        pro.AccessibilityIdentifier = "UpgradeSheetProCard";

        var cards = WinoLayout.HStack(12, plus, pro);
        cards.Distribution = NSStackViewDistribution.FillEqually;
        cards.Alignment = NSLayoutAttribute.Top;
        plus.HeightAnchor.ConstraintEqualTo(pro.HeightAnchor).Active = true;
        AddRow(cards);

        Secondary.Title = Translator.Buttons_Cancel;
        // Each card carries its own buy button, so the sheet's default button is not used; Return buys Pro.
        Primary.Hidden = true;
        Primary.KeyEquivalent = string.Empty;
    }

    protected override NSView? InitialResponder => _proButton;

    protected override Task PrimaryAsync() => Task.CompletedTask;

    private NSButton BuyButton(string title, string identifier, WinoAddOnProductType productType, bool isDefault)
    {
        var button = new NSButton { Title = title, BezelStyle = NSBezelStyle.Rounded, ControlSize = NSControlSize.Large, TranslatesAutoresizingMaskIntoConstraints = false };
        if (isDefault) button.KeyEquivalent = "\r";
        button.SetValueForKey(new Foundation.NSString(identifier), new Foundation.NSString("accessibilityIdentifier"));
        button.Activated += (_, _) => Finish(productType);
        return button;
    }

    private static WinoSurfaceView Card(WinoIconGlyph glyph, NSColor tint, string title, string? tag, string description, NSView action, bool emphasized)
    {
        var columnWidth = (SheetWidth - 48 - 12) / 2 - CardInset * 2;
        var mark = new WinoIconView(glyph, 26, tint);
        WinoLayout.Size(mark, 28, 28);
        mark.AccessibilityElement = false;
        var name = WinoStyle.Label(title, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
        var text = WinoLayout.VStack(8, mark, name);
        text.Alignment = NSLayoutAttribute.Leading;
        if (tag is not null)
        {
            var tagLabel = WinoStyle.Label(tag, NSFont.SystemFontOfSize(12), WinoStyle.Accent, 0);
            tagLabel.PreferredMaxLayoutWidth = (nfloat)columnWidth;
            text.AddArrangedSubview(tagLabel);
            text.SetCustomSpacing(2, name);
        }
        var detail = WinoStyle.Label(description, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText, 0);
        detail.PreferredMaxLayoutWidth = (nfloat)columnWidth;
        text.AddArrangedSubview(detail);
        text.TranslatesAutoresizingMaskIntoConstraints = false;
        action.TranslatesAutoresizingMaskIntoConstraints = false;

        var surface = new WinoSurfaceView
        {
            Fill = Wino.Mail.Controls.AppKit.Settings.WinoSettingsStyle.CardFill,
            Stroke = emphasized ? WinoStyle.Accent : Wino.Mail.Controls.AppKit.Settings.WinoSettingsStyle.CardStroke,
            CornerRadius = WinoStyle.ControlRadius,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        surface.AddSubview(text);
        surface.AddSubview(action);
        var actionIsButton = action is NSButton;
        NSLayoutConstraint.ActivateConstraints(
        [
            text.TopAnchor.ConstraintEqualTo(surface.TopAnchor, CardInset),
            text.LeadingAnchor.ConstraintEqualTo(surface.LeadingAnchor, CardInset),
            text.TrailingAnchor.ConstraintEqualTo(surface.TrailingAnchor, -CardInset),
            action.TopAnchor.ConstraintGreaterThanOrEqualTo(text.BottomAnchor, (nfloat)14),
            action.LeadingAnchor.ConstraintEqualTo(surface.LeadingAnchor, CardInset),
            actionIsButton
                ? action.TrailingAnchor.ConstraintEqualTo(surface.TrailingAnchor, -CardInset)
                : action.TrailingAnchor.ConstraintLessThanOrEqualTo(surface.TrailingAnchor, -CardInset),
            action.BottomAnchor.ConstraintEqualTo(surface.BottomAnchor, -CardInset),
        ]);
        surface.AccessibilityElement = true;
        surface.AccessibilityRole = NSAccessibilityRoles.GroupRole;
        surface.AccessibilityLabel = title;
        return surface;
    }
}
