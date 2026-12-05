using Android.Content;
using Android.Views;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;

namespace Wino.Mail.Android.Views.Mail;

/// <summary>
/// A message the server holds until its send time (Windows ServerScheduledSendBar): "Scheduled to send …" with Cancel
/// sending, and no other commands while it is shown.
/// </summary>
public sealed partial class MailReaderFragment
{
    private WinoInfoBar? _scheduledBar;

    private void BuildScheduledSend(View view, MailRenderingPageViewModel viewModel, IDispatcher dispatcher)
    {
        _scheduledBar = view.FindViewById<WinoInfoBar>(Resource.Id.reader_scheduled_bar);
        if (_scheduledBar is { } bar)
        {
            bar.Severity = WinoInfoBarSeverity.Informational;
            bar.Message = Translator.SendLater_ServerScheduledReaderMessage;
            bar.ActionTitle = Translator.SendLater_CancelSending;
            bar.IsClosable = false;
            var binding = Bindings.Own(new CommandBinding(viewModel.CancelServerScheduledSendCommand, static () => null,
                enabled => bar.IsActionEnabled = enabled, dispatcher, ReportError));
            EventHandler handler = (_, _) => binding.Execute();
            bar.ActionInvoked += handler;
            Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= handler));
            Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.ServerScheduledSendTitle), vm => vm.ServerScheduledSendTitle,
                title => bar.Title = title);
        }
        Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.IsServerScheduledSend), vm => vm.IsServerScheduledSend, scheduled =>
        {
            if (_scheduledBar is not null) _scheduledBar.IsOpen = scheduled;
            UpdateCommands();
        });
    }

    /// <summary>Hides every command surface (app bar overflow, bottom bar, reply button, the pane's command pill).</summary>
    private bool HideCommandsForScheduledSend(Context context)
    {
        bool scheduled = ViewModel?.IsServerScheduledSend == true;
        if (_compact)
        {
            if (scheduled) _toolbar?.Menu?.Clear();
            if (_bottomBar is not null) _bottomBar.Visibility = scheduled ? ViewStates.Gone : ViewStates.Visible;
            if (scheduled) _replyButton?.Hide();
        }
        else if (View?.FindViewById(Resource.Id.reader_command_scroll) is { } pill)
        {
            pill.Visibility = scheduled ? ViewStates.Gone : ViewStates.Visible;
        }
        return scheduled;
    }
}
