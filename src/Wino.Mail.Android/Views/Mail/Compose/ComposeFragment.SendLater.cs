using Android.Views;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.ViewModels;
using PopupMenu = AndroidX.AppCompat.Widget.PopupMenu;

namespace Wino.Mail.Android.Views.Mail.Compose;

/// <summary>
/// Send later (Windows ComposePage send split button and ScheduledSendInfoBar): a long press on Send and More offer
/// Send later; the scheduled-send bar shows the time, or the failure, with Cancel.
/// </summary>
public sealed partial class ComposeFragment
{
    private const int SendLaterId = 1;
    private const int MoreSendLater = 7;

    private WinoInfoBar? _scheduledSend;

    private void BuildSendLater(View view, ComposePageViewModel viewModel, IDispatcher dispatcher)
    {
        if (_send is { } send)
        {
            EventHandler<View.LongClickEventArgs> longClick = (_, args) =>
            {
                args.Handled = ShowSendMenu(send);
            };
            send.LongClick += longClick;
            Bindings.Own(new ActionDisposable(() => send.LongClick -= longClick));
        }

        _scheduledSend = view.FindViewById<WinoInfoBar>(Resource.Id.compose_scheduled_send);
        if (_scheduledSend is { } bar)
        {
            bar.ActionTitle = Translator.SendLater_CancelSchedule;
            bar.IsClosable = false;
            bar.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
            EventHandler cancel = (_, _) =>
            {
                if (viewModel.CancelScheduledSendCommand.CanExecute(null)) Observe(viewModel.CancelScheduledSendCommand.ExecuteAsync(null));
            };
            bar.ActionInvoked += cancel;
            Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= cancel));
        }

        Bind(viewModel, dispatcher, nameof(viewModel.IsSendScheduled), vm => vm.IsSendScheduled, _ => UpdateScheduledSendBar());
        Bind(viewModel, dispatcher, nameof(viewModel.IsScheduledSendFailed), vm => vm.IsScheduledSendFailed, _ => UpdateScheduledSendBar());
        Bind(viewModel, dispatcher, nameof(viewModel.ScheduledSendInfoTitle), vm => vm.ScheduledSendInfoTitle, _ => UpdateScheduledSendBar());
        Bind(viewModel, dispatcher, nameof(viewModel.ScheduledSendInfoMessage), vm => vm.ScheduledSendInfoMessage, _ => UpdateScheduledSendBar());
    }

    private void UpdateScheduledSendBar()
    {
        if (_scheduledSend is not { } bar || ViewModel is not { } viewModel) return;
        bar.Severity = viewModel.IsScheduledSendFailed ? WinoInfoBarSeverity.Warning : WinoInfoBarSeverity.Informational;
        bar.Title = viewModel.ScheduledSendInfoTitle;
        bar.Message = viewModel.ScheduledSendInfoMessage;
        var visible = viewModel.IsSendScheduled ? ViewStates.Visible : ViewStates.Gone;
        if (bar.Visibility != visible) bar.Visibility = visible;
    }

    private bool CanSendLater => !IsUpload && ViewModel is { } viewModel && viewModel.SendLaterCommand.CanExecute(null);

    /// <summary>The menu a long press on Send opens (the Windows split button's flyout).</summary>
    private bool ShowSendMenu(View anchor)
    {
        if (!CanSendLater || anchor.Context is not { } context) return false;
        var popup = new PopupMenu(context, anchor);
        popup.Menu.Add(0, SendLaterId, 0, Translator.Buttons_SendLater);
        popup.MenuItemClick += (_, args) =>
        {
            if (args.Item?.ItemId == SendLaterId) Observe(SendLaterAsync());
        };
        popup.Show();
        return true;
    }

    private async Task SendLaterAsync()
    {
        if (ViewModel is not { } viewModel) return;
        await SyncAllRecipientsAsync();
        if (viewModel.SendLaterCommand.CanExecute(null)) await viewModel.SendLaterCommand.ExecuteAsync(null);
    }

    private void AddSendLaterItem(IMenu menu, int order)
    {
        if (!IsUpload) menu.Add(0, MoreSendLater, order, Translator.Buttons_SendLater)?.SetEnabled(CanSendLater);
    }

    /// <summary>Runs a More item of this partial; false when the id belongs to another item.</summary>
    private bool HandleSendLaterMenuItem(int id, ComposePageViewModel viewModel)
    {
        if (id == MoreSendLater)
        {
            Observe(SendLaterAsync());
            return true;
        }
        return false;
    }
}
