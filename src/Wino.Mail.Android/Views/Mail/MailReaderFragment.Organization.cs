using Android.Views;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;

namespace Wino.Mail.Android.Views.Mail;

/// <summary>
/// Wino Team and Wino Business warnings above the message (Windows FlaggedSenderBar, SafetyTipBar, ExternalSenderBar):
/// a sender the organization flagged, with Report to IT and Block sender; the strongest safety tip; and a sender outside
/// the company's domains. Report to IT shows while the organization takes reports. The bars stay hidden for everyone
/// else, since the shared ViewModel only sets them from an organization state.
/// </summary>
public sealed partial class MailReaderFragment
{
    private void BuildOrganizationBars(View view, MailRenderingPageViewModel viewModel, IDispatcher dispatcher)
    {
        if (view.FindViewById<WinoInfoBar>(Resource.Id.reader_flagged_sender_bar) is { } flagged)
        {
            Prepare(flagged, WinoInfoBarSeverity.Error, Translator.Business_FlaggedSender_Title, viewModel, dispatcher, report: true);
            var block = SettingsBinder.CreateButton(view.Context!, Translator.MailOperation_BlockSender);
            var blockBinding = Bindings.Own(new CommandBinding(viewModel.BlockFlaggedSenderCommand, static () => null,
                enabled => block.Enabled = enabled, dispatcher, ReportError));
            block.Click += (_, _) => blockBinding.Execute();
            var row = new global::Android.Widget.LinearLayout(view.Context) { Orientation = global::Android.Widget.Orientation.Horizontal };
            row.AddView(block);
            flagged.Content = row;
            Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.CanBlockFlaggedSender), vm => vm.CanBlockFlaggedSender,
                can => block.Visibility = can ? ViewStates.Visible : ViewStates.Gone);
            Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.FlaggedSenderText), vm => vm.FlaggedSenderText, text => flagged.Message = text);
            Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.IsFlaggedSender), vm => vm.IsFlaggedSender, open => flagged.IsOpen = open);
        }
        if (view.FindViewById<WinoInfoBar>(Resource.Id.reader_safety_tip_bar) is { } tip)
        {
            Prepare(tip, WinoInfoBarSeverity.Warning, Translator.Business_SafetyTip_Title, viewModel, dispatcher, report: true);
            Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.SafetyTipText), vm => vm.SafetyTipText, text => tip.Message = text);
            Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.HasSafetyTip), vm => vm.HasSafetyTip, open => tip.IsOpen = open);
        }
        if (view.FindViewById<WinoInfoBar>(Resource.Id.reader_external_sender_bar) is { } external)
        {
            Prepare(external, WinoInfoBarSeverity.Warning, Translator.Business_ExternalSenderTitle, viewModel, dispatcher, report: true);
            Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.ExternalSenderText), vm => vm.ExternalSenderText, text => external.Message = text);
            Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.IsExternalSender), vm => vm.IsExternalSender, open => external.IsOpen = open);
        }
    }

    /// <summary>A bar that is not closable, with Report to IT as its action while the organization takes reports.</summary>
    private void Prepare(WinoInfoBar bar, WinoInfoBarSeverity severity, string title, MailRenderingPageViewModel viewModel, IDispatcher dispatcher, bool report)
    {
        bar.Severity = severity;
        bar.Title = title;
        bar.IsClosable = false;
        if (!report) return;
        var binding = Bindings.Own(new CommandBinding(viewModel.ReportToOrganizationCommand, static () => null,
            enabled => bar.IsActionEnabled = enabled, dispatcher, ReportError));
        EventHandler handler = (_, _) => binding.Execute();
        bar.ActionInvoked += handler;
        Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= handler));
        Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.CanReportToOrganization), vm => vm.CanReportToOrganization,
            can => bar.ActionTitle = can ? Translator.MailOperation_ReportToOrganization : null);
    }
}
