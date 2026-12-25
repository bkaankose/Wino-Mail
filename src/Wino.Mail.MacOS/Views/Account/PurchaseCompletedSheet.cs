using Wino.Mail.ViewModels.Common;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Account;

/// <summary>The thank-you after a store purchase. True when the user continues with the account they wanted to add.</summary>
internal sealed class PurchaseCompletedSheet : WinoAccountSheet<bool>
{
    private const double SheetWidth = 440;
    private const double ContentWidth = SheetWidth - 48;

    private readonly WinoPurchaseCompletedViewModel _viewModel;

    public PurchaseCompletedSheet(WinoPurchaseCompletedViewModel viewModel) : base(SheetWidth)
    {
        _viewModel = viewModel;
        Sheet.Title = viewModel.Title;
        AddRow(PurchaseTiles.Row(viewModel.AccountTiles, isPurchased: true), stretch: false);

        var text = WinoLayout.VStack(4,
            PurchaseTiles.Text(viewModel.Title, WinoStyle.Heading, WinoStyle.PrimaryText, ContentWidth),
            PurchaseTiles.Text(viewModel.Message, WinoStyle.Body, WinoStyle.SecondaryText, ContentWidth));
        AddRow(text);
        if (viewModel.HasLinkPendingText)
            AddRow(PurchaseTiles.Text(viewModel.LinkPendingText, WinoStyle.Caption, WinoStyle.SecondaryText, ContentWidth));

        Primary.Title = viewModel.PrimaryButtonText;
        Primary.BezelColor = WinoStyle.Accent;
        Secondary.Title = viewModel.SecondaryButtonText;
        Secondary.Hidden = viewModel.SecondaryButtonText.Length == 0;
    }

    protected override Task PrimaryAsync()
    {
        Finish(_viewModel.CanAddAccount);
        return Task.CompletedTask;
    }
}
