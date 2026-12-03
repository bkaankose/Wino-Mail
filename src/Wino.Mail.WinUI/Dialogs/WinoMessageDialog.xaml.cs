using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinRT;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>
/// Message, confirmation and multi-choice prompts. The icon, text and optional "don't ask again"
/// check box come from <see cref="CustomMessageDialogInformationContainer"/>; the caller only names the buttons.
/// </summary>
public sealed partial class WinoMessageDialog : ContentDialog
{
    public CustomMessageDialogInformationContainer Information { get; }

    public WinoMessageDialog(CustomMessageDialogInformationContainer information,
                             string primaryButtonText,
                             string secondaryButtonText = "",
                             string closeButtonText = "",
                             ContentDialogButton defaultButton = ContentDialogButton.Primary)
    {
        InitializeComponent();

        Information = information;
        Content = information;
        PrimaryButtonText = primaryButtonText;
        SecondaryButtonText = secondaryButtonText;
        CloseButtonText = closeButtonText;
        DefaultButton = defaultButton;

        // The content template draws the title, so the dialog's own title is hidden. It is still set: it names the
        // dialog for screen readers. Without it they read the content's class name, and a name set through
        // AutomationProperties is read a second time as a group.
        Title = information.Title;
    }

    // With only text in the content, the dialog would focus itself and screen readers would read nothing.
    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void DialogOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        var defaultPart = DefaultButton switch
        {
            ContentDialogButton.Secondary => "SecondaryButton",
            ContentDialogButton.Close => "CloseButton",
            _ => "PrimaryButton"
        };

        foreach (var part in new[] { defaultPart, "PrimaryButton", "SecondaryButton", "CloseButton" })
        {
            if (GetTemplateChild(part) is Button { Visibility: Visibility.Visible } button && button.Focus(FocusState.Programmatic))
                return;
        }
    }
}
