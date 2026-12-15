using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Controls.Linux.Settings;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// The Manage accounts page's Upgrade alert (Windows UpgradeDialog): Wino Plus and Wino Pro as a boxed list, and one
/// response per product that can be bought, Pro last and suggested. A Plus owner sees Plus as unlocked and Pro as the
/// upgrade.
/// </summary>
internal static class UpgradeDialog
{
    public const string Cancel = "cancel";
    public const string Plus = "plus";
    public const string Pro = "pro";

    public static AlertRequest Create(WinoUpgradeOffer offer)
    {
        var plus = WinoSettingsRows.Action(offer.PlusTitle, offer.PlusDescription, WinoIconGlyph.People);
        if (offer.IsPlusOwned)
        {
            var owned = Gtk.Label.New(offer.PlusOwnedText);
            owned.AddCssClass("caption");
            owned.AddCssClass("success");
            owned.SetValign(Gtk.Align.Center);
            WinoSettingsRows.Suffix(plus, owned);
        }

        var pro = WinoSettingsRows.Action(offer.ProTitle, $"{offer.ProIncludesPlusText}\n{offer.ProDescription}", WinoIconGlyph.Sparkle);

        var list = Gtk.ListBox.New();
        list.AddCssClass("boxed-list");
        list.SetSelectionMode(Gtk.SelectionMode.None);
        list.Append(plus);
        list.Append(pro);

        var responses = new List<AlertResponse> { new(Cancel, Translator.Buttons_Cancel) };
        if (offer.CanBuyPlus) responses.Add(new AlertResponse(Plus, offer.PlusButtonText));
        responses.Add(new AlertResponse(Pro, offer.ProButtonText, Adw.ResponseAppearance.Suggested));

        return new AlertRequest(Translator.WinoUpgradeDialog_Title, Translator.WinoUpgradeDialog_Description, [.. responses])
        {
            CloseResponse = Cancel,
            DefaultResponse = Pro,
            ExtraChild = list,
            PreferWideLayout = true,
        };
    }

    public static WinoAddOnProductType? Result(WinoUpgradeOffer offer, string response) => response switch
    {
        Plus => WinoAddOnProductType.PLUS,
        Pro => offer.ProProduct,
        _ => null
    };
}
