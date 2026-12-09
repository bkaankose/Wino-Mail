using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accessibility;

namespace Wino.Mail.ViewModels.Common.Data;

/// <summary>One key of "Pane and item keys" on the Accessibility page.</summary>
public partial class AccessibilityShortcutRowViewModel : ObservableObject
{
    public AccessibilityShortcutRowViewModel(KeyboardShortcutAction action)
    {
        Action = action;
    }

    public KeyboardShortcutAction Action { get; }

    public string Title => GetTitle(Action);

    public bool IsMailOnly => AccessibilityShortcuts.IsMessageAction(Action);

    public string ScopeText => IsMailOnly ? Translator.KeyboardShortcuts_ModeMail : Translator.KeyboardShortcuts_ModeAll;

    public string ChangeButtonAutomationName => string.Format(Translator.AccessibilityMode_ChangeKeyFor, Title);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAssigned))]
    [NotifyPropertyChangedFor(nameof(KeyText))]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    public partial KeyboardShortcut? Shortcut { get; set; }

    /// <summary>Whether the Change button is shown: only while Accessibility mode is on.</summary>
    [ObservableProperty]
    public partial bool CanChange { get; set; }

    /// <summary>Whether the keys are in effect; the row is shown dimmed otherwise.</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }

    public bool IsAssigned => Shortcut is not null;

    public string KeyText => Shortcut is { } shortcut
        ? AccessibilityShortcuts.GetDisplayText(shortcut)
        : Translator.AccessibilityMode_NotAssigned;

    public string AutomationName => $"{Title}, {KeyText}";

    public KeyboardShortcut CreateEditableShortcut()
        => Shortcut is { } shortcut
            ? new KeyboardShortcut
            {
                Id = shortcut.Id,
                Mode = shortcut.Mode,
                Key = shortcut.Key,
                ModifierKeys = shortcut.ModifierKeys,
                Action = shortcut.Action,
                IsEnabled = shortcut.IsEnabled,
                CreatedAt = shortcut.CreatedAt
            }
            : new KeyboardShortcut
            {
                Id = Guid.Empty,
                Mode = AccessibilityShortcuts.StorageMode,
                Key = string.Empty,
                ModifierKeys = ModifierKeys.None,
                Action = Action,
                IsEnabled = true
            };

    public static string GetTitle(KeyboardShortcutAction action) => action switch
    {
        KeyboardShortcutAction.NextPane => Translator.AccessibilityMode_Action_NextPane,
        KeyboardShortcutAction.PreviousPane => Translator.AccessibilityMode_Action_PreviousPane,
        KeyboardShortcutAction.GoToNavigationPane => Translator.AccessibilityMode_Action_GoToNavigationPane,
        KeyboardShortcutAction.GoToList => Translator.AccessibilityMode_Action_GoToList,
        KeyboardShortcutAction.GoToOpenItem => Translator.AccessibilityMode_Action_GoToOpenItem,
        KeyboardShortcutAction.SwitchToMail => Translator.AccessibilityMode_Action_SwitchToMail,
        KeyboardShortcutAction.SwitchToCalendar => Translator.AccessibilityMode_Action_SwitchToCalendar,
        KeyboardShortcutAction.SwitchToContacts => Translator.AccessibilityMode_Action_SwitchToContacts,
        KeyboardShortcutAction.SwitchToToDo => Translator.AccessibilityMode_Action_SwitchToToDo,
        KeyboardShortcutAction.NextMessage => Translator.AccessibilityMode_Action_NextMessage,
        KeyboardShortcutAction.PreviousMessage => Translator.AccessibilityMode_Action_PreviousMessage,
        _ => action.ToString()
    };
}
