using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.WinUI.Dialogs;

public sealed partial class PurchaseDialog : ContentDialog
{
    private const double HorizontalPadding = 48;

    public WinoPurchaseViewModel ViewModel { get; }

    public PurchaseDialog(WinoPurchaseViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public static double GetContentWidth(WinoPurchaseView view) => (view == WinoPurchaseView.Plans ? 620 : 440) - HorizontalPadding;

    private async void DialogOpened(ContentDialog sender, ContentDialogOpenedEventArgs args) => await ViewModel.LoadAsync();

    private void PlusChecked(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsPlans)
            ViewModel.SelectPlus();
    }

    private void ProChecked(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsPlans)
            ViewModel.SelectPro();
    }
}
