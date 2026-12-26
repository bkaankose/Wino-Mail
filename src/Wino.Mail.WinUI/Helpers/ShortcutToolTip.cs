using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.WinUI.MenuFlyouts;
using WinRT;

namespace Wino.Mail.WinUI.Helpers;

/// <summary>
/// Tooltips that name the keyboard shortcut of their command, such as "Reply (Ctrl+R)".
/// The attached properties read the user's shortcuts again each time the pointer or focus
/// reaches the element, so a shortcut changed in Settings shows without a restart.
/// </summary>
public static class ShortcutToolTip
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.RegisterAttached(
        "Label", typeof(string), typeof(ShortcutToolTip), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty ActionProperty = DependencyProperty.RegisterAttached(
        "Action", typeof(KeyboardShortcutAction), typeof(ShortcutToolTip), new PropertyMetadata(KeyboardShortcutAction.None, OnChanged));

    public static readonly DependencyProperty ModeProperty = DependencyProperty.RegisterAttached(
        "Mode", typeof(WinoApplicationMode), typeof(ShortcutToolTip), new PropertyMetadata(WinoApplicationMode.Mail, OnChanged));

    public static string GetLabel(UIElement element) => (string)element.GetValue(LabelProperty);
    public static void SetLabel(UIElement element, string value) => element.SetValue(LabelProperty, value);

    public static KeyboardShortcutAction GetAction(UIElement element) => (KeyboardShortcutAction)element.GetValue(ActionProperty);
    public static void SetAction(UIElement element, KeyboardShortcutAction value) => element.SetValue(ActionProperty, value);

    public static WinoApplicationMode GetMode(UIElement element) => (WinoApplicationMode)element.GetValue(ModeProperty);
    public static void SetMode(UIElement element, WinoApplicationMode value) => element.SetValue(ModeProperty, value);

    public static string Format(string label, string? shortcutText)
        => string.IsNullOrEmpty(shortcutText) || string.IsNullOrEmpty(label)
            ? label ?? string.Empty
            : string.Format(Translator.KeyboardShortcuts_ToolTipFormat, label, shortcutText);

    public static string? GetShortcutText(KeyboardShortcutAction action, WinoApplicationMode mode)
    {
        if (action == KeyboardShortcutAction.None)
            return null;

        var shortcutService = WinoApplication.Current.Services.GetService<IKeyboardShortcutService>();
        if (shortcutService is null)
            return null;

        var context = action == KeyboardShortcutAction.Send
            ? KeyboardShortcutInputContext.Compose
            : KeyboardShortcutInputContext.List;

        return new ContextFlyoutShortcutResolver(shortcutService).Resolve(action, mode, context)?.DisplayText;
    }

    public static string? GetShortcutText(MailOperation operation)
    {
        var shortcutService = WinoApplication.Current.Services.GetService<IKeyboardShortcutService>();
        return shortcutService is null ? null : new ContextFlyoutShortcutResolver(shortcutService).Resolve(operation)?.DisplayText;
    }

    [DynamicWindowsRuntimeCast(typeof(UIElement))]
    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
            return;

        element.PointerEntered -= Element_PointerEntered;
        element.GotFocus -= Element_GotFocus;
        element.PointerEntered += Element_PointerEntered;
        element.GotFocus += Element_GotFocus;

        Refresh(element);
    }

    [DynamicWindowsRuntimeCast(typeof(UIElement))]
    private static void Element_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is UIElement element)
            Refresh(element);
    }

    [DynamicWindowsRuntimeCast(typeof(UIElement))]
    private static void Element_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is UIElement element)
            Refresh(element);
    }

    [DynamicWindowsRuntimeCast(typeof(ToolTip))]
    private static void Refresh(UIElement element)
    {
        var label = GetLabel(element);
        if (string.IsNullOrEmpty(label))
            return;

        var shortcutText = GetShortcutText(GetAction(element), GetMode(element));
        var text = Format(label, shortcutText);

        if (ToolTipService.GetToolTip(element) is ToolTip toolTip)
        {
            if (!Equals(toolTip.Content, text))
                toolTip.Content = text;
        }
        else
        {
            ToolTipService.SetToolTip(element, new ToolTip { Content = text });
        }

        AutomationProperties.SetAcceleratorKey(element, shortcutText ?? string.Empty);
    }
}
