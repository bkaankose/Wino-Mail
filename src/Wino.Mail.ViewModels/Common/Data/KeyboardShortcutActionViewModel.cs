using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accessibility;

namespace Wino.Mail.ViewModels.Common.Data;

public class KeyboardShortcutActionViewModel
{
    public WinoApplicationMode Mode { get; }
    public KeyboardShortcutAction Action { get; }

    public string DisplayName => Action switch
    {
        KeyboardShortcutAction.NewMail => Translator.MenuNewMail,
        KeyboardShortcutAction.ToggleReadUnread => Translator.KeyboardShortcuts_ActionToggleReadUnread,
        KeyboardShortcutAction.ToggleFlag => Translator.KeyboardShortcuts_ActionToggleFlag,
        KeyboardShortcutAction.ToggleArchive => Translator.KeyboardShortcuts_ActionToggleArchive,
        KeyboardShortcutAction.Delete => Translator.Buttons_Delete,
        KeyboardShortcutAction.Move => Translator.MailOperation_Move,
        KeyboardShortcutAction.Reply => Translator.MailOperation_Reply,
        KeyboardShortcutAction.ReplyAll => Translator.MailOperation_ReplyAll,
        KeyboardShortcutAction.Forward => Translator.MailOperation_Forward,
        KeyboardShortcutAction.Send => Translator.Buttons_Send,
        KeyboardShortcutAction.NewEvent => Translator.CalendarEventCompose_NewEventButton,
        KeyboardShortcutAction.NewContact => Translator.KeyboardShortcuts_ActionNewContact,
        KeyboardShortcutAction.NewTask => Translator.KeyboardShortcuts_ActionNewTask,
        KeyboardShortcutAction.CreateTaskFromMail => Translator.MailOperation_CreateTask,
        _ when AccessibilityShortcuts.IsAccessibilityAction(Action) => AccessibilityShortcutRowViewModel.GetTitle(Action),
        _ => Action.ToString()
    };

    public KeyboardShortcutActionViewModel(WinoApplicationMode mode, KeyboardShortcutAction action)
    {
        Mode = mode;
        Action = action;
    }

    public override string ToString() => DisplayName;
}
