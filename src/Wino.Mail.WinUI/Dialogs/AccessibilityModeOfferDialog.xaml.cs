using Microsoft.UI.Xaml.Controls;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>The one-time offer to turn Accessibility mode on while a screen reader runs.</summary>
public sealed partial class AccessibilityModeOfferDialog : ContentDialog
{
    public AccessibilityModeOfferDialog()
    {
        InitializeComponent();
    }
}
