using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Views.Account;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Dialogs;

/// <summary>
/// "Report to IT" (Windows ReportToOrganizationDialog): exactly what the organization's admins will see (never the
/// message text), the reason (Phishing, Spam, Something else) and the follow-ups (move to Junk, on by default; also
/// email the full message, off by default and only when the organization has a report address). Report is in the bar.
/// </summary>
internal sealed class ReportToOrganizationSheet : WinoAccountSheet<ReportToOrganizationChoice>
{
    private readonly List<(string Reason, WinoSettingsRow Row)> _reasons = [];
    private readonly UISwitch _moveToJunk = new() { On = true };
    private readonly UISwitch? _alsoEmail;
    private string _reason = OrganizationReportReasons.Phishing;

    public ReportToOrganizationSheet(ReportToOrganizationDialogModel model) : base(model.Title)
    {
        Primary.Title = Translator.Business_Report_Send;
        Controller.View!.AccessibilityIdentifier = "ReportToOrganizationSheet";

        AddRow(WinoStyle.Label(model.Intro, WinoStyle.Subheadline, WinoStyle.SecondaryText, 0));

        var details = new WinoSettingsGroup();
        foreach (var detail in model.DetailRows())
        {
            var value = WinoStyle.Label(detail.Value, WinoSettingsStyle.Footnote, WinoSettingsStyle.SecondaryLabel, 0);
            var row = new WinoSettingsRow(detail.Label) { Detail = value };
            row.IsAccessibilityElement = true;
            row.AccessibilityLabel = detail.AccessibleName;
            details.Add(row);
        }
        AddRow(details);

        var reasons = new WinoSettingsGroup(Translator.Business_Report_ReasonHeader);
        foreach (var (reason, title) in new[]
        {
            (OrganizationReportReasons.Phishing, Translator.Business_Report_Reason_Phishing),
            (OrganizationReportReasons.Spam, Translator.Business_Report_Reason_Spam),
            (OrganizationReportReasons.Other, Translator.Business_Report_Reason_Other),
        })
        {
            var row = new WinoSettingsRow(title) { IsChecked = reason == _reason, Activates = true };
            row.Activated += (_, _) => Choose(reason);
            _reasons.Add((reason, row));
            reasons.Add(row);
        }
        AddRow(reasons);

        var followUps = new WinoSettingsGroup();
        followUps.Add(SwitchRow(Translator.Business_Report_MoveToJunk, _moveToJunk));
        if (model.AlsoEmailText is { Length: > 0 } alsoEmail)
        {
            _alsoEmail = new UISwitch { On = false };
            followUps.Add(SwitchRow(alsoEmail, _alsoEmail));
        }
        AddRow(followUps);
    }

    protected override UIView? InitialResponder => null;

    protected override Task PrimaryAsync()
    {
        Finish(new ReportToOrganizationChoice(_reason, _alsoEmail?.On == true, _moveToJunk.On));
        return Task.CompletedTask;
    }

    private void Choose(string reason)
    {
        _reason = reason;
        foreach (var (candidate, row) in _reasons) row.IsChecked = candidate == reason;
    }

    private static WinoSettingsRow SwitchRow(string title, UISwitch control)
    {
        control.AccessibilityLabel = title;
        return new WinoSettingsRow(title) { Trailing = control };
    }
}
