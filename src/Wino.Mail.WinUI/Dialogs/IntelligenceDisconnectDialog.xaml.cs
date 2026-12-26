using System.Globalization;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>Confirms that Wino Intelligence stops reading a mail account, and whether its data on this device goes too.</summary>
public sealed partial class IntelligenceDisconnectDialog : ContentDialog
{
    public IntelligenceDisconnectDialog(string accountAddress)
    {
        Message = string.Format(CultureInfo.CurrentCulture, Translator.IntelligenceSetup_DisconnectMessage, accountAddress);
        InitializeComponent();
    }

    public string Message { get; }

    public bool DeleteData => DeleteDataCheckBox.IsChecked == true;
}
