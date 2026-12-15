using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;

namespace Wino.Mail.WinUI.Dialogs;

public sealed partial class UpgradeDialog : ContentDialog
{
    public WinoUpgradeOffer Offer { get; }

    public WinoAddOnProductType? Result { get; private set; }

    public UpgradeDialog(WinoUpgradeOffer offer)
    {
        Offer = offer;
        InitializeComponent();
    }

    private void PlusClicked(object sender, RoutedEventArgs e) => Choose(WinoAddOnProductType.PLUS);

    private void ProClicked(object sender, RoutedEventArgs e) => Choose(Offer.ProProduct);

    private void Choose(WinoAddOnProductType productType)
    {
        Result = productType;
        Hide();
    }
}
