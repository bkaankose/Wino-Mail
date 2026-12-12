using Android.Views;
using Android.Widget;
using Google.Android.Material.CheckBox;
using Google.Android.Material.RadioButton;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.Controls.Android.Common;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Infrastructure;

/// <summary>
/// Wino Business reader dialogs: Report to IT (Windows ReportToOrganizationDialog), which lists exactly what the report
/// sends and asks for the reason and the follow-ups, and the link check's warning in the open-link confirmation.
/// </summary>
public sealed partial class AndroidDialogService
{
    public Task<ReportToOrganizationChoice?> ShowReportToOrganizationDialogAsync(ReportToOrganizationDialogModel model)
        => FormAsync<ReportToOrganizationChoice?>(activity =>
        {
            var form = new AndroidFormDialog<ReportToOrganizationChoice?>(activity, model.Title, null, Translator.Business_Report_Send);
            form.AddText(model.Intro);

            // What leaves the device: one label and value per row.
            var details = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            foreach (var row in model.DetailRows())
            {
                var label = WinoTokens.Style(new TextView(activity) { Text = row.Label }, WinoTextStyle.Caption);
                label.SetTextColor(WinoColors.SecondaryText(activity));
                var value = WinoTokens.Style(new TextView(activity) { Text = row.Value, ContentDescription = row.AccessibleName }, WinoTextStyle.Body);
                value.SetTextIsSelectable(true);
                label.ImportantForAccessibility = ImportantForAccessibility.No;
                details.AddView(label, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                {
                    TopMargin = details.ChildCount == 0 ? 0 : WinoTokens.Px(activity, Resource.Dimension.wino_space_s)
                });
                details.AddView(value);
            }
            form.Add(details);

            form.Add(WinoTokens.Style(new TextView(activity) { Text = Translator.Business_Report_ReasonHeader }, WinoTextStyle.BodyStrong));
            var reasons = new RadioGroup(activity) { Orientation = Orientation.Vertical };
            MaterialRadioButton Reason(string text)
            {
                var button = new MaterialRadioButton(activity) { Text = text, Id = View.GenerateViewId() };
                reasons.AddView(button);
                return button;
            }
            var phishing = Reason(Translator.Business_Report_Reason_Phishing);
            var spam = Reason(Translator.Business_Report_Reason_Spam);
            var other = Reason(Translator.Business_Report_Reason_Other);
            reasons.Check(phishing.Id);
            form.Add(reasons, Resource.Dimension.wino_space_2xs);

            var moveToJunk = form.Add(new MaterialCheckBox(activity) { Text = Translator.Business_Report_MoveToJunk, Checked = true });
            MaterialCheckBox? alsoEmail = model.AlsoEmailText is { Length: > 0 } alsoEmailText
                ? form.Add(new MaterialCheckBox(activity) { Text = alsoEmailText, Checked = false }, Resource.Dimension.wino_space_2xs)
                : null;

            form.Primary = () =>
            {
                form.Finish(new ReportToOrganizationChoice(
                    spam.Checked ? OrganizationReportReasons.Spam : other.Checked ? OrganizationReportReasons.Other : OrganizationReportReasons.Phishing,
                    alsoEmail?.Checked == true,
                    moveToJunk.Checked));
                return Task.CompletedTask;
            };
            return form;
        }, null);

    /// <summary>The link check found something (another site than the text names, a look-alike domain, a bare IP address).</summary>
    public async Task<bool> ShowOpenLinkConfirmationAsync(string? linkText, Uri originalUri, Uri cleanedUri, int removedParameterCount, string? browserName, string? warning)
    {
        if (string.IsNullOrWhiteSpace(warning))
            return await ShowOpenLinkConfirmationAsync(linkText, originalUri, cleanedUri, removedParameterCount, browserName);

        return await AlertAsync(Translator.OpenLinkDialog_Title,
            Wino.Core.Domain.Models.Reader.OpenLinkConfirmationText.GetMessage(linkText, cleanedUri, removedParameterCount, browserName),
            Translator.OpenLinkDialog_OpenLink, Translator.Buttons_Cancel,
            content: context =>
            {
                var body = Body(context);
                body.AddView(new WinoInfoBar(context) { Severity = WinoInfoBarSeverity.Warning, Message = warning, IsClosable = false, IsOpen = true });
                return body;
            }) == 0;
    }
}
