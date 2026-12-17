using AppKit;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Mail.MacOS.Views.Account;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>Wino Account sheets: server certificate trust, sync secret, the account limit, the Upgrade plans and the purchase channel. Owned by the Wino Account work (WS7).</summary>
public sealed partial class AppKitDialogService
{
    /// <summary>
    /// Certificate prompts can arrive while the account progress sheet is attached (adding an IMAP
    /// account); a second sheet on the same window would wait behind it, so it stacks on that sheet.
    /// </summary>
    private Task<T> PresentOnTopAsync<T>(Func<NSWindow, Task<T>> present, bool preferSetupWindow = false)
        => PresentAsync(window => present(window.AttachedSheet ?? window), preferSetupWindow);

    public Task<bool> ShowServerCertificateTrustDialogAsync(ServerCertificateTrustPrompt prompt)
        => PresentOnTopAsync(window => new ServerCertificateTrustSheet(prompt).PresentAsync(window), preferSetupWindow: true);

    /// <summary>The secret goes straight back to the caller; nothing here logs or keeps it.</summary>
    public Task<string?> ShowWinoAccountSyncSecretDialogAsync(SyncSnapshotSecretRequest request)
        => PresentOnTopAsync(window => new SyncSecretSheet(request).PresentAsync(window));

    public Task<UnlimitedAccountsPurchaseChannel?> ShowUnlimitedAccountsPurchaseChannelDialogAsync()
        => ShowPurchaseChannelDialogAsync(WinoAddOnProductType.PLUS);

    /// <summary>The free account limit is reached (Windows AccountLimitDialog): an alert sheet offering Plus or Pro.</summary>
    public async Task<WinoAddOnProductType?> ShowAccountLimitDialogAsync()
    {
        var message = string.Join("\n\n",
            Translator.DialogMessage_AccountLimitMessage,
            $"{Translator.WinoAddOn_PLUS_Name}: {string.Format(Translator.WinoPlan_PlusUnownedSubtitle, Constants.FreeAccountLimit)}\n" +
            $"{Translator.WinoAddOn_PRO_Name}: {Translator.WinoPlan_ProUnownedSubtitle}");
        return await AlertAsync(Translator.DialogMessage_AccountLimitTitle, message,
            [Translator.WinoPlan_GetPlus, Translator.WinoPlan_AccountLimit_ProButton, Translator.Buttons_Cancel]) switch
        {
            0 => WinoAddOnProductType.PLUS,
            1 => WinoAddOnProductType.PRO,
            _ => null
        };
    }

    public async Task<WinoUpgradeChoice> ShowUpgradePlansDialogAsync(WinoUpgradePlans plans, Func<Task> learnMore)
        => await PresentOnTopAsync(window => new UpgradeSheet(plans, learnMore).PresentAsync(window)) ?? WinoUpgradeChoice.None;

    public async Task<UnlimitedAccountsPurchaseChannel?> ShowPurchaseChannelDialogAsync(WinoAddOnProductType productType)
    {
        var capabilities = services?.GetService<IPlatformCapabilities>();
        var isWinoAccountAvailable = false;
        try
        {
            if (services?.GetService<IWinoAccountProfileService>() is { } profile)
                isWinoAccountAvailable = await profile.HasSignedInAccountAsync();
        }
        catch (Exception exception)
        {
            // An unreadable profile leaves the Wino Account option disabled with its sign-in hint.
            error(exception);
        }

        return await PresentOnTopAsync(window => new PurchaseChannelSheet(isWinoAccountAvailable,
            capabilities?.MicrosoftStore == true, capabilities?.AppleAppStore == true, PurchaseChannelSheet.ProductName(productType)).PresentAsync(window));
    }
}
