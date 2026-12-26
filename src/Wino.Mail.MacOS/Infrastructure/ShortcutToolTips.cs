using System.Runtime.CompilerServices;
using AppKit;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// Tooltips that name a command's keyboard shortcut in Mac notation, such as "Reply (⌘R)" (Windows ShortcutToolTip).
/// Mail actions show the key equivalent their menu item answers to, so a tooltip never names a shortcut the app
/// ignores; Calendar, Contacts and To Do show the configured shortcut the mode router matches. Views and toolbar items
/// set through <see cref="Apply"/> are rewritten when the user changes a shortcut in Settings.
/// </summary>
internal static class ShortcutToolTips
{
    private sealed record Entry(string? Label, KeyboardShortcutAction Action, WinoApplicationMode Mode);

    /// <summary>Synchronize is a fixed shortcut, like F5 on Windows; ⇧⌘N follows Apple Mail's "Get All New Mail".</summary>
    public const string SynchronizeKey = "n";
    public const NSEventModifierMask SynchronizeMask = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ShiftKeyMask;

    private static readonly ConditionalWeakTable<NSObject, Entry> Entries = new();
    private static readonly List<WeakReference<NSObject>> Targets = [];

    /// <summary>"Label (shortcut)", or the label alone when there is no shortcut.</summary>
    public static string Format(string label, string? shortcut)
        => string.IsNullOrEmpty(shortcut) || string.IsNullOrEmpty(label)
            ? label ?? string.Empty
            : string.Format(Translator.KeyboardShortcuts_ToolTipFormat, label, shortcut);

    public static string For(string label, KeyboardShortcutAction action, WinoApplicationMode mode = WinoApplicationMode.Mail)
        => Format(label, Text(action, mode));

    /// <summary>The shortcut of <paramref name="action"/> in Mac notation, or null when it has none.</summary>
    public static string? Text(KeyboardShortcutAction action, WinoApplicationMode mode = WinoApplicationMode.Mail)
        => action == KeyboardShortcutAction.None ? null : (NSApplication.SharedApplication.Delegate as AppDelegate)?.ShortcutDisplayText(action, mode);

    /// <summary>The Mail shortcut action behind a mail operation (Windows ContextFlyoutShortcutResolver).</summary>
    public static KeyboardShortcutAction ActionFor(MailOperation operation) => operation switch
    {
        MailOperation.Archive or MailOperation.UnArchive => KeyboardShortcutAction.ToggleArchive,
        MailOperation.SoftDelete or MailOperation.HardDelete => KeyboardShortcutAction.Delete,
        MailOperation.SetFlag or MailOperation.ClearFlag => KeyboardShortcutAction.ToggleFlag,
        MailOperation.MarkAsRead or MailOperation.MarkAsUnread => KeyboardShortcutAction.ToggleReadUnread,
        MailOperation.Move => KeyboardShortcutAction.Move,
        MailOperation.Reply => KeyboardShortcutAction.Reply,
        MailOperation.ReplyAll => KeyboardShortcutAction.ReplyAll,
        MailOperation.Forward => KeyboardShortcutAction.Forward,
        _ => KeyboardShortcutAction.None
    };

    /// <summary>Sets the tooltip of a view or toolbar item and keeps it in step with the user's shortcuts.</summary>
    public static void Apply(NSObject target, string label, KeyboardShortcutAction action, WinoApplicationMode mode = WinoApplicationMode.Mail)
    {
        if (!Entries.TryGetValue(target, out _)) Targets.Add(new WeakReference<NSObject>(target));
        Entries.AddOrUpdate(target, new Entry(label, action, mode));
        Set(target, For(label, action, mode));
    }

    /// <summary>Stops updating a reused view (a pane row) that now shows something else.</summary>
    public static void Forget(NSObject target)
    {
        if (Entries.TryGetValue(target, out var entry) && entry.Label is not null)
            Entries.AddOrUpdate(target, entry with { Label = null });
    }

    /// <summary>Rewrites the tooltips set through <see cref="Apply"/>; runs on the main thread after the shortcuts change.</summary>
    internal static void Refresh()
    {
        Targets.RemoveAll(static reference => !reference.TryGetTarget(out var target) || target.Handle.Handle == IntPtr.Zero);
        foreach (var reference in Targets)
        {
            if (reference.TryGetTarget(out var target) && Entries.TryGetValue(target, out var entry) && entry.Label is { } label)
                Set(target, For(label, entry.Action, entry.Mode));
        }
    }

    private static void Set(NSObject target, string text)
    {
        switch (target)
        {
            case NSToolbarItem item:
                item.ToolTip = text;
                break;
            case NSView view:
                view.ToolTip = text;
                break;
        }
    }

    /// <summary>Mac menu notation of an AppKit key equivalent: modifiers in the system order (⌃⌥⇧⌘), then the key.</summary>
    public static string KeyEquivalentText(string key, NSEventModifierMask mask)
    {
        var text = string.Empty;
        if (mask.HasFlag(NSEventModifierMask.ControlKeyMask)) text += "⌃";
        if (mask.HasFlag(NSEventModifierMask.AlternateKeyMask)) text += "⌥";
        if (mask.HasFlag(NSEventModifierMask.ShiftKeyMask)) text += "⇧";
        if (mask.HasFlag(NSEventModifierMask.CommandKeyMask)) text += "⌘";
        if (key.Length == 1 && key[0] is >= '' and <= '') return text + "F" + (key[0] - '' + 1);
        return text + key switch
        {
            "\r" => "↩",
            "\t" => "⇥",
            " " => "Space",
            "\u0008" or "\u007f" => "⌫",
            "" => "⌦",
            "\u001b" => "⎋",
            "" => "↑",
            "" => "↓",
            "" => "←",
            "" => "→",
            _ => key.ToUpperInvariant()
        };
    }
}
