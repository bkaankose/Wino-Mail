using AppKit;
using CoreGraphics;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Views.Extras;

namespace Wino.Mail.MacOS.Views;

/// <summary>
/// The tip that on-device AI only needs its model (Windows ShellWindow.DeviceAiTip): a popover under the Wino Account
/// button, or in the top right corner when that button is hidden. Closing it hides it until the next start of the app.
/// </summary>
public sealed partial class WinoAppShellViewController
{
    private NSPopover? _deviceAiTip;

    public async void ShowDeviceAiTipIfNeeded()
    {
        try
        {
            if (!CanShowDeviceAiTip()) return;
            var deviceAi = _services.GetRequiredService<IDeviceAiService>();
            if (await deviceAi.TryClaimDownloadTipAsync())
                await Dispatcher.ExecuteOnUIThread(() => ShowDeviceAiTip(deviceAi));
        }
        catch (Exception exception) { ReportError(exception); }
    }

    private bool CanShowDeviceAiTip()
        => _deviceAiTip is null && ViewIfLoaded?.Window is { IsVisible: true } && _services.GetService<IAppLockService>() is not { IsLocked: true };

    private void ShowDeviceAiTip(IDeviceAiService deviceAi)
    {
        if (!CanShowDeviceAiTip()) return;
        var content = new DeviceAiTipViewController();
        // A click elsewhere keeps the tip, as on Windows; it has its own close button.
        var popover = _deviceAiTip = new NSPopover { ContentViewController = content, Behavior = NSPopoverBehavior.ApplicationDefined, Animates = true };
        content.CloseRequested += (_, _) => popover.Close();
        content.OpenRequested += (_, _) =>
        {
            popover.Close();
            _navigation.Navigate(WinoPage.SettingsPage, WinoPage.OnDeviceAiPage);
        };
        popover.Delegate = new DeviceAiTipDelegate(() =>
        {
            if (content.IsDontAskAgain) deviceAi.NeverShowDownloadTip();
            _deviceAiTip = null;
        });

        if (_toolbar?.AccountAnchor is { } anchor)
        {
            popover.Show(anchor.Bounds, anchor, NSRectEdge.MaxYEdge);
            return;
        }
        var corner = View.IsFlipped ? new CGRect(View.Bounds.GetMaxX() - 40, View.SafeAreaInsets.Top, 24, 1)
            : new CGRect(View.Bounds.GetMaxX() - 40, View.Bounds.GetMaxY() - View.SafeAreaInsets.Top, 24, 1);
        popover.Show(corner, View, View.IsFlipped ? NSRectEdge.MaxYEdge : NSRectEdge.MinYEdge);
    }

#if DEBUG
    internal void PressDeviceAiTip(string name) => (_deviceAiTip?.ContentViewController as DeviceAiTipViewController)?.Press(name);

    internal string DescribeDeviceAiTip() => _deviceAiTip is { Shown: true } tip ? $"shown {tip.ContentSize.Width}x{tip.ContentSize.Height}" : "hidden";
#endif

    private sealed class DeviceAiTipDelegate(Action closed) : NSPopoverDelegate
    {
        public override void DidClose(Foundation.NSNotification notification) => closed();
    }
}
