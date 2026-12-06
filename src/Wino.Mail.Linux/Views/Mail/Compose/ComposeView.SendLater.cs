using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail.Compose;

/// <summary>
/// Send later in the composer (Windows ComposePage SplitButton and ScheduledSendInfoBar, macOS
/// <c>ComposePageViewController.SendLater</c>): a menu button joined to Send, and the scheduled or failed bar with Cancel.
/// </summary>
internal sealed partial class ComposeView
{
    private readonly Gtk.Button _sendOptionsButton = WinoIcons.Button(WinoIconGlyph.ChevronDown, Translator.Buttons_SendLater, 10, flat: false);
    private WinoInfoBar? _scheduledSendBar;
    private bool _scheduledSendAnnounced;

    partial void InitializeSendLater()
    {
        _sendOptionsButton.AddCssClass("suggested-action");
        _sendOptionsButton.SetTooltipText(Translator.Buttons_SendLater);
        WinoA11y.HasPopup(_sendOptionsButton);
        SendGroup.Append(_sendOptionsButton);
        Bindings.Own(GtkSignals.OnClicked(_sendOptionsButton, ShowSendOptionsMenu));
        Bindings.Own(new CommandBinding(ViewModel.SendLaterCommand, static () => null, _sendOptionsButton.SetSensitive, Dispatcher, ReportError));
        Bind.BindVisible(_sendOptionsButton, nameof(ComposePageViewModel.ShouldShowSendButton), static vm => vm.ShouldShowSendButton);

        var bar = _scheduledSendBar = new WinoInfoBar(WinoInfoBarSeverity.Informational)
        {
            IsClosable = false,
            ActionTitle = Translator.SendLater_CancelSchedule,
            IsOpen = false,
        };
        bar.Root.SetMarginTop(10);
        bar.Root.SetMarginStart(12);
        bar.Root.SetMarginEnd(12);
        _page.InsertChildAfter(bar.Root, _syncFailedBar.Root);
        Action<WinoInfoBar> cancel = _ =>
        {
            if (ViewModel.CancelScheduledSendCommand.CanExecute(null)) Observe(ViewModel.CancelScheduledSendCommand.ExecuteAsync(null));
        };
        bar.ActionInvoked += cancel;
        Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= cancel));
        Bindings.Own(bar);
        Bind.BindAny(static vm => (vm.IsSendScheduled, vm.IsScheduledSendFailed, vm.ScheduledSendInfoTitle, vm.ScheduledSendInfoMessage), _ => UpdateScheduledSendBar());
    }

    partial void DeactivateSendLater()
    {
        if (_scheduledSendBar is { } bar && bar.Root.GetParent() is not null) _page.Remove(bar.Root);
        _scheduledSendBar = null;
    }

    private void ShowSendOptionsMenu()
    {
        if (IsReleased) return;
        var menu = WinoMenus.Create()
            .Item($"{Translator.Buttons_SendLater}…", () => Observe(SendLaterAsync()), ViewModel.SendLaterCommand.CanExecute(null), icon: WinoIconGlyph.Clock)
            .Build();
        ContextMenu.Show(_sendOptionsButton, menu);
    }

    internal async Task SendLaterAsync()
    {
        await SyncAllRecipientsAsync();
        if (ViewModel.SendLaterCommand.CanExecute(null)) await ViewModel.SendLaterCommand.ExecuteAsync(null);
    }

    private void UpdateScheduledSendBar()
    {
        if (IsReleased || _scheduledSendBar is not { } bar) return;
        var scheduled = ViewModel.IsSendScheduled;
        bar.Severity = ViewModel.IsScheduledSendFailed ? WinoInfoBarSeverity.Warning : WinoInfoBarSeverity.Informational;
        bar.Title = ViewModel.ScheduledSendInfoTitle;
        bar.Message = ViewModel.ScheduledSendInfoMessage;
        bar.IsOpen = scheduled;
        if (!scheduled)
        {
            _scheduledSendAnnounced = false;
            return;
        }
        if (_scheduledSendAnnounced) return;
        _scheduledSendAnnounced = true;
        bar.Root.Announce($"{ViewModel.ScheduledSendInfoTitle}. {ViewModel.ScheduledSendInfoMessage}", Gtk.AccessibleAnnouncementPriority.Medium);
    }

#if DEBUG
    internal string DebugSendLater()
        => $"options={_sendOptionsButton.GetVisible()}/{_sendOptionsButton.GetSensitive()} canSendLater={ViewModel.SendLaterCommand.CanExecute(null)} " +
           $"scheduled={ViewModel.IsSendScheduled} failed={ViewModel.IsScheduledSendFailed} at={ViewModel.ScheduledSendUtc:O} " +
           $"bar={_scheduledSendBar?.Describe() ?? "none"} followUpDays={ViewModel.FollowUpDays}";
#endif
}
