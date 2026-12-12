using Wino.Core.Domain;
using Wino.Core.Domain.Models.Organizations;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// Report to IT (Windows <c>ReportToOrganizationDialog</c>): lists exactly what the report sends to the organization (never
/// the message text), then the reason, Move to Junk and, when the organization has a report address, emailing the full
/// message. Cancel and Report, Report the default as on Windows.
/// </summary>
internal static class ReportToOrganizationDialog
{
    private const string Cancel = "cancel";
    private const string Send = "send";

    /// <summary>Main thread.</summary>
    public static async Task<ReportToOrganizationChoice?> PresentAsync(Gtk.Widget owner, ReportToOrganizationDialogModel model)
    {
        var details = BoxedList(model.Intro);
        foreach (var detail in model.DetailRows())
        {
            var row = Adw.ActionRow.New();
            row.SetUseMarkup(false);
            row.AddCssClass("property");
            row.SetTitle(detail.Label);
            row.SetSubtitle(detail.Value);
            row.SetSubtitleSelectable(true);
            WinoA11y.Label(row, detail.AccessibleName);
            details.Append(row);
        }

        var reasons = BoxedList(Translator.Business_Report_ReasonHeader);
        var phishing = Choice(reasons, Translator.Business_Report_Reason_Phishing, null);
        var spam = Choice(reasons, Translator.Business_Report_Reason_Spam, phishing);
        var other = Choice(reasons, Translator.Business_Report_Reason_Other, phishing);
        phishing.SetActive(true);
        var reasonHeader = Gtk.Label.New(Translator.Business_Report_ReasonHeader);
        reasonHeader.AddCssClass("heading");
        reasonHeader.SetXalign(0);

        var options = BoxedList(Translator.Business_Report_MoveToJunk);
        var moveToJunk = Choice(options, Translator.Business_Report_MoveToJunk, null, check: true);
        moveToJunk.SetActive(true);
        Gtk.CheckButton? alsoEmail = null;
        if (model.AlsoEmailText is { Length: > 0 } alsoEmailText) alsoEmail = Choice(options, alsoEmailText, null, check: true);

        var extra = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        extra.Append(details);
        extra.Append(reasonHeader);
        extra.Append(reasons);
        extra.Append(options);
        var scroll = Gtk.ScrolledWindow.New();
        scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroll.SetPropagateNaturalHeight(true);
        scroll.SetMaxContentHeight(420);
        scroll.SetChild(extra);

#if DEBUG
        Adw.AlertDialog? shown = null;
#endif
        var task = AlertPresenter.PresentAsync(owner, new AlertRequest(model.Title, model.Intro,
            [
                new AlertResponse(Cancel, Translator.Buttons_Cancel),
                new AlertResponse(Send, Translator.Business_Report_Send, Adw.ResponseAppearance.Suggested),
            ])
        {
            CloseResponse = Cancel,
            DefaultResponse = Send,
            ExtraChild = scroll,
            PreferWideLayout = true,
#if DEBUG
            Configured = dialog => shown = dialog,
#endif
        });
#if DEBUG
        var debug = Debug = shown is null ? null : new DebugHandle(shown, model, phishing, spam, other, moveToJunk, alsoEmail);
#endif
        string response;
        try { response = await task; }
        finally
        {
#if DEBUG
            if (ReferenceEquals(Debug, debug)) Debug = null;
#endif
        }
        if (response != Send) return null;
        var reason = spam.GetActive() ? OrganizationReportReasons.Spam
            : other.GetActive() ? OrganizationReportReasons.Other
            : OrganizationReportReasons.Phishing;
        return new ReportToOrganizationChoice(reason, alsoEmail?.GetActive() == true, moveToJunk.GetActive());
    }

    private static Gtk.ListBox BoxedList(string name)
    {
        var list = Gtk.ListBox.New();
        list.SetSelectionMode(Gtk.SelectionMode.None);
        list.AddCssClass("boxed-list");
        WinoA11y.Label(list, name);
        return list;
    }

    private static Gtk.CheckButton Choice(Gtk.ListBox list, string text, Gtk.CheckButton? group, bool check = false)
    {
        var button = Gtk.CheckButton.New();
        button.SetValign(Gtk.Align.Center);
        if (group is not null) button.SetGroup(group);
        WinoA11y.Label(button, text);
        var row = Adw.ActionRow.New();
        row.SetUseMarkup(false);
        row.SetTitle(text);
        row.AddPrefix(button);
        row.SetActivatableWidget(button);
        list.Append(row);
        return button;
    }

#if DEBUG
    /// <summary>The open Report to IT dialog, for the Debug action.</summary>
    internal static DebugHandle? Debug { get; private set; }

    internal sealed class DebugHandle(Adw.AlertDialog dialog, ReportToOrganizationDialogModel model, Gtk.CheckButton phishing, Gtk.CheckButton spam,
        Gtk.CheckButton other, Gtk.CheckButton moveToJunk, Gtk.CheckButton? alsoEmail)
    {
        public string Describe()
            => $"heading={model.Title}\nintro={model.Intro}\n" + string.Join("\n", model.DetailRows().Select(row => row.AccessibleName))
               + $"\nreason={(spam.GetActive() ? "spam" : other.GetActive() ? "other" : phishing.GetActive() ? "phishing" : "none")} junk={moveToJunk.GetActive()} "
               + $"alsoEmail={(alsoEmail is null ? "hidden" : alsoEmail.GetActive().ToString())} default={dialog.GetDefaultResponse()}";

        public void SetReason(string reason) => (reason switch { "spam" => spam, "other" => other, _ => phishing }).SetActive(true);

        public void SetMoveToJunk(bool active) => moveToJunk.SetActive(active);

        public void Respond(bool send)
        {
            if (!send)
            {
                dialog.Close();
                return;
            }
            var button = Infrastructure.Diagnostics.TriageDebugActions.FindButton(dialog, Translator.Business_Report_Send)
                ?? throw new InvalidOperationException("The dialog has no Report button.");
            button.Activate();
        }
    }
#endif
}
