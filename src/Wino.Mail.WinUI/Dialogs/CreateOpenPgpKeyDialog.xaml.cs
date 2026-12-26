using System.Collections.Generic;
using Microsoft.UI.Xaml.Controls;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>Asks which of the user's addresses gets a new OpenPGP key.</summary>
public sealed partial class CreateOpenPgpKeyDialog : ContentDialog
{
    public List<string> Addresses { get; }

    public string? SelectedAddress => AddressComboBox.SelectedItem as string;

    public CreateOpenPgpKeyDialog(IReadOnlyList<string> addresses)
    {
        Addresses = [.. addresses];
        InitializeComponent();
    }
}
