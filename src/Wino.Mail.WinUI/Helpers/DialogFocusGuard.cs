using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Wino.Mail.WinUI.Helpers;

/// <summary>
/// Keeps keyboard focus off the dialog itself while it is open. WinUI focuses the dialog when it opens on some
/// occasions and Tab stops on it once per cycle; the dialog has no name of its own there, so screen readers say
/// nothing. Focus goes to the default button, or to the first or last control for Tab and Shift+Tab, instead.
/// </summary>
internal sealed partial class DialogFocusGuard : IDisposable
{
    private readonly ContentDialog _dialog;

    private DialogFocusGuard(ContentDialog dialog)
    {
        _dialog = dialog;
        FocusManager.GettingFocus += FocusManagerGettingFocus;
    }

    public static DialogFocusGuard Attach(ContentDialog dialog) => new(dialog);

    public void Dispose() => FocusManager.GettingFocus -= FocusManagerGettingFocus;

    private void FocusManagerGettingFocus(object? sender, GettingFocusEventArgs args)
    {
        // The dialog itself, or the popup that hosts it.
        if (args.NewFocusedElement is not { } next || !KeyboardFocusRecovery.IsWithin(_dialog, next))
            return;

        var target = args.Direction switch
        {
            FocusNavigationDirection.Next => FocusManager.FindFirstFocusableElement(_dialog),
            FocusNavigationDirection.Previous => FocusManager.FindLastFocusableElement(_dialog),
            _ => FindDefaultButton() ?? FocusManager.FindFirstFocusableElement(_dialog)
        };

        if (target is not null && !ReferenceEquals(target, next))
            args.TrySetNewFocusedElement(target);
    }

    private Button? FindDefaultButton()
    {
        var name = _dialog.DefaultButton switch
        {
            ContentDialogButton.Primary => "PrimaryButton",
            ContentDialogButton.Secondary => "SecondaryButton",
            ContentDialogButton.Close => "CloseButton",
            _ => null
        };

        return name is not null
            && WinoVisualTreeHelper.GetChildObject<Button>(_dialog, name) is { Visibility: Visibility.Visible, IsEnabled: true } button
            ? button
            : null;
    }
}
