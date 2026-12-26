using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinRT;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Settings;

namespace Wino.Mail.WinUI;

/// <summary>The tip that on-device AI only needs its model. Closing it hides it until the next start of the app.</summary>
public sealed partial class ShellWindow
{
    private static IDeviceAiService DeviceAi => WinoApplication.Current.Services.GetRequiredService<IDeviceAiService>();

    private async Task ShowDeviceAiTipIfNeededAsync()
    {
        try
        {
            if (await DeviceAi.TryClaimDownloadTipAsync().ConfigureAwait(false))
                DispatcherQueue.TryEnqueue(OpenDeviceAiTip);
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "The on-device AI tip check failed.");
        }
    }

    [DynamicWindowsRuntimeCast(typeof(FontFamily))]
    private void OpenDeviceAiTip()
    {
        if (_isAppLocked)
            return;

        // Anchored to the account button when it is shown; otherwise the tip opens in the top right corner of the window.
        var hasAccountButton = WinoAccountButton.Visibility == Visibility.Visible;
        DeviceAiTip.Target = hasAccountButton ? WinoAccountButton : null;
        DeviceAiTip.PreferredPlacement = hasAccountButton ? TeachingTipPlacementMode.BottomLeft : TeachingTipPlacementMode.TopRight;
        DeviceAiTip.IconSource = new FontIconSource
        {
            FontFamily = (FontFamily)Application.Current.Resources["WinoIconFontFamily"],
            Glyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.Chip)
        };
        DeviceAiTip.IsOpen = true;

        // The tip does not take focus, so screen readers would not notice it without a notification.
        var peer = FrameworkElementAutomationPeer.FromElement(DeviceAiTip) ?? FrameworkElementAutomationPeer.CreatePeerForElement(DeviceAiTip);
        peer?.RaiseNotificationEvent(
            AutomationNotificationKind.Other,
            AutomationNotificationProcessing.ImportantMostRecent,
            $"{Translator.OnDeviceAi_Tip_Title}. {Translator.OnDeviceAi_Tip_Message}",
            "ShellDeviceAiTip");
    }

    private void DeviceAiTipEscapeInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!DeviceAiTip.IsOpen)
            return;

        DeviceAiTip.IsOpen = false;
        args.Handled = true;
    }

    private void DeviceAiTipClosed(TeachingTip sender, TeachingTipClosedEventArgs args)
    {
        if (DeviceAiTipDontAskCheckBox.IsChecked == true)
            DeviceAi.NeverShowDownloadTip();
    }

    private void DeviceAiTipActionClicked(TeachingTip sender, object args)
    {
        sender.IsOpen = false;

        NavigationService.Navigate(WinoPage.SettingsPage, new SettingsPageActivationContext(WinoPage.AppPreferencesPage, new SettingsNavigationRoute(new[]
        {
            new SettingsNavigationRouteStep(SettingsNavigationInfoProvider.GetPageTitle(WinoPage.AppPreferencesPage), WinoPage.AppPreferencesPage),
            new SettingsNavigationRouteStep(Translator.OnDeviceAi_Title, WinoPage.OnDeviceAiPage)
        })));
    }
}
