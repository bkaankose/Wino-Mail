using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.WinUI.Models;
using Wino.Mail.WinUI.Services;
using WinUIEx;

namespace Wino.Mail.WinUI;

public sealed partial class HostedContentPopoutWindow : WindowEx
{
    private readonly Action _closedCallback;
    private readonly KeyboardShortcutController _shortcutController;

    public HostedPopoutDescriptor Descriptor { get; }

    public HostedContentPopoutWindow(HostedPopoutDescriptor descriptor, Action closedCallback)
    {
        Descriptor = descriptor;
        _closedCallback = closedCallback;

        InitializeComponent();

        _shortcutController = new KeyboardShortcutController(
            RootGrid,
            WinoApplication.Current.Services.GetRequiredService<IKeyboardShortcutService>(),
            WinoApplication.Current.Services.GetRequiredService<IWinoLogger>(),
            () => WinoApplicationMode.Mail,
            GetHostedPage,
            GetHostedPage,
            _ => System.Threading.Tasks.Task.CompletedTask,
            isPopOut: true,
            accessibilityHandler: HandleAccessibilityShortcut,
            accessibility: _accessibility);

        Title = descriptor.Title;
        Width = descriptor.Width;
        Height = descriptor.Height;
        MinWidth = descriptor.MinWidth;
        MinHeight = descriptor.MinHeight;

        ExtendsContentIntoTitleBar = true;

        this.SetIcon("Assets/Wino_Icon.ico");
        this.CenterOnScreen();

        Closed += OnClosed;
    }

    public void SetHostedContent(FrameworkElement content)
    {
        ContentHost.Children.Clear();
        ContentHost.Children.Add(content);
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        Closed -= OnClosed;
        _shortcutController.Dispose();
        _closedCallback();
    }

    private readonly Wino.Core.Domain.Models.Accessibility.AccessibilityBehavior _accessibility =
        WinoApplication.Current.Services.GetRequiredService<Wino.Core.Domain.Models.Accessibility.AccessibilityBehavior>();

    // A pop-out has no navigation pane or list: the pane keys alternate between the header and the editor or text.
    private bool HandleAccessibilityShortcut(Wino.Core.Domain.Models.KeyboardShortcutTriggerDetails details)
    {
        if (!_accessibility.PaneAndItemKeys ||
            GetHostedPage() is not Helpers.IAccessibilityPaneHost host ||
            RootGrid.XamlRoot is null)
        {
            return false;
        }

        var panes = host.GetAccessibilityPanes();
        var focused = Helpers.KeyboardFocusRecovery.GetFocusedElement(RootGrid.XamlRoot);
        return details.Action switch
        {
            KeyboardShortcutAction.NextPane => Helpers.AccessibilityPanes.Cycle(panes, focused, 1),
            KeyboardShortcutAction.PreviousPane => Helpers.AccessibilityPanes.Cycle(panes, focused, -1),
            KeyboardShortcutAction.GoToOpenItem => Helpers.AccessibilityPanes.FocusKind(panes, Helpers.AccessibilityPaneKind.Body),
            _ => false
        };
    }

    private BasePage? GetHostedPage()
        => ContentHost.Children.Count == 1 ? ContentHost.Children[0] as BasePage : null;
}
