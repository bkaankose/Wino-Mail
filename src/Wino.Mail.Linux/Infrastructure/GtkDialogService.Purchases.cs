using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

/// <summary>
/// Purchases on Linux go through the Wino Account checkout only: the API returns the checkout address, so there is no
/// store and no channel list. Shared code skips this dialog while neither store exists; it stays correct for any caller.
/// </summary>
internal sealed partial class GtkDialogService
{
    private const string PurchaseContinue = "continue";
    private const string LimitPlus = "plus";
    private const string LimitPro = "pro";

    public Task<UnlimitedAccountsPurchaseChannel?> ShowUnlimitedAccountsPurchaseChannelDialogAsync()
        => ShowPurchaseChannelDialogAsync(WinoAddOnProductType.PLUS);

    public async Task<WinoAddOnProductType?> ShowAccountLimitDialogAsync()
    {
        var plus = $"{Translator.WinoAddOn_PLUS_Name}: {string.Format(Translator.WinoPlan_PlusUnownedSubtitle, Constants.FreeAccountLimit)}";
        var pro = $"{Translator.WinoAddOn_PRO_Name}: {Translator.WinoPlan_ProUnownedSubtitle}";
        var body = $"{Translator.DialogMessage_AccountLimitMessage}\n\n{plus}\n{pro}";
        var response = await AlertAsync(new AlertRequest(Translator.DialogMessage_AccountLimitTitle, body,
            [
                new AlertResponse(Cancel, Translator.Buttons_Cancel),
                new AlertResponse(LimitPlus, Translator.WinoPlan_GetPlus),
                new AlertResponse(LimitPro, Translator.WinoPlan_AccountLimit_ProButton, Adw.ResponseAppearance.Suggested),
            ])
        {
            CloseResponse = Cancel,
            DefaultResponse = LimitPlus,
        });
        return response switch
        {
            LimitPlus => WinoAddOnProductType.PLUS,
            LimitPro => WinoAddOnProductType.PRO,
            _ => null
        };
    }

    public Task<WinoUpgradeChoice> ShowUpgradePlansDialogAsync(WinoUpgradePlans plans, Func<Task> learnMore)
        => PresentAsync(owner => UpgradeDialog.ShowAsync(owner, plans, learnMore), WinoUpgradeChoice.None);

    public async Task<UnlimitedAccountsPurchaseChannel?> ShowPurchaseChannelDialogAsync(WinoAddOnProductType productType)
    {
        var signedIn = false;
        try
        {
            if (services.GetService<IWinoAccountProfileService>() is { } profile)
                signedIn = await profile.HasSignedInAccountAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // An unreadable profile counts as signed out, as on macOS: the option stays disabled with its sign-in hint.
            Serilog.Log.Warning(exception, "The Wino Account state could not be read for the purchase channel dialog.");
        }

        var option = signedIn
            ? Translator.UnlimitedAccountsPurchaseDialog_WinoAccountDescription
            : Translator.UnlimitedAccountsPurchaseDialog_WinoAccountSignInRequired;
        var productName = productType switch
        {
            WinoAddOnProductType.PRO => Translator.WinoAddOn_PRO_Name,
            WinoAddOnProductType.PLUS_UPGRADE => Translator.WinoAddOn_PLUS_UPGRADE_Name,
            _ => Translator.WinoAddOn_PLUS_Name
        };
        var body = $"{string.Format(Translator.WinoPlan_PurchaseChannelDescription, productName)}\n\n{Translator.UnlimitedAccountsPurchaseDialog_WinoAccountTitle}\n{option}";
        var response = await AlertAsync(new AlertRequest(Translator.UnlimitedAccountsPurchaseDialog_Title, body,
            [
                new AlertResponse(Cancel, Translator.Buttons_Cancel),
                new AlertResponse(PurchaseContinue, Translator.Buttons_Continue, Adw.ResponseAppearance.Suggested, Enabled: signedIn),
            ])
        {
            CloseResponse = Cancel,
            DefaultResponse = signedIn ? PurchaseContinue : Cancel,
        });
        return response == PurchaseContinue ? UnlimitedAccountsPurchaseChannel.WinoAccount : null;
    }
}
