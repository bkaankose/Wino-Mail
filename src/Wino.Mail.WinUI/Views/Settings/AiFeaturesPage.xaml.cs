using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Serilog;
using WinRT;
using WinUIEx;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels.Mcp;
using Wino.Mail.WinUI.Extensions;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class AiFeaturesPage : AiFeaturesPageAbstract
{
    private readonly IWinoWindowManager _windows = WinoApplication.Current.Services.GetRequiredService<IWinoWindowManager>();

    public AiFeaturesPage()
    {
        InitializeComponent();
    }

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();

        Bindings.Update();
    }

    public static InfoBarSeverity ToSeverity(InfoBarMessageType severity) => severity.AsMUXCInfoBarSeverity();

    public static bool IsIndeterminate(double percent) => percent <= 0;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _windows.ActiveWindowChanged += ActiveWindowChanged;
    }

    protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        _windows.ActiveWindowChanged -= ActiveWindowChanged;
        base.OnNavigatingFrom(e);
    }

    public override void PrepareForClose()
    {
        _windows.ActiveWindowChanged -= ActiveWindowChanged;
        base.PrepareForClose();
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void RemoveApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: McpConnectedAppItem item })
            ViewModel.McpServer.RemoveAppCommand.Execute(item);
    }

    // The user can turn the model on in Windows Settings and come back.
    private async void ActiveWindowChanged(object? sender, WindowEx? window)
    {
        if (window is null)
            return;

        try
        {
            await ViewModel.OnDeviceAi.RefreshAsync();
        }
        catch (Exception exception)
        {
            Log.Error(exception, "The AI Features page could not refresh its state");
        }
    }
}
