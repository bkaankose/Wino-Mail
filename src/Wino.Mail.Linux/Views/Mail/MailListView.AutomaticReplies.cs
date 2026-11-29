using Wino.Core.Domain;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// "Automatic replies are on" under the list header (Windows <c>AutomaticRepliesInfoBar</c>) over
/// <see cref="MailListPageViewModel.AutomaticRepliesNotice"/>: Turn off, and a close button that dismisses the notice
/// for that account until its state changes.
/// </summary>
internal sealed partial class MailListView
{
    private WinoInfoBar? _automaticReplies;

    partial void SetUpAutomaticReplies()
    {
        var self = _self;
        var notice = ViewModel.AutomaticRepliesNotice;
        var bar = _automaticReplies = Bindings.Own(new WinoInfoBar(WinoInfoBarSeverity.Informational, Translator.AutomaticReplies_NoticeTitle)
        {
            ActionTitle = Translator.AutomaticReplies_TurnOff,
            IsClosable = true,
            IsOpen = false,
        });
        bar.Root.SetMarginStart(4);
        bar.Root.SetMarginEnd(4);
        bar.Root.SetMarginBottom(6);
        var turningOff = Adw.Spinner.New();
        turningOff.SetHalign(Gtk.Align.Start);
        WinoA11y.Label(turningOff, Translator.AutomaticReplies_TurnOff);
        if (_header is { } header) HeaderSlot.InsertChildAfter(bar.Root, header.Root);
        else HeaderSlot.Prepend(bar.Root);

        bar.ActionInvoked += _ =>
        {
            if (self.Value?.ViewModel.AutomaticRepliesNotice.TurnOffCommand is { } command && command.CanExecute(null)) command.Execute(null);
        };
        bar.Closed += (_, reason) =>
        {
            if (reason == WinoInfoBarCloseReason.CloseButton) self.Value?.ViewModel.AutomaticRepliesNotice.Dismiss();
        };

        var bind = Bind.For(notice);
        bind.Bind(nameof(AutomaticReplyNoticeViewModel.Message), static n => n.Message, message => bar.Message = message);
        bind.Bind(nameof(AutomaticReplyNoticeViewModel.IsOpen), static n => n.IsOpen, open => bar.IsOpen = open);
        bind.Bind(nameof(AutomaticReplyNoticeViewModel.IsTurningOff), static n => n.IsTurningOff, busy =>
        {
            bar.ActionTitle = busy ? null : Translator.AutomaticReplies_TurnOff;
            bar.Content = busy ? turningOff : null;
        });
    }

#if DEBUG
    internal string DebugAutomaticRepliesState()
    {
        var notice = ViewModel.AutomaticRepliesNotice;
        return $"vm_open={notice.IsOpen} vm_message='{notice.Message}' turning_off={notice.IsTurningOff} bar={_automaticReplies?.Describe()}";
    }

    internal void DebugAutomaticRepliesTurnOff()
    {
        var command = ViewModel.AutomaticRepliesNotice.TurnOffCommand;
        if (command.CanExecute(null)) command.Execute(null);
    }

    internal void DebugAutomaticRepliesClose()
    {
        if (_automaticReplies is null) return;
        _automaticReplies.IsOpen = false;
        ViewModel.AutomaticRepliesNotice.Dismiss();
    }
#endif
}
