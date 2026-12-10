using System.Globalization;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Infrastructure;

/// <summary>
/// The reader and composer dialogs of the native renderer (Windows ActionCardOpenDialog, DraftCheckDialog,
/// PictureDescriptionDialog and PictureResizeDialog; macOS <c>AppKitDialogService.Rendering</c>): alerts for the card
/// question and the checks before sending, forms for the picture description and size.
/// </summary>
internal sealed partial class GtkDialogService
{
    private const int MaximumPictureSide = 4000;
    private const string SendAnyway = "send";

    public async Task<ActionCardOpenConfirmation> ShowActionCardOpenConfirmationAsync(string actionName, string senderName, Uri address)
    {
        Gtk.CheckButton? dontAskAgain = null;
        var response = await PresentAsync(owner =>
        {
            var host = address.IsAbsoluteUri ? address.IdnHost : address.OriginalString;
            var path = address.IsAbsoluteUri ? address.PathAndQuery + address.Fragment : string.Empty;
            var addressLabel = Gtk.Label.New($"{host}{path}");
            addressLabel.AddCssClass("monospace");
            addressLabel.SetWrap(true);
            addressLabel.SetWrapMode(Pango.WrapMode.WordChar);
            addressLabel.SetSelectable(true);
            addressLabel.SetXalign(0);
            var check = dontAskAgain = Gtk.CheckButton.NewWithLabel(Translator.ActionCardOpenDialog_DontAskAgain);
            var extra = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
            extra.Append(addressLabel);
            extra.Append(check);
            return AlertPresenter.PresentAsync(owner, new AlertRequest(
                string.Format(CultureInfo.CurrentCulture, Translator.ActionCardOpenDialog_TitleFormat, actionName),
                string.Format(CultureInfo.CurrentCulture, Translator.ActionCardOpenDialog_MessageFormat, senderName),
                [
                    new AlertResponse(Cancel, Translator.Buttons_Cancel),
                    new AlertResponse(Primary, Translator.Buttons_Open, Adw.ResponseAppearance.Suggested),
                ])
            {
                CloseResponse = Cancel,
                DefaultResponse = Cancel,
                ExtraChild = extra,
            });
        }, Cancel);

        var confirmed = response == Primary;
        var remember = false;
        if (confirmed && dontAskAgain is { } box) await dispatcher.ExecuteOnUIThread(() => remember = box.GetActive());
        return new ActionCardOpenConfirmation(confirmed, remember);
    }

    public Task<DraftCheckDialogResult> ShowDraftCheckDialogAsync(IReadOnlyList<DraftCheckIssueItem> issues)
        => PresentAsync(owner => DraftCheckAsync(owner, issues), new DraftCheckDialogResult(DraftCheckDialogChoice.GoBack));

    public Task<string?> ShowPictureDescriptionDialogAsync(string? currentDescription) => PresentAsync<string?>(async owner =>
    {
        var form = new FormDialog(Translator.PictureDescriptionDialog_Title, Translator.PictureDescriptionDialog_Message, Translator.Buttons_Save)
        {
            ContentWidth = 460
        };
        var text = Gtk.TextView.New();
        text.SetWrapMode(Gtk.WrapMode.WordChar);
        text.SetAcceptsTab(false);
        text.SetTopMargin(8);
        text.SetBottomMargin(8);
        text.SetLeftMargin(8);
        text.SetRightMargin(8);
        text.GetBuffer().SetText(currentDescription ?? string.Empty, -1);
        WinoA11y.Label(text, Translator.PictureDescriptionDialog_Title);
        text.SetTooltipText(Translator.PictureDescriptionDialog_Placeholder);
        var scroll = Gtk.ScrolledWindow.New();
        scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroll.SetMinContentHeight(96);
        scroll.SetChild(text);
        var frame = Gtk.Frame.New(null);
        frame.SetChild(scroll);
        form.Add(frame);
        form.SetInitialFocus(text);
        if (!await form.PresentAsync(owner)) return null;
        var buffer = text.GetBuffer();
        buffer.GetBounds(out var start, out var end);
        return buffer.GetText(start, end, false).Trim();
    }, null);

    public Task<PictureSize?> ShowPictureResizeDialogAsync(PictureSize currentSize) => PresentAsync<PictureSize?>(async owner =>
    {
        var form = new FormDialog(Translator.ImageResizeDialog_Title, null, Translator.ImageResizeDialog_Apply) { ContentWidth = 360 };
        var group = form.AddGroup();
        var width = PictureSide(group, Translator.ImageResizeDialog_Width, currentSize.Width);
        var height = PictureSide(group, Translator.ImageResizeDialog_Height, currentSize.Height);
        var keepProportions = Adw.SwitchRow.New();
        keepProportions.SetUseMarkup(false);
        keepProportions.SetTitle(Translator.ImageResizeDialog_KeepProportions);
        keepProportions.SetActive(true);
        group.Add(keepProportions);

        var ratio = currentSize.Height > 0 ? (double)currentSize.Width / currentSize.Height : 1;
        var syncing = false;
        void Follow(Gtk.SpinButton changed, Gtk.SpinButton other, Func<double, double> convert)
        {
            if (syncing || !keepProportions.GetActive()) return;
            syncing = true;
            other.SetValue(Math.Clamp(Math.Round(convert(changed.GetValue())), 1, MaximumPictureSide));
            syncing = false;
        }
        form.Own(GtkSignals.Connect<Gtk.SpinButton>(h => width.OnValueChanged += h, h => width.OnValueChanged -= h, (_, _) => Follow(width, height, value => value / ratio)));
        form.Own(GtkSignals.Connect<Gtk.SpinButton>(h => height.OnValueChanged += h, h => height.OnValueChanged -= h, (_, _) => Follow(height, width, value => value * ratio)));
        form.SetInitialFocus(width);

        if (!await form.PresentAsync(owner)) return null;
        width.Update();
        height.Update();
        return new PictureSize(width.GetValueAsInt(), height.GetValueAsInt());
    }, null);

    private static async Task<DraftCheckDialogResult> DraftCheckAsync(Gtk.Window owner, IReadOnlyList<DraftCheckIssueItem> issues)
    {
        DraftCheckDialogResult? choice = null;
        Adw.AlertDialog? alert = null;
        var subscriptions = new List<IDisposable>();
        var list = Gtk.ListBox.New();
        list.SetSelectionMode(Gtk.SelectionMode.None);
        list.AddCssClass("boxed-list");

        void Choose(int index, DraftCheckIssueAction action)
        {
            choice = new DraftCheckDialogResult(DraftCheckDialogChoice.IssueAction, index, action);
            alert?.Close();
        }

        Gtk.Button IssueButton(string title, bool visible, int index, DraftCheckIssueAction action)
        {
            var button = Gtk.Button.NewWithLabel(title);
            button.SetValign(Gtk.Align.Center);
            button.SetVisible(visible);
            subscriptions.Add(GtkSignals.OnClicked(button, () => Choose(index, action)));
            return button;
        }

        for (var index = 0; index < issues.Count; index++)
        {
            var issue = issues[index];
            var row = Adw.ActionRow.New();
            row.SetUseMarkup(false);
            row.SetTitle(issue.Title);
            row.SetSubtitle(issue.Detail);
            row.SetSubtitleLines(0);
            row.AddSuffix(IssueButton(Translator.DraftCheckDialog_Show, issue.CanShow, index, DraftCheckIssueAction.Show));
            row.AddSuffix(IssueButton(Translator.DraftCheckDialog_Describe, issue.CanDescribe, index, DraftCheckIssueAction.Describe));
            row.AddSuffix(IssueButton(Translator.DraftCheckDialog_NotNeeded, issue.CanMarkNotNeeded, index, DraftCheckIssueAction.NotNeeded));
            row.AddSuffix(IssueButton(Translator.DraftCheckDialog_Fix, issue.CanFix, index, DraftCheckIssueAction.Fix));
            var attach = IssueButton(Translator.DraftCheckDialog_AttachFiles, issue.CanAttach, index, DraftCheckIssueAction.Attach);
            attach.AddCssClass("suggested-action");
            row.AddSuffix(attach);
            list.Append(row);
        }

        try
        {
            var response = await AlertPresenter.PresentAsync(owner, new AlertRequest(
                Translator.DraftCheckDialog_Title,
                issues.Count == 1
                    ? Translator.DraftCheckDialog_MessageOne
                    : string.Format(CultureInfo.CurrentCulture, Translator.DraftCheckDialog_MessageFormat, issues.Count),
                [
                    new AlertResponse(SendAnyway, Translator.DraftCheckDialog_SendAnyway),
                    new AlertResponse(Primary, Translator.DraftCheckDialog_GoBack, Adw.ResponseAppearance.Suggested),
                ])
            {
                CloseResponse = Primary,
                DefaultResponse = Primary,
                ExtraChild = list,
                PreferWideLayout = true,
                Configured = dialog => alert = dialog,
            });

            return choice ?? new DraftCheckDialogResult(response == SendAnyway ? DraftCheckDialogChoice.SendAnyway : DraftCheckDialogChoice.GoBack);
        }
        finally
        {
            foreach (var subscription in subscriptions) subscription.Dispose();
        }
    }

    private static Gtk.SpinButton PictureSide(Adw.PreferencesGroup group, string title, int value)
    {
        var row = Adw.ActionRow.New();
        row.SetUseMarkup(false);
        row.SetTitle(title);
        var spin = Gtk.SpinButton.NewWithRange(1, MaximumPictureSide, 1);
        spin.SetValue(Math.Clamp(value, 1, MaximumPictureSide));
        spin.SetNumeric(true);
        spin.SetValign(Gtk.Align.Center);
        WinoA11y.Label(spin, title);
        row.AddSuffix(spin);
        row.SetActivatableWidget(spin);
        group.Add(row);
        return spin;
    }
}
