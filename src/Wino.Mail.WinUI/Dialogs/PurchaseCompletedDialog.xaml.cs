using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.WinUI.Dialogs;

public sealed partial class PurchaseCompletedDialog : ContentDialog
{
    public WinoPurchaseCompletedViewModel ViewModel { get; }

    public double ContentWidth { get; } = PurchaseDialog.GetContentWidth(WinoPurchaseView.SingleOffer);

    public PurchaseCompletedDialog(WinoPurchaseCompletedViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }
}
