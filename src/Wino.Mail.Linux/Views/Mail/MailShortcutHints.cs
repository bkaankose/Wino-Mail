using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Mail.Linux.Infrastructure;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>The shortcut hints of menus and tooltips: the port of Windows <c>ContextFlyoutShortcutResolver</c> and <c>ShortcutToolTip</c>. Display only.</summary>
internal static class MailShortcutHints
{
    /// <summary>The GTK accelerator of the first enabled Mail-mode shortcut for <paramref name="operation"/>, else its fixed Linux key, or null.</summary>
    public static string? Accelerator(IKeyboardShortcutService shortcuts, MailOperation operation)
        => Action(operation) is { } action
            ? Accelerator(shortcuts, action, WinoApplicationMode.Mail, KeyboardShortcutInputContext.List)
            : LinuxKeymap.AcceleratorFor(operation);

    /// <summary>The GTK accelerator of the first enabled shortcut for <paramref name="action"/> in <paramref name="mode"/> that runs in <paramref name="context"/>, or null.</summary>
    public static string? Accelerator(IKeyboardShortcutService shortcuts, KeyboardShortcutAction action, WinoApplicationMode mode, KeyboardShortcutInputContext context)
    {
        KeyboardShortcutSnapshot? best = null;
        foreach (var candidate in shortcuts.EnabledShortcutsSnapshot)
        {
            if (candidate.Mode != mode || candidate.Action != action || candidate.ModifierKeys.HasFlag(ModifierKeys.Command)) continue;
            if (!KeyboardShortcutContextPolicy.CanExecute(candidate.Action, candidate.Key, candidate.ModifierKeys, context, false)) continue;
            if (best is null || candidate.CreatedAt < best.CreatedAt || (candidate.CreatedAt == best.CreatedAt && candidate.Id.CompareTo(best.Id) < 0)) best = candidate;
        }
        return best is null ? null : ShortcutKeys.Accelerator(best.ModifierKeys, best.Key);
    }

    /// <summary>"Send (Ctrl+Return)" when the action has a shortcut, else <paramref name="title"/>.</summary>
    public static string Tooltip(IKeyboardShortcutService shortcuts, string title, KeyboardShortcutAction action, WinoApplicationMode mode, KeyboardShortcutInputContext context)
        => Accelerator(shortcuts, action, mode, context) is { } accelerator ? $"{title} ({WinoMenus.AcceleratorLabel(accelerator)})" : title;

    private static KeyboardShortcutAction? Action(MailOperation operation) => operation switch
    {
        MailOperation.Archive or MailOperation.UnArchive => KeyboardShortcutAction.ToggleArchive,
        MailOperation.SoftDelete or MailOperation.HardDelete => KeyboardShortcutAction.Delete,
        MailOperation.SetFlag or MailOperation.ClearFlag => KeyboardShortcutAction.ToggleFlag,
        MailOperation.MarkAsRead or MailOperation.MarkAsUnread => KeyboardShortcutAction.ToggleReadUnread,
        MailOperation.Reply => KeyboardShortcutAction.Reply,
        MailOperation.ReplyAll => KeyboardShortcutAction.ReplyAll,
        MailOperation.Forward => KeyboardShortcutAction.Forward,
        MailOperation.CreateTask => KeyboardShortcutAction.CreateTaskFromMail,
        _ => null,
    };
}
