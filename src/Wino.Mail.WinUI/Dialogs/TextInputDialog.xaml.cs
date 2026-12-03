using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Wino.Mail.WinUI.Dialogs;

public sealed partial class TextInputDialog : ContentDialog
{
    public bool? HasInput { get; set; }

    public string CurrentInput
    {
        get { return (string)GetValue(CurrentInputProperty); }
        set { SetValue(CurrentInputProperty, value); }
    }

    public static readonly DependencyProperty CurrentInputProperty = DependencyProperty.Register(nameof(CurrentInput), typeof(string), typeof(TextInputDialog), new PropertyMetadata(string.Empty));

    public TextInputDialog()
    {
        InitializeComponent();
    }

    /// <summary>Shows the prompt above the text box and names the text box by it, or by the title when there is none.</summary>
    public void SetDescription(string description)
    {
        DialogDescription.Text = description;

        var name = string.IsNullOrWhiteSpace(description) ? Title as string : description;
        AutomationProperties.SetName(FolderTextBox, name ?? string.Empty);
    }

    public void SetPrimaryButtonText(string text)
    {
        PrimaryButtonText = text;
    }

    private void CancelClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        Hide();
    }

    private void UpdateOrCreateClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        HasInput = true;

        Hide();
    }
}
