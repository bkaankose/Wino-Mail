using System.Windows.Input;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Controls;

/// <summary>One list of certificates or keys on the signature and encryption page.</summary>
public sealed partial class SecurityItemGroupView : UserControl
{
    [GeneratedDependencyProperty]
    public partial SecurityItemGroupViewModel? Group { get; set; }

    [GeneratedDependencyProperty(DefaultValue = WinoIconGlyph.None)]
    public partial WinoIconGlyph Icon { get; set; }

    [GeneratedDependencyProperty]
    public partial ICommand? CreateCommand { get; set; }

    [GeneratedDependencyProperty]
    public partial bool CanCreate { get; set; }

    public SecurityItemGroupView()
    {
        InitializeComponent();
    }

    public static WinoIconGlyph GetIcon(bool isCertificate) => isCertificate ? WinoIconGlyph.Certificate : WinoIconGlyph.Key;

    public string GetAutomationId(string? id, string part) => id + part;

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        Group?.ToggleSelectAllCommand.Execute(null);

        // A click cycles the check box itself, so put the state of the list back when it did not change.
        SelectAllCheckBox.IsChecked = Group?.AreAllSelected;
    }
}
