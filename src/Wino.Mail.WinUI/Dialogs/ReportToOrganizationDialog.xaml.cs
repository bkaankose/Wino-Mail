using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>
/// Lists exactly what a report of suspicious mail sends to the organization (never the message text) and asks for the
/// reason and the follow-ups.
/// </summary>
public sealed partial class ReportToOrganizationDialog : ContentDialog
{
    public ReportToOrganizationDialog(ReportToOrganizationDialogModel model)
    {
        InitializeComponent();

        Title = model.Title;
        IntroText.Text = model.Intro;

        foreach (var detail in model.DetailRows())
            AddDetail(detail);

        if (model.AlsoEmailText is { Length: > 0 } alsoEmail)
        {
            AlsoEmailCheckBox.Content = alsoEmail;
            AlsoEmailCheckBox.Visibility = Visibility.Visible;
        }
    }

    public ReportToOrganizationChoice Choice => new(
        SpamReason.IsChecked == true ? OrganizationReportReasons.Spam
            : OtherReason.IsChecked == true ? OrganizationReportReasons.Other
            : OrganizationReportReasons.Phishing,
        AlsoEmailCheckBox.Visibility == Visibility.Visible && AlsoEmailCheckBox.IsChecked == true,
        MoveToJunkCheckBox.IsChecked == true);

    private void AddDetail(ReportToOrganizationDetailRow detail)
    {
        var row = DetailsGrid.RowDefinitions.Count;
        DetailsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var labelText = new TextBlock
        {
            Text = detail.Label,
            Opacity = 0.72
        };
        Grid.SetRow(labelText, row);

        var valueText = new TextBlock
        {
            Text = detail.Value,
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(valueText, row);
        Grid.SetColumn(valueText, 1);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(valueText, detail.AccessibleName);

        DetailsGrid.Children.Add(labelText);
        DetailsGrid.Children.Add(valueText);
    }
}
