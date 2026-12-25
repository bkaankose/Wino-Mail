using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>The window after a store purchase. No Linux purchase reaches it today: Stripe finishes in the browser.</summary>
internal static class PurchaseCompletedDialog
{
    /// <summary>Main thread only. True when the user wants to add an account.</summary>
    public static async Task<bool> ShowAsync(Gtk.Widget owner, WinoPurchaseCompletion completion)
    {
        var viewModel = new WinoPurchaseCompletedViewModel(completion);
        var frame = new PurchaseDialogFrame(PurchaseDialog.CompactWidth);
        frame.Dialog.SetTitle(viewModel.Title);

        var tiles = PurchaseDialogFrame.Tiles(viewModel.AccountTiles, PurchaseDialogFrame.GlyphTile(WinoIconGlyph.Checkmark, "done"));
        tiles.SetMarginBottom(6);
        frame.Body.Append(tiles);
        frame.Body.Append(PurchaseDialogFrame.Text(viewModel.Title, "title-2"));
        frame.Body.Append(PurchaseDialogFrame.Text(viewModel.Message));
        if (viewModel.HasLinkPendingText) frame.Body.Append(PurchaseDialogFrame.Text(viewModel.LinkPendingText, "caption", "dim-label"));
        frame.SetButtons(viewModel.PrimaryButtonText, viewModel.SecondaryButtonText);

        return await frame.PresentAsync(owner) && viewModel.CanAddAccount;
    }
}
