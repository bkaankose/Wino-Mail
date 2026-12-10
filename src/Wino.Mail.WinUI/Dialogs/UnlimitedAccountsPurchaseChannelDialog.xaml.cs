using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.WinUI.Dialogs;

public sealed partial class UnlimitedAccountsPurchaseChannelDialog : ContentDialog
{
    public bool IsWinoAccountAvailable { get; }

    public string WinoAccountDescription => IsWinoAccountAvailable
        ? Translator.UnlimitedAccountsPurchaseDialog_WinoAccountDescription
        : Translator.UnlimitedAccountsPurchaseDialog_WinoAccountSignInRequired;

    /// <summary>Names the product being bought, so the user knows which account will own it.</summary>
    public string Description { get; }

    public UnlimitedAccountsPurchaseChannel? Result { get; private set; }

    public UnlimitedAccountsPurchaseChannelDialog(bool isWinoAccountAvailable, string? productName = null)
    {
        IsWinoAccountAvailable = isWinoAccountAvailable;
        Description = productName is null
            ? Translator.UnlimitedAccountsPurchaseDialog_Description
            : string.Format(Translator.WinoPlan_PurchaseChannelDescription, productName);

        InitializeComponent();
    }

    private void PrimaryButtonClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        Result = WinoAccountOption.IsChecked == true
            ? UnlimitedAccountsPurchaseChannel.WinoAccount
            : UnlimitedAccountsPurchaseChannel.MicrosoftStore;
    }
}
