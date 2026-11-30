using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.MacOS.Views.Mail.Compose;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// Send later in the composer (Windows ComposePage SplitButton and ScheduledSendInfoBar): a pull-down beside Send, and
/// the scheduled or failed banner with Cancel.
/// </summary>
public sealed partial class ComposePageViewController
{
    private NSButton _sendOptionsButton = null!;
    private WinoInfoBar _scheduledSendBar = null!;
    private NSView _scheduledSendHost = null!;

    private NSButton BuildSendOptionsButton()
    {
        _sendOptionsButton = new NSButton
        {
            Title = string.Empty,
            BezelStyle = NSBezelStyle.Rounded,
            Image = WinoIcons.Image(WinoIconGlyph.ChevronDown, 10, null, Translator.Buttons_SendLater),
            ImagePosition = NSCellImagePosition.ImageOnly,
            BezelColor = WinoStyle.Accent,
            ToolTip = Translator.Buttons_SendLater,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(_sendOptionsButton, Translator.Buttons_SendLater);
        _sendOptionsButton.Activated += (_, _) =>
            SendOptionsMenu().PopUpMenu(null, new CGPoint(0, _sendOptionsButton.Bounds.Height + 4), _sendOptionsButton);
        return _sendOptionsButton;
    }

    private NSMenu SendOptionsMenu()
    {
        var menu = new NSMenu { AutoEnablesItems = false };
        menu.AddItem(new NSMenuItem($"{Translator.Buttons_SendLater}…", (_, _) => Observe(SendLaterAsync()))
        {
            Image = WinoIcons.Image(WinoIconGlyph.Clock, 16),
            Enabled = ViewModel.SendLaterCommand.CanExecute(null)
        });
        return menu;
    }

    private async Task SendLaterAsync()
    {
        await SyncAllRecipientsAsync();
        if (ViewModel.SendLaterCommand.CanExecute(null)) await ViewModel.SendLaterCommand.ExecuteAsync(null);
    }

    private NSView BuildScheduledSendBar()
    {
        _scheduledSendBar = new WinoInfoBar(WinoInfoBarSeverity.Informational)
        {
            TranslatesAutoresizingMaskIntoConstraints = false,
            IsClosable = false,
            ActionTitle = Translator.SendLater_CancelSchedule
        };
        _scheduledSendBar.ActionInvoked += (_, _) => Observe(ViewModel.CancelScheduledSendCommand.ExecuteAsync(null));
        _scheduledSendHost = new NSView { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        WinoLayout.Fill(_scheduledSendBar, _scheduledSendHost, 10, 12, 0, 12);
        return _scheduledSendHost;
    }

    private void UpdateScheduledSendBar()
    {
        if (_scheduledSendHost is null) return;
        var scheduled = ViewModel.IsSendScheduled;
        _scheduledSendBar.Severity = ViewModel.IsScheduledSendFailed ? WinoInfoBarSeverity.Warning : WinoInfoBarSeverity.Informational;
        _scheduledSendBar.Title = ViewModel.ScheduledSendInfoTitle;
        _scheduledSendBar.Message = ViewModel.ScheduledSendInfoMessage;
        if (_scheduledSendHost.Hidden == !scheduled) return;
        _scheduledSendHost.Hidden = !scheduled;
        if (scheduled)
            NSAccessibility.PostNotification(_scheduledSendBar, new NSString("AXAnnouncementRequested"),
                NSDictionary.FromObjectAndKey(new NSString($"{ViewModel.ScheduledSendInfoTitle}. {ViewModel.ScheduledSendInfoMessage}"), NSAccessibilityNotificationUserInfoKeys.AnnouncementKey));
    }

    private void BindSendLater()
    {
        Bind(nameof(ViewModel.IsSendScheduled), vm => vm.IsSendScheduled, _ => UpdateScheduledSendBar());
        Bind(nameof(ViewModel.IsScheduledSendFailed), vm => vm.IsScheduledSendFailed, _ => UpdateScheduledSendBar());
        Bind(nameof(ViewModel.ScheduledSendInfoTitle), vm => vm.ScheduledSendInfoTitle, _ => UpdateScheduledSendBar());
        Bind(nameof(ViewModel.ScheduledSendInfoMessage), vm => vm.ScheduledSendInfoMessage, _ => UpdateScheduledSendBar());
        Bindings.Own(new CommandBinding(ViewModel.SendLaterCommand, () => null, enabled => _sendOptionsButton.Enabled = enabled, Dispatcher, ReportError));
        EventHandler accentChanged = (_, _) => _sendOptionsButton.BezelColor = WinoStyle.Accent;
        WinoStyle.AccentChanged += accentChanged;
        Bindings.Own(new ActionDisposable(() => WinoStyle.AccentChanged -= accentChanged));
    }
}
