using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Menus;
using Wino.Core.Domain.Models.Reminders;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.Core.ContextFlyout;
using Wino.Mail.WinUI.Controls;
using Wino.Mail.WinUI.Helpers;

namespace Wino.Mail.WinUI.MenuFlyouts;

/// <summary>
/// Builds the mail context menu as a plain definition. Nothing here knows how the flyout renders
/// the menu; the control resolves every visual from these entries.
/// </summary>
internal static class MailContextFlyoutBuilder
{
    public static MailContextFlyoutMenu Build(
        IEnumerable<MailOperationMenuItem> availableActions,
        IReadOnlyList<MailCategory> availableCategories,
        IReadOnlyCollection<Guid> assignedCategoryIds,
        IReadOnlyList<IMailItemFolder>? moveFolders,
        IReadOnlySet<Guid> sourceFolderIds,
        bool areAllPinned,
        bool canShowPerson,
        IKeyboardShortcutService shortcutService,
        Action<MailContextFlyoutSelection> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);

        var items = new List<ContextFlyoutMenuEntry>();
        var actions = availableActions?.ToList() ?? [];
        var shortcutResolver = new ContextFlyoutShortcutResolver(shortcutService);
        var focusedInboxActions = actions.Where(action => IsFocusedInboxMoveOperation(action.Operation)).ToList();

        for (var index = 0; index < actions.Count; index++)
        {
            var action = actions[index];

            if (action.Placement == MailOperationMenuPlacement.QuickActions)
            {
                continue;
            }

            if (action.Placement != MailOperationMenuPlacement.Menu)
            {
                var submenuActions = new List<MailOperationMenuItem>();
                while (index < actions.Count && actions[index].Placement == action.Placement)
                {
                    submenuActions.Add(actions[index]);
                    index++;
                }

                index--;
                items.Add(CreateSubmenuItem(action.Placement, submenuActions, shortcutResolver, selected));
                continue;
            }

            if (action.Operation == MailOperation.Seperator)
            {
                AddSeparatorIfNeeded(items);
                continue;
            }

            if (IsFocusedInboxMoveOperation(action.Operation))
            {
                continue;
            }

            if (action.Operation == MailOperation.Snooze)
            {
                MailOperationMenuItem? unsnoozeAction = null;
                if (index + 1 < actions.Count && actions[index + 1].Operation == MailOperation.Unsnooze)
                {
                    unsnoozeAction = actions[++index];
                }

                items.Add(CreateSnoozeItem(action, unsnoozeAction, shortcutResolver, selected));
                continue;
            }

            if (action.Operation == MailOperation.FollowUp)
            {
                MailOperationMenuItem? cancelAction = null;
                if (index + 1 < actions.Count && actions[index + 1].Operation == MailOperation.CancelFollowUp)
                {
                    cancelAction = actions[++index];
                }

                items.Add(CreateFollowUpItem(action, cancelAction, shortcutResolver, selected));
                continue;
            }

            if (action.Operation == MailOperation.Move)
            {
                items.Add(CreateMoveItem(
                    action,
                    focusedInboxActions,
                    moveFolders,
                    sourceFolderIds,
                    shortcutResolver,
                    selected));
                continue;
            }

            items.Add(CreateOperationItem(action, shortcutResolver, selected));
        }

        AddSeparatorIfNeeded(items);
        items.Add(new ContextFlyoutCommandEntry
        {
            Text = areAllPinned ? Translator.FolderOperation_Unpin : Translator.FolderOperation_Pin,
            Icon = CreateIcon(areAllPinned ? WinoIconGlyph.UnPin : WinoIconGlyph.Pin),
            Command = CreateCommand(() => selected(new MailContextFlyoutSelection(PinState: !areAllPinned))),
            AutomationId = "MailContextPin"
        });

        if (canShowPerson)
        {
            items.Add(new ContextFlyoutCommandEntry
            {
                Text = Translator.PersonHub_ShowPerson,
                Icon = CreateIcon(WinoIconGlyph.Person),
                Command = CreateCommand(() => selected(new MailContextFlyoutSelection(ShowPerson: true))),
                AutomationId = "MailContextShowPerson"
            });
        }

        if (availableCategories?.Count > 0)
        {
            AddSeparatorIfNeeded(items);
            items.Add(CreateCategoriesItem(availableCategories, assignedCategoryIds, selected));
        }

#if DEBUG
        AddSeparatorIfNeeded(items);
        items.Add(new ContextFlyoutCommandEntry
        {
            Text = Translator.Buttons_TestNotification,
            Command = CreateCommand(() => selected(new MailContextFlyoutSelection(CreateTestNotification: true))),
            AutomationId = "MailContextTestNotification"
        });
        items.Add(new ContextFlyoutCommandEntry
        {
            Text = Translator.VoiceBubble_DebugOpenForSelection,
            Command = CreateCommand(() => selected(new MailContextFlyoutSelection(OpenAssistant: true))),
            AutomationId = "MailContextOpenAssistant"
        });
#endif

        return new MailContextFlyoutMenu(items, CreateHeaderItems(actions, shortcutResolver, selected));
    }

    private static IReadOnlyList<ContextFlyoutHeaderEntry> CreateHeaderItems(
        IReadOnlyList<MailOperationMenuItem> actions,
        ContextFlyoutShortcutResolver shortcutResolver,
        Action<MailContextFlyoutSelection> selected)
    {
        var headerItems = new List<ContextFlyoutHeaderEntry>();

        foreach (var action in actions)
        {
            if (action.Placement != MailOperationMenuPlacement.QuickActions)
            {
                continue;
            }

            var operation = action.Operation;
            if (operation == MailOperation.Seperator)
            {
                if (headerItems.Count > 0 && !headerItems[^1].IsSeparator)
                {
                    headerItems.Add(ContextFlyoutHeaderEntry.Separator);
                }

                continue;
            }

            var isEnabled = action.IsEnabled;

            headerItems.Add(new ContextFlyoutHeaderEntry
            {
                Label = XamlHelpers.GetOperationString(operation),
                Icon = CreateIcon(XamlHelpers.GetWinoIconGlyph(operation)),
                IsEnabled = isEnabled,
                Command = CreateCommand(() => selected(new MailContextFlyoutSelection(Operation: action)), isEnabled),
                Shortcut = isEnabled ? shortcutResolver.Resolve(operation) : null,
                IsDestructive = IsDestructive(operation),
                AutomationId = $"MailContextHeader{operation}"
            });
        }

        return headerItems;
    }

    private static ContextFlyoutSubMenuEntry CreateSubmenuItem(
        MailOperationMenuPlacement placement,
        IReadOnlyList<MailOperationMenuItem> actions,
        ContextFlyoutShortcutResolver shortcutResolver,
        Action<MailContextFlyoutSelection> selected)
    {
        var children = new List<ContextFlyoutMenuEntry>(actions.Count);
        foreach (var action in actions)
        {
            children.Add(CreateOperationItem(action, shortcutResolver, selected, MailOperationDisplay.GetSubmenuItemTitle(action.Operation)));
        }

        return new ContextFlyoutSubMenuEntry
        {
            Text = MailOperationDisplay.GetSubmenuTitle(placement),
            Icon = CreateIcon(MailOperationDisplay.GetSubmenuGlyph(placement)),
            IsEnabled = children.Any(CanActivate),
            Items = children,
            AutomationId = $"MailContext{placement}"
        };
    }

    private static ContextFlyoutCommandEntry CreateOperationItem(
        MailOperationMenuItem action,
        ContextFlyoutShortcutResolver shortcutResolver,
        Action<MailContextFlyoutSelection> selected,
        string? text = null)
        => new()
        {
            Text = text ?? XamlHelpers.GetOperationString(action.Operation),
            Icon = CreateIcon(XamlHelpers.GetWinoIconGlyph(action.Operation)),
            IsEnabled = action.IsEnabled,
            IsDestructive = IsDestructive(action.Operation),
            Command = CreateCommand(() => selected(new MailContextFlyoutSelection(Operation: action)), action.IsEnabled),
            Shortcut = shortcutResolver.Resolve(action.Operation),
            AutomationId = $"MailContextOperation_{action.Operation}"
        };

    /// <summary>
    /// The Snooze submenu: Unsnooze for a snoozed conversation, the presets with their time at the trailing edge, and
    /// the custom date and time, which opens the snooze dialog at its pickers.
    /// </summary>
    private static ContextFlyoutSubMenuEntry CreateSnoozeItem(
        MailOperationMenuItem snoozeAction,
        MailOperationMenuItem? unsnoozeAction,
        ContextFlyoutShortcutResolver shortcutResolver,
        Action<MailContextFlyoutSelection> selected)
    {
        var children = new List<ContextFlyoutMenuEntry>();

        if (unsnoozeAction != null)
        {
            children.Add(CreateOperationItem(unsnoozeAction, shortcutResolver, selected));
            AddSeparatorIfNeeded(children);
        }

        var now = DateTime.Now;
        foreach (var preset in SnoozePresets.ForMail(now))
        {
            var untilUtc = DateTime.SpecifyKind(preset.Local, DateTimeKind.Local).ToUniversalTime();
            children.Add(new ContextFlyoutCommandEntry
            {
                Text = preset.Title,
                SearchKeywords = Translator.MailOperation_Snooze,
                Icon = CreateIcon(WinoIconGlyph.Clock),
                Shortcut = new ContextFlyoutShortcut(SnoozePresets.FormatShort(preset.Local, now)),
                Command = CreateCommand(() => selected(new MailContextFlyoutSelection(Operation: snoozeAction, SnoozeUntilUtc: untilUtc))),
                AutomationId = $"MailContextSnooze_{preset.Kind}"
            });
        }

        AddSeparatorIfNeeded(children);
        children.Add(new ContextFlyoutCommandEntry
        {
            Text = Translator.ToDoPage_ReminderPickDateTime,
            SearchKeywords = Translator.MailOperation_Snooze,
            Icon = CreateIcon(WinoIconGlyph.Calendar),
            Command = CreateCommand(() => selected(new MailContextFlyoutSelection(Operation: snoozeAction, SnoozePickCustom: true))),
            AutomationId = "MailContextSnooze_PickDateTime"
        });

        return new ContextFlyoutSubMenuEntry
        {
            Text = XamlHelpers.GetOperationString(MailOperation.Snooze),
            Icon = CreateIcon(WinoIconGlyph.Clock),
            IsEnabled = snoozeAction.IsEnabled,
            Items = children,
            AutomationId = "MailContextSnooze"
        };
    }

    /// <summary>
    /// The Remind me if no reply submenu: Cancel reminder for a message that has one, the waiting times with their
    /// moment at the trailing edge, and the custom date and time, which opens the reminder dialog at its pickers.
    /// </summary>
    private static ContextFlyoutSubMenuEntry CreateFollowUpItem(
        MailOperationMenuItem followUpAction,
        MailOperationMenuItem? cancelAction,
        ContextFlyoutShortcutResolver shortcutResolver,
        Action<MailContextFlyoutSelection> selected)
    {
        var children = new List<ContextFlyoutMenuEntry>();

        if (cancelAction != null)
        {
            children.Add(CreateOperationItem(cancelAction, shortcutResolver, selected));
            AddSeparatorIfNeeded(children);
        }

        var now = DateTime.Now;
        foreach (var preset in FollowUpPresets.For(now))
        {
            var dueUtc = DateTime.SpecifyKind(preset.Local, DateTimeKind.Local).ToUniversalTime();
            children.Add(new ContextFlyoutCommandEntry
            {
                Text = preset.Title,
                SearchKeywords = Translator.MailOperation_FollowUp,
                Icon = CreateIcon(WinoIconGlyph.Reminder),
                Shortcut = new ContextFlyoutShortcut(SnoozePresets.FormatShort(preset.Local, now)),
                Command = CreateCommand(() => selected(new MailContextFlyoutSelection(Operation: followUpAction, SnoozeUntilUtc: dueUtc))),
                AutomationId = $"MailContextFollowUp_{preset.Kind}"
            });
        }

        AddSeparatorIfNeeded(children);
        children.Add(new ContextFlyoutCommandEntry
        {
            Text = Translator.ToDoPage_ReminderPickDateTime,
            SearchKeywords = Translator.MailOperation_FollowUp,
            Icon = CreateIcon(WinoIconGlyph.Calendar),
            Command = CreateCommand(() => selected(new MailContextFlyoutSelection(Operation: followUpAction, SnoozePickCustom: true))),
            AutomationId = "MailContextFollowUp_PickDateTime"
        });

        return new ContextFlyoutSubMenuEntry
        {
            Text = XamlHelpers.GetOperationString(MailOperation.FollowUp),
            Icon = CreateIcon(WinoIconGlyph.Reminder),
            IsEnabled = followUpAction.IsEnabled,
            Items = children,
            AutomationId = "MailContextFollowUp"
        };
    }

    private static ContextFlyoutSubMenuEntry CreateMoveItem(
        MailOperationMenuItem moveAction,
        IReadOnlyList<MailOperationMenuItem> focusedInboxActions,
        IReadOnlyList<IMailItemFolder>? moveFolders,
        IReadOnlySet<Guid> sourceFolderIds,
        ContextFlyoutShortcutResolver shortcutResolver,
        Action<MailContextFlyoutSelection> selected)
    {
        var children = new List<ContextFlyoutMenuEntry>();

        foreach (var focusedInboxAction in focusedInboxActions)
        {
            children.Add(CreateOperationItem(focusedInboxAction, shortcutResolver, selected));
        }

        var folderItems = new List<ContextFlyoutMenuEntry>();
        if (moveAction.IsEnabled && moveFolders is not null)
        {
            AddMoveFolderItems(folderItems, moveFolders, sourceFolderIds, moveAction, selected);
        }

        if (children.Count > 0 && folderItems.Count > 0)
        {
            AddSeparatorIfNeeded(children);
        }

        children.AddRange(folderItems);

        return new ContextFlyoutSubMenuEntry
        {
            Text = XamlHelpers.GetOperationString(MailOperation.Move),
            Icon = CreateIcon(XamlHelpers.GetWinoIconGlyph(MailOperation.Move)),
            IsEnabled = children.Any(CanActivate),
            IsSearchable = true,
            Items = children,
            AutomationId = "MailContextMove"
        };
    }

    private static void AddMoveFolderItems(
        IList<ContextFlyoutMenuEntry> destination,
        IEnumerable<IMailItemFolder> folders,
        IReadOnlySet<Guid> sourceFolderIds,
        MailOperationMenuItem moveAction,
        Action<MailContextFlyoutSelection> selected)
    {
        foreach (var folder in folders)
        {
            if (folder is null)
            {
                continue;
            }

            var folderName = (folder.IsSticky ? folder.QualifiedDisplayName : folder.ResolvedDisplayName) ?? string.Empty;
            var childItems = new List<ContextFlyoutMenuEntry>();
            if (folder.ChildFolders?.Count > 0)
            {
                AddMoveFolderItems(childItems, folder.ChildFolders, sourceFolderIds, moveAction, selected);
            }

            var isValidTarget = !string.IsNullOrWhiteSpace(folderName)
                && folder.IsMoveTarget
                && !sourceFolderIds.Contains(folder.Id);

            if (string.IsNullOrWhiteSpace(folderName))
            {
                foreach (var childItem in childItems)
                {
                    destination.Add(childItem);
                }

                continue;
            }

            if (childItems.Count == 0)
            {
                if (isValidTarget)
                {
                    destination.Add(CreateMoveFolderCommand(folderName, folder, moveAction, selected));
                }

                continue;
            }

            var groupItems = new List<ContextFlyoutMenuEntry>();

            if (isValidTarget)
            {
                groupItems.Add(CreateMoveFolderCommand(
                    string.Format(Translator.DragMoveToFolderCaption, folderName),
                    folder,
                    moveAction,
                    selected));
                AddSeparatorIfNeeded(groupItems);
            }

            groupItems.AddRange(childItems);

            destination.Add(new ContextFlyoutSubMenuEntry
            {
                Text = folderName,
                SearchKeywords = "folder destination",
                Icon = CreateIcon(XamlHelpers.GetFolderGlyph(folder)),
                Items = groupItems,
                AutomationId = $"MoveFolderGroup_{folder.Id:N}"
            });
        }
    }

    private static ContextFlyoutCommandEntry CreateMoveFolderCommand(
        string text,
        IMailItemFolder folder,
        MailOperationMenuItem moveAction,
        Action<MailContextFlyoutSelection> selected)
        => new()
        {
            Text = text,
            SearchKeywords = $"folder destination {folder.ResolvedDisplayName}",
            Icon = CreateIcon(XamlHelpers.GetFolderGlyph(folder)),
            Command = CreateCommand(() => selected(new MailContextFlyoutSelection(
                Operation: moveAction,
                MoveTargetFolder: folder))),
            AutomationId = $"MoveFolder_{folder.Id:N}"
        };

    private static ContextFlyoutSubMenuEntry CreateCategoriesItem(
        IReadOnlyList<MailCategory> availableCategories,
        IReadOnlyCollection<Guid> assignedCategoryIds,
        Action<MailContextFlyoutSelection> selected)
    {
        var categoryItems = new List<ContextFlyoutMenuEntry>();
        var favoriteCategories = availableCategories.Where(category => category.IsFavorite).ToList();
        var remainingCategories = availableCategories.Where(category => !category.IsFavorite).ToList();

        AddCategoryItems(categoryItems, favoriteCategories, assignedCategoryIds, selected);

        if (favoriteCategories.Count > 0 && remainingCategories.Count > 0)
        {
            AddSeparatorIfNeeded(categoryItems);
        }

        AddCategoryItems(categoryItems, remainingCategories, assignedCategoryIds, selected);

        return new ContextFlyoutSubMenuEntry
        {
            Text = Translator.MailCategoryMenuItem,
            Icon = CreateIcon(WinoIconGlyph.SpecialFolderCategory),
            IsSearchable = true,
            Items = categoryItems,
            AutomationId = "MailContextCategories"
        };
    }

    private static void AddCategoryItems(
        IList<ContextFlyoutMenuEntry> destination,
        IEnumerable<MailCategory> categories,
        IReadOnlyCollection<Guid> assignedCategoryIds,
        Action<MailContextFlyoutSelection> selected)
    {
        foreach (var category in categories)
        {
            var wasAssignedToAll = assignedCategoryIds.Contains(category.Id);

            destination.Add(new ContextFlyoutToggleEntry
            {
                Text = category.Name,
                SearchKeywords = category.Name,
                Icon = CreateIcon(WinoIconGlyph.SpecialFolderCategory, category.TextColorHex),
                IsChecked = wasAssignedToAll,
                Command = CreateCommand(() => selected(new MailContextFlyoutSelection(
                    Category: category,
                    IsCategoryAssignedToAll: wasAssignedToAll))),
                AutomationId = $"MailContextCategory_{category.Id:N}"
            });
        }
    }

    private static bool CanActivate(ContextFlyoutMenuEntry entry)
        => entry switch
        {
            ContextFlyoutSubMenuEntry subMenu => subMenu.IsEnabled && subMenu.Items.Count > 0,
            ContextFlyoutCommandEntry command => command.CanExecute(),
            _ => false
        };

    private static ICommand CreateCommand(Action execute, bool canExecute = true)
        => new RelayCommand(execute, () => canExecute);

    private static bool IsDestructive(MailOperation operation)
        => operation is MailOperation.SoftDelete or MailOperation.HardDelete or MailOperation.DiscardLocalDraft or MailOperation.BlockSender;

    private static bool IsFocusedInboxMoveOperation(MailOperation operation)
        => operation is MailOperation.MoveToFocused
            or MailOperation.MoveToOther
            or MailOperation.AlwaysMoveToFocused
            or MailOperation.AlwaysMoveToOther;

    private static void AddSeparatorIfNeeded(IList<ContextFlyoutMenuEntry> destination)
    {
        if (destination.Count > 0 && destination[^1] is not ContextFlyoutSeparatorEntry)
        {
            destination.Add(ContextFlyoutSeparatorEntry.Instance);
        }
    }

    private static ContextFlyoutIcon? CreateIcon(WinoIconGlyph icon, string? foregroundHex = null)
        => icon == WinoIconGlyph.None
            ? null
            : new ContextFlyoutIcon(WinoIconGlyphs.GetGlyph(icon), foregroundHex);
}

internal sealed record MailContextFlyoutMenu(
    IReadOnlyList<ContextFlyoutMenuEntry> Items,
    IReadOnlyList<ContextFlyoutHeaderEntry> HeaderItems);

internal sealed record MailContextFlyoutSelection(
    MailOperationMenuItem? Operation = null,
    MailCategory? Category = null,
    bool IsCategoryAssignedToAll = false,
    bool? PinState = null,
    bool CreateTestNotification = false,
    IMailItemFolder? MoveTargetFolder = null,
    bool OpenAssistant = false,
    DateTime? SnoozeUntilUtc = null,
    bool SnoozePickCustom = false,
    bool ShowPerson = false);
