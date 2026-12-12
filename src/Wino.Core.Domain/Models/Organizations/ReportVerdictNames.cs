#nullable enable
namespace Wino.Core.Domain.Models.Organizations;

/// <summary>Display names for <see cref="OrganizationReportVerdicts"/>; no verdict reads "Waiting for review".</summary>
public static class ReportVerdictNames
{
    public static string For(string? verdict) => verdict switch
    {
        OrganizationReportVerdicts.Phishing => Translator.Business_Report_Verdict_Phishing,
        OrganizationReportVerdicts.Spam => Translator.Business_Report_Verdict_Spam,
        OrganizationReportVerdicts.Safe => Translator.Business_Report_Verdict_Safe,
        OrganizationReportVerdicts.Simulation => Translator.Business_Report_Verdict_Practice,
        _ => Translator.Business_Report_Verdict_Waiting
    };
}
