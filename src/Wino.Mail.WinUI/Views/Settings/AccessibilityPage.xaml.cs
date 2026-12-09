using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class AccessibilityPage : AccessibilityPageAbstract
{
    public AccessibilityPage()
    {
        InitializeComponent();
    }

    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void ChangeShortcutClicked(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (sender is Button { CommandParameter: AccessibilityShortcutRowViewModel row })
            ViewModel.ChangeShortcutCommand.Execute(row);
    }
}
