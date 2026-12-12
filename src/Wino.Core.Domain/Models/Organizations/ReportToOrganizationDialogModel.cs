#nullable enable
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// What the Report to IT dialog lists before anything is sent: the exact details the organization's admins will see.
/// The message text is never part of it.
/// </summary>
/// <param name="ReportAddress">Where the full message can also be emailed; null when the organization has no address.</param>
/// <param name="Warnings">The safety warnings the reader showed, in plain words; they are sent with the report.</param>
/// <param name="HasPracticeLink">The message carries a practice-email link, which is sent so the report counts.</param>
public sealed record ReportToOrganizationDialogModel(
    string OrganizationName,
    string Sender,
    string Subject,
    string Received,
    string Verification,
    IReadOnlyList<string> LinkDomains,
    IReadOnlyList<string> AttachmentNames,
    string? ReportAddress,
    IReadOnlyList<string>? Warnings = null,
    bool HasPracticeLink = false)
{
    public string Title => string.Format(Translator.Business_Report_DialogTitle, OrganizationName);

    public string Intro => string.Format(Translator.Business_Report_DialogIntro, OrganizationName);

    /// <summary>"Also email the full message to {address}"; empty when the organization has no address.</summary>
    public string AlsoEmailText => string.IsNullOrWhiteSpace(ReportAddress) ? string.Empty : string.Format(Translator.Business_Report_AlsoEmail, ReportAddress);

    /// <summary>The label and value rows the dialog lists, in order.</summary>
    public List<ReportToOrganizationDetailRow> DetailRows()
    {
        var rows = new List<ReportToOrganizationDetailRow>
        {
            new(Translator.Business_Report_Sender, Sender),
            new(Translator.Business_Report_SubjectLabel, Subject),
            new(Translator.Business_Report_Received, Received),
            new(Translator.Business_Report_Verification, Verification),
            new(Translator.Business_Report_Links, JoinOrNone(LinkDomains)),
            new(Translator.Business_Report_Attachments, JoinOrNone(AttachmentNames)),
        };

        if (Warnings is { Count: > 0 } warnings)
            rows.Add(new(Translator.Business_Report_Warnings, string.Join(", ", warnings)));

        if (HasPracticeLink)
            rows.Add(new(Translator.Business_Report_PracticeLink, Translator.Business_Report_PracticeLinkValue));

        rows.Add(new(Translator.Business_Report_Fingerprint, Translator.Business_Report_FingerprintValue));
        return rows;
    }

    private static string JoinOrNone(IReadOnlyList<string> values)
        => values.Count == 0 ? Translator.Business_Report_None : string.Join(", ", values);
}

/// <param name="Label">What the detail is ("Sender").</param>
/// <param name="Value">What is sent; screen readers read it as "Label: Value".</param>
public sealed record ReportToOrganizationDetailRow(string Label, string Value)
{
    public string AccessibleName => $"{Label}: {Value}";
}

/// <param name="Reason">One of <see cref="OrganizationReportReasons"/>.</param>
public sealed record ReportToOrganizationChoice(string Reason, bool AlsoEmailFullMessage, bool MoveToJunk);
