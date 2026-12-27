using Microsoft.UI.Xaml;
using Wino.Mail.ViewModels.Mcp;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class McpServerPage : McpServerPageAbstract
{
    public McpServerPage()
    {
        InitializeComponent();
    }

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        Bindings.Update();
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void RemoveApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: McpConnectedAppItem item })
            ViewModel.RemoveAppCommand.Execute(item);
    }
}
