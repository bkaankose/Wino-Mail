using UIKit;
using Wino.Mail.ViewModels.Common;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Account;

/// <summary>The thank-you after a store purchase. True when the user continues with the account they wanted to add.</summary>
internal sealed class PurchaseCompletedSheet
{
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly PurchaseSheetHost _host;
    private bool _finished;

    public PurchaseCompletedSheet(WinoPurchaseCompletedViewModel viewModel)
    {
        var content = WinoLayout.VStack(20,
            PurchaseTiles.Row(viewModel.AccountTiles, isPurchased: true),
            PurchaseTiles.Heading(viewModel.Title, viewModel.Message));
        content.Alignment = UIStackViewAlignment.Fill;
        if (viewModel.HasLinkPendingText)
            content.AddArrangedSubview(WinoStyle.Label(viewModel.LinkPendingText, WinoStyle.Description, WinoStyle.SecondaryText, 0));

        _host = new PurchaseSheetHost(content, () => Finish(viewModel.CanAddAccount, dismiss: true), dismiss => Finish(false, dismiss), padWidth: 480);
        PurchaseSheetHost.SetTitle(_host.Primary, viewModel.PrimaryButtonText);
        PurchaseSheetHost.SetTitle(_host.Secondary, viewModel.SecondaryButtonText);
        _host.Secondary.Hidden = viewModel.SecondaryButtonText.Length == 0;
    }

    public Task<bool> PresentAsync(UIViewController presenter)
    {
        _host.Present(presenter);
        return _completion.Task;
    }

    private void Finish(bool result, bool dismiss)
    {
        if (_finished) return;
        _finished = true;
        if (dismiss) _host.DismissViewController(true, () => _completion.TrySetResult(result));
        else _completion.TrySetResult(result);
    }
}
