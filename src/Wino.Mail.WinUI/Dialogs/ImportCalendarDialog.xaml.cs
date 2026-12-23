using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain.Models.Calendar;

namespace Wino.Mail.WinUI.Dialogs;

public sealed partial class ImportCalendarDialog : ContentDialog
{
    public ImportCalendarDialog(string suggestedName)
    {
        InitializeComponent();

        NameTextBox.Text = suggestedName;
        Refresh();
    }

    /// <summary>The chosen name and access, or null when the dialog was cancelled.</summary>
    public CalendarFileImportChoice? Result { get; private set; }

    private void Refresh() => IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(NameTextBox.Text);

    private void NameChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void ImportClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        => Result = new CalendarFileImportChoice(NameTextBox.Text.Trim(), AllowChangesToggle.IsOn);
}
