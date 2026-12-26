using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Serilog;
using WinUIEx;
using Wino.Core.Domain.Enums;
using Wino.Mail.WinUI.Extensions;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class OnDeviceAiPage : OnDeviceAiPageAbstract
{
    private readonly IWinoWindowManager _windows = WinoApplication.Current.Services.GetRequiredService<IWinoWindowManager>();

    public OnDeviceAiPage()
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

    // The user can turn the model on in Windows Settings and come back.
    private async void ActiveWindowChanged(object? sender, WindowEx? window)
    {
        if (window is null)
            return;

        try
        {
            await ViewModel.RefreshAsync();
        }
        catch (Exception exception)
        {
            Log.Error(exception, "The On-Device AI page could not refresh its state");
        }
    }
}
