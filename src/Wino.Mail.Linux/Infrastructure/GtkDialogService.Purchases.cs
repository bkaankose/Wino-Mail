using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

/// <summary>
/// Purchases on Linux go through the Wino Account checkout only, so the purchase window shows one line instead of the
/// "Pay with" list.
/// </summary>
internal sealed partial class GtkDialogService
{
    public Task<WinoPurchaseChoice?> ShowPurchaseWindowAsync(WinoPurchaseOffer offer)
        => PresentAsync<WinoPurchaseChoice?>(owner => PurchaseDialog.ShowAsync(owner, offer, dispatcher), null);

    public Task<bool> ShowPurchaseCompletedAsync(WinoPurchaseCompletion completion)
        => PresentAsync(owner => PurchaseCompletedDialog.ShowAsync(owner, completion), false);
}
