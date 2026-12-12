using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Organizations;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Dialogs;

/// <summary>
/// "Report to IT" (Windows ReportToOrganizationDialog): exactly what the organization's admins will see (never the
/// message text), the reason, Move to Junk, and, when the organization has an address, also emailing the full message.
/// </summary>
internal static class ReportToOrganizationSheet
{
    /// <summary>The user's choice, or null when cancelled. Main thread.</summary>
    public static async Task<ReportToOrganizationChoice?> PresentAsync(NSWindow owner, ReportToOrganizationDialogModel model)
    {
        var form = new FormSheet(model.Title, model.Intro, Translator.Business_Report_Send, 480);
        foreach (var row in model.DetailRows())
        {
            var value = WinoStyle.Label(row.Value, WinoStyle.Body, WinoStyle.PrimaryText, 0);
            value.Selectable = true;
            value.PreferredMaxLayoutWidth = 300;
            WinoAccessibility.Label(value, row.AccessibleName);
            form.AddRow(row.Label, value);
        }

        var phishing = Radio(Translator.Business_Report_Reason_Phishing, true);
        var spam = Radio(Translator.Business_Report_Reason_Spam, false);
        var other = Radio(Translator.Business_Report_Reason_Other, false);
        var reasons = WinoLayout.VStack(4, phishing, spam, other);
        reasons.Alignment = NSLayoutAttribute.Leading;
        WinoAccessibility.Label(reasons, Translator.Business_Report_ReasonHeader);
        foreach (var radio in new[] { phishing, spam, other })
            radio.Activated += (_, _) =>
            {
                foreach (var item in new[] { phishing, spam, other }) item.State = ReferenceEquals(item, radio) ? NSCellStateValue.On : NSCellStateValue.Off;
            };
        form.AddRow(Translator.Business_Report_ReasonHeader, reasons);

        var moveToJunk = Check(Translator.Business_Report_MoveToJunk, true);
        form.AddRow(null, moveToJunk);
        NSButton? alsoEmail = null;
        if (model.AlsoEmailText.Length > 0)
        {
            alsoEmail = Check(model.AlsoEmailText, false);
            form.AddRow(null, alsoEmail);
        }

        if (!await form.PresentAsync(owner)) return null;
        var reason = spam.State == NSCellStateValue.On ? OrganizationReportReasons.Spam
            : other.State == NSCellStateValue.On ? OrganizationReportReasons.Other
            : OrganizationReportReasons.Phishing;
        return new ReportToOrganizationChoice(reason, alsoEmail?.State == NSCellStateValue.On, moveToJunk.State == NSCellStateValue.On);
    }

    private static NSButton Radio(string title, bool on)
    {
        var button = new NSButton { Title = title, State = on ? NSCellStateValue.On : NSCellStateValue.Off, TranslatesAutoresizingMaskIntoConstraints = false };
        button.SetButtonType(NSButtonType.Radio);
        return button;
    }

    private static NSButton Check(string title, bool on)
    {
        var button = new NSButton { Title = title, State = on ? NSCellStateValue.On : NSCellStateValue.Off, TranslatesAutoresizingMaskIntoConstraints = false };
        button.SetButtonType(NSButtonType.Switch);
        return button;
    }
}
