using System.Collections.Generic;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using WinRT;
using Wino.Mail.Controls.AccountIcon;
using Wino.Mail.Controls.Core.ContextFlyout;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>
/// The context menu over the mail view in the reader and the composer: a plain <see cref="MenuFlyout"/> in the app's
/// theme, also when the message or Windows has the other one.
/// </summary>
internal static class EngineContextMenu
{
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    public static void Show(FrameworkElement target, Point position, IReadOnlyList<ContextFlyoutMenuEntry> entries)
    {
        var flyout = new MenuFlyout();

        // The presenter takes the theme of the element it opens on, which here is the theme of the message.
        if (target.XamlRoot?.Content is FrameworkElement root)
        {
            var presenterStyle = new Style(typeof(MenuFlyoutPresenter));
            presenterStyle.Setters.Add(new Setter(FrameworkElement.RequestedThemeProperty, root.ActualTheme));
            flyout.MenuFlyoutPresenterStyle = presenterStyle;

            if (DesktopAcrylicController.IsSupported())
                flyout.SystemBackdrop = new ThemedAcrylicBackdrop(root.ActualTheme);
        }

        var previousWasSeparator = true;
        foreach (var entry in entries)
        {
            switch (entry)
            {
                case ContextFlyoutSeparatorEntry:
                    if (!previousWasSeparator)
                        flyout.Items.Add(new MenuFlyoutSeparator());

                    previousWasSeparator = true;
                    break;
                case ContextFlyoutCommandEntry command:
                    flyout.Items.Add(CreateItem(command));
                    previousWasSeparator = false;
                    break;
            }
        }

        if (flyout.Items.Count > 0 && previousWasSeparator)
            flyout.Items.RemoveAt(flyout.Items.Count - 1);

        if (flyout.Items.Count == 0)
            return;

        // A menu takes its flow direction from the element it opens on, and the mail view is always left to right.
        if (target.Parent is FrameworkElement { FlowDirection: FlowDirection.RightToLeft } host)
        {
            position = target.TransformToVisual(host).TransformPoint(position);
            target = host;
        }

        flyout.ShowAt(target, new FlyoutShowOptions { Position = position, ShowMode = FlyoutShowMode.Standard });
    }

    private static MenuFlyoutItem CreateItem(ContextFlyoutCommandEntry entry)
    {
        var item = new MenuFlyoutItem
        {
            Text = entry.Text,
            Command = entry.Command,
            CommandParameter = entry.CommandParameter,
            IsEnabled = entry.IsEnabled
        };

        if (entry.Icon is { } icon)
            item.Icon = new WinoFontIcon { Glyph = icon.Glyph };

        if (entry.Shortcut is { } shortcut)
            item.KeyboardAcceleratorTextOverride = shortcut.DisplayText;

        if (!string.IsNullOrEmpty(entry.AutomationId))
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(item, entry.AutomationId);

        return item;
    }
}
