using AppKit;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Mail.MacOS.Views.Account;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>Wino Account sheets: server certificate trust, sync secret, the purchase window and the thank-you after a purchase. Owned by the Wino Account work (WS7).</summary>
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

    public Task<WinoPurchaseChoice?> ShowPurchaseWindowAsync(WinoPurchaseOffer offer)
        => PresentOnTopAsync(window => new PurchaseSheet(new WinoPurchaseViewModel(offer)).PresentAsync(window));

    public Task<bool> ShowPurchaseCompletedAsync(WinoPurchaseCompletion completion)
        => PresentOnTopAsync(window => new PurchaseCompletedSheet(new WinoPurchaseCompletedViewModel(completion)).PresentAsync(window));
}
