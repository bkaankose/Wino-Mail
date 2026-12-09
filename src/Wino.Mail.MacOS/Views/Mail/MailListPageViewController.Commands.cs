using AppKit;
using CommunityToolkit.Mvvm.Messaging;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Menus;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reminders;
using Wino.Mail.MacOS.Views.Dialogs;
using Wino.Mail.Controls.Core;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Core.Domain.Presentation;

namespace Wino.Mail.MacOS.Views.Mail;

public sealed partial class MailListPageViewController
{
    private MoveFolderPopover? _movePopover;

    public event EventHandler? CommandStateChanged;

    /// <summary>
    /// The toolbar shows mail actions while a message is open in the reading pane or several mails are selected (the
    /// actions then apply to the whole selection, as the multi-selection pane's buttons do).
    /// </summary>
    public bool ShowsMailActions => !_released && (_paneChild is MailRenderingPageViewController || IsMultiSelectionShown) && !SelectionHasServerScheduledSend;

    /// <summary>A message the server holds until its send time takes no action (Windows MailListPage); Cancel sending is in the reader.</summary>
    private bool SelectionHasServerScheduledSend => ViewModel.SelectedItems.Any(static item => item.IsServerScheduledSend);

    // ---- Toolbar and Message menu ----

    public bool CanExecute(ShellCommand command)
    {
        if (!_released && PendingHighlightItems() is { } highlighted)
            return command is not (ShellCommand.Reply or ShellCommand.ReplyAll or ShellCommand.Forward) || (highlighted.Count == 1 && !highlighted[0].IsDraft);
        if (_released || ViewModel.SelectedItemsCount == 0 || SelectionHasServerScheduledSend) return false;
        return command switch
        {
            ShellCommand.Reply or ShellCommand.ReplyAll or ShellCommand.Forward
                => (ViewModel.HasSingleItemSelected || ViewModel.HasSingleFullySelectedThread) && !ViewModel.SelectedItems[0].IsDraft,
            _ => true
        };
    }

    public bool IsCommandActive(ShellCommand command)
    {
        if (!_released && PendingHighlightItems() is { } highlighted)
            return command switch
            {
                ShellCommand.Flag => highlighted.All(static item => item.IsFlagged),
                ShellCommand.ToggleRead => highlighted.All(static item => item.IsRead),
                _ => false
            };
        if (_released || ViewModel.SelectedItemsCount == 0) return false;
        return command switch
        {
            ShellCommand.Flag => ViewModel.SelectedItems.All(static item => item.IsFlagged),
            ShellCommand.ToggleRead => ViewModel.SelectedItems.All(static item => item.IsRead),
            _ => false
        };
    }

    public void Execute(ShellCommand command, NSView? anchor)
    {
        if (!CanExecute(command)) return;
        // Accessibility mode: a highlighted row that was not opened is what the user acts on (Windows: the focused row).
        if (PendingHighlightItems() is { } highlighted)
        {
            if (CommandOperation(command, IsCommandActive(command)) is { } operation) RunOperation(operation, highlighted, highlighted[0], anchor);
            return;
        }
        var items = ViewModel.SelectedItems;
        switch (command)
        {
            case ShellCommand.Archive:
                RunSelectionOperation(ViewModel.IsArchiveSpecialFolder ? MailOperation.UnArchive : MailOperation.Archive);
                break;
            case ShellCommand.Delete:
                RunSelectionOperation(MailOperation.SoftDelete);
                break;
            case ShellCommand.Flag:
                RunSelectionOperation(IsCommandActive(command) ? MailOperation.ClearFlag : MailOperation.SetFlag);
                break;
            case ShellCommand.ToggleRead:
                RunSelectionOperation(IsCommandActive(command) ? MailOperation.MarkAsUnread : MailOperation.MarkAsRead);
                break;
            case ShellCommand.Move:
                ShowMovePopover(items.ToArray(), anchor);
                break;
            case ShellCommand.Reply:
                RunSelectionOperation(MailOperation.Reply);
                break;
            case ShellCommand.ReplyAll:
                RunSelectionOperation(MailOperation.ReplyAll);
                break;
            case ShellCommand.Forward:
                RunSelectionOperation(MailOperation.Forward);
                break;
        }
    }

    private MailOperation? CommandOperation(ShellCommand command, bool isActive) => command switch
    {
        ShellCommand.Archive => ViewModel.IsArchiveSpecialFolder ? MailOperation.UnArchive : MailOperation.Archive,
        ShellCommand.Delete => MailOperation.SoftDelete,
        ShellCommand.Flag => isActive ? MailOperation.ClearFlag : MailOperation.SetFlag,
        ShellCommand.ToggleRead => isActive ? MailOperation.MarkAsUnread : MailOperation.MarkAsRead,
        ShellCommand.Move => MailOperation.Move,
        ShellCommand.Reply => MailOperation.Reply,
        ShellCommand.ReplyAll => MailOperation.ReplyAll,
        ShellCommand.Forward => MailOperation.Forward,
        _ => null
    };

    private void RunSelectionOperation(MailOperation operation)
        => Observe(ViewModel.ExecuteMailOperationCommand.ExecuteAsync(operation));

    private void RunOperation(MailOperation operation, IReadOnlyList<MailItemViewModel> items, MailItemViewModel? composeTarget, NSView? anchor)
    {
        if (items.Count == 0) return;
        switch (operation)
        {
            case MailOperation.Reply or MailOperation.ReplyAll or MailOperation.Forward:
                Observe(ViewModel.CreateDraftFromMailAsync(composeTarget ?? items[0], operation));
                return;
            case MailOperation.RetryDraftUpload:
                Observe(ViewModel.RetryDraftUploadAsync(composeTarget ?? items[0]));
                return;
            case MailOperation.Move:
                ShowMovePopover(items, anchor);
                return;
            default:
                Observe(ViewModel.ExecuteMailOperationAsync(new MailOperationPreperationRequest(operation, items.Select(static item => item.MailCopy))));
                return;
        }
    }

    private static IReadOnlyList<MailItemViewModel> Leaves(MailListRow row)
        => (row.IsThreadHead ? row.LeafItems : [row.SourceItem]).OfType<MailItemViewModel>().ToArray();

    /// <summary>
    /// True when the key matches an enabled Mail-mode Delete shortcut that has no Command or Control
    /// modifier. Those are not menu key equivalents (AppDelegate.Shortcuts leaves them to the views),
    /// so the list honours them itself. Keys are named by <see cref="ShortcutKeys"/>, as the recorder names them.
    /// </summary>
    internal bool IsCustomDeleteShortcut(NSEvent theEvent)
    {
        var flags = theEvent.ModifierFlags;
        if ((flags & (NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask)) != 0) return false;
        var name = ShortcutKeys.KeyName(theEvent);
        if (name is null) return false;
        var modifiers = ModifierKeys.None;
        if (flags.HasFlag(NSEventModifierMask.AlternateKeyMask)) modifiers |= ModifierKeys.Alt;
        if (flags.HasFlag(NSEventModifierMask.ShiftKeyMask)) modifiers |= ModifierKeys.Shift;
        foreach (var shortcut in _shortcuts.EnabledShortcutsSnapshot)
        {
            if (shortcut.Mode == WinoApplicationMode.Mail && shortcut.Action == KeyboardShortcutAction.Delete
                && shortcut.ModifierKeys == modifiers && string.Equals(shortcut.Key?.Trim(), name, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // ---- Move popover ----

    private void ShowMovePopover(IReadOnlyList<MailItemViewModel> items, NSView? anchor)
    {
        CloseMovePopover();
        var accountIds = items.Select(static item => item.MailCopy.AssignedAccount?.Id).Distinct().ToArray();
        var target = anchor ?? CurrentAnchor();
        if (accountIds.Length != 1 || accountIds[0] is not Guid accountId || target?.Window is null)
        {
            // Mixed accounts or no anchor: the shared path picks the folder (or reports the problem).
            Observe(ViewModel.ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.Move, items.Select(static item => item.MailCopy))));
            return;
        }
        Observe(ShowMovePopoverAsync(items, accountId, target));
    }

    private async Task ShowMovePopoverAsync(IReadOnlyList<MailItemViewModel> items, Guid accountId, NSView anchor)
    {
        IReadOnlyList<IMailItemFolder> folders = await _folderService.GetFolderStructureForDisplayAsync(accountId);
        var sourceFolderIds = items.Select(static item => item.MailCopy.AssignedFolder?.Id)
            .Where(static id => id.HasValue).Select(static id => id!.Value).ToHashSet();
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (_released || anchor.Window is null) return;
            CloseMovePopover();
            _movePopover = new MoveFolderPopover(folders, sourceFolderIds, folder =>
                Observe(ViewModel.ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.Move,
                    items.Select(static item => item.MailCopy), moveTargetFolder: folder))));
            _movePopover.Show(anchor);
        });
    }

    private NSView? CurrentAnchor()
    {
        var row = _table.SelectedRow;
        return row >= 0 ? _table.GetRowView(row, false) ?? (NSView)_table : _table;
    }

    private void CloseMovePopover()
    {
        _movePopover?.Close();
        _movePopover?.Dispose();
        _movePopover = null;
    }

    // ---- Trackpad swipe ----

    private NSTableViewRowAction[] SwipeActions(nint index, NSTableRowActionEdge edge)
    {
        if (RowAt(index) is not { } row || Leaves(row).Any(static leaf => leaf.TakesNoActions)) return [];
        bool leading = edge == NSTableRowActionEdge.Leading;
        var operation = ViewModel.ResolveSwipeOperation(row, leading);
        if (operation == MailOperation.None) return [];
        bool destructive = operation is MailOperation.SoftDelete or MailOperation.HardDelete;
        var action = NSTableViewRowAction.FromStyle(destructive ? NSTableViewRowActionStyle.Destructive : NSTableViewRowActionStyle.Regular,
            MailOperationDisplay.GetTitle(operation), (_, _) =>
            {
                _table.RowActionsVisible = false;
                Observe(ViewModel.ExecuteSwipeAsync(row, leading));
            });
        action.BackgroundColor = operation switch
        {
            MailOperation.SoftDelete or MailOperation.HardDelete => NSColor.SystemRed,
            MailOperation.Archive or MailOperation.UnArchive => NSColor.SystemGreen,
            MailOperation.SetFlag or MailOperation.ClearFlag => NSColor.SystemOrange,
            _ => WinoStyle.Accent
        };
        action.Image = MailOperationPresentation.Image(operation, 16, NSColor.White);
        return [action];
    }

    // ---- Context menu ----

    private void BuildContextMenu(NSMenu menu) => BuildContextMenu(menu, _table.ClickedRow);

    private IReadOnlyList<MailItemViewModel> ContextMenuTargets(MailListRow row)
    {
        var item = (MailItemViewModel)row.SourceItem;
        if (row.IsThreadHead) return Leaves(row);
        return ViewModel.IsMailSelected(item.UniqueId) ? ViewModel.SelectedItems.ToArray() : [item];
    }

    /// <summary>Windows MailListPage: a message the server holds until its send time has no menu.</summary>
    internal bool OffersContextMenu(MailListRow row) => !ContextMenuTargets(row).Any(static target => target.IsServerScheduledSend);

    private void BuildContextMenu(NSMenu menu, nint clicked)
    {
        menu.RemoveAllItems();
        if (RowAt(clicked) is not { } row || !OffersContextMenu(row)) return;

        var item = (MailItemViewModel)row.SourceItem;
        var targets = ContextMenuTargets(row);
        if (targets.Count == 0) return;

        NSView? anchor = _table.GetRowView(clicked, false);
        bool previousWasSeparator = AddMailActions(menu, ViewModel.GetAvailableMailActions(targets).ToArray(), targets, item, anchor);

        bool allPinned = targets.All(static target => target.MailCopy.IsPinned);
        if (!previousWasSeparator) menu.AddItem(NSMenuItem.SeparatorItem);
        var pin = new NSMenuItem(allPinned ? Translator.FolderOperation_Unpin : Translator.FolderOperation_Pin,
            (_, _) => Observe(ViewModel.ChangePinnedStatusAsync(targets, !allPinned)))
        {
            Image = WinoIcons.Image(allPinned ? WinoIconGlyph.UnPin : WinoIconGlyph.Pin, 16)
        };
        menu.AddItem(pin);
        AddCategoryMenu(menu, targets);

        // Head-side "Show person" (Windows MailListPage): the clicked message's sender in the person hub.
        var fromAddress = item.MailCopy.FromAddress;
        if (!string.IsNullOrWhiteSpace(fromAddress))
        {
            var fromName = item.MailCopy.FromName;
            var accountId = item.MailCopy.AssignedAccount?.Id;
            var rowAnchor = anchor is null ? null : new WeakReference<NSView>(anchor);
            menu.AddItem(NSMenuItem.SeparatorItem);
            menu.AddItem(new NSMenuItem(Translator.PersonHub_ShowPerson, (_, _) =>
            {
                NSView target = rowAnchor is not null && rowAnchor.TryGetTarget(out var live) && live.Window is not null ? live : _table;
                _personHub.Show(target, fromAddress, fromName, null, accountId, edge: NSRectEdge.MaxXEdge);
            })
            {
                Image = WinoIcons.Image(WinoIconGlyph.People, 16)
            });
        }

        if (row.IsThreadHead && row.Thread is { Count: > 1 })
        {
            menu.AddItem(NSMenuItem.SeparatorItem);
            var toggle = new NSMenuItem(row.IsExpanded ? Translator.MacOS_MailList_CollapseThread : Translator.MacOS_MailList_ExpandThread, (_, _) => ToggleThread(row));
            menu.AddItem(toggle);
        }

#if DEBUG
        // Windows MailContextFlyoutBuilder: shows the real notification for the clicked mails.
        menu.AddItem(NSMenuItem.SeparatorItem);
        menu.AddItem(new NSMenuItem(Translator.Buttons_TestNotification, (_, _) => Observe(ViewModel.CreateTestNotificationsAsync(targets)))
        {
            Image = WinoIcons.Image(WinoIconGlyph.Reminder, 16)
        });
        // Windows MailContextFlyoutBuilder: opens the assistant about the clicked mails.
        menu.AddItem(new NSMenuItem(Translator.VoiceBubble_DebugOpenForSelection, (_, _) =>
            WeakReferenceMessenger.Default.Send(new Wino.Core.Domain.Messaging.UI.VoiceSelectionRequested(
                Wino.Core.Domain.Models.Voice.VoiceLocalSelection.ForMails(targets.Select(static item => item.MailCopy).ToList())))));
#endif
    }

    /// <summary>
    /// Adds the shared actions in their order: the top row's groups (Reply, Reply all, Forward | Archive, Delete) at the
    /// separators, then Move, then the Create submenu. Returns true when the menu ends with a separator or is empty.
    /// </summary>
    private bool AddMailActions(NSMenu menu, IReadOnlyList<MailOperationMenuItem> actions, IReadOnlyList<MailItemViewModel> targets,
        MailItemViewModel item, NSView? anchor)
    {
        bool previousWasSeparator = true;
        for (int index = 0; index < actions.Count; index++)
        {
            var action = actions[index];
            if (action.Placement == MailOperationMenuPlacement.CreateSubmenu)
            {
                var children = new List<MailOperationMenuItem>();
                while (index < actions.Count && actions[index].Placement == MailOperationMenuPlacement.CreateSubmenu) children.Add(actions[index++]);
                index--;
                if (CreateSubmenuItem(MailOperationMenuPlacement.CreateSubmenu, children, targets, item, anchor) is { } submenu)
                {
                    menu.AddItem(submenu);
                    previousWasSeparator = false;
                }
                continue;
            }

            if (action.Operation == MailOperation.Snooze)
            {
                MailOperationMenuItem? unsnooze = null;
                if (index + 1 < actions.Count && actions[index + 1].Operation == MailOperation.Unsnooze) unsnooze = actions[++index];
                menu.AddItem(SnoozeMenuItem(action, unsnooze, targets));
                previousWasSeparator = false;
                continue;
            }

            if (action.Operation == MailOperation.FollowUp)
            {
                MailOperationMenuItem? cancelFollowUp = null;
                if (index + 1 < actions.Count && actions[index + 1].Operation == MailOperation.CancelFollowUp) cancelFollowUp = actions[++index];
                menu.AddItem(FollowUpMenuItem(action, cancelFollowUp, targets));
                previousWasSeparator = false;
                continue;
            }

            if (action.Operation == MailOperation.Seperator)
            {
                if (!previousWasSeparator) menu.AddItem(NSMenuItem.SeparatorItem);
                previousWasSeparator = true;
                continue;
            }

            var title = MailOperationDisplay.GetTitle(action.Operation);
            if (string.IsNullOrEmpty(title)) continue;
            menu.AddItem(ContextMenuItem(action, title, targets, item, anchor));
            previousWasSeparator = false;
        }
        return previousWasSeparator;
    }

    private NSMenuItem? CreateSubmenuItem(MailOperationMenuPlacement placement, IReadOnlyList<MailOperationMenuItem> children,
        IReadOnlyList<MailItemViewModel> targets, MailItemViewModel item, NSView? anchor)
    {
        var submenu = new NSMenu { AutoEnablesItems = false };
        foreach (var child in children)
        {
            var title = MailOperationDisplay.GetSubmenuItemTitle(child.Operation);
            if (string.IsNullOrEmpty(title)) continue;
            submenu.AddItem(ContextMenuItem(child, title, targets, item, anchor));
        }
        if (submenu.Count == 0) return null;

        return new NSMenuItem(MailOperationDisplay.GetSubmenuTitle(placement))
        {
            Submenu = submenu,
            Enabled = children.Any(static child => child.IsEnabled),
            Image = WinoIcons.Image(MailOperationDisplay.GetSubmenuGlyph(placement), 16)
        };
    }

    /// <summary>
    /// The Snooze submenu (Windows MailContextFlyoutBuilder.CreateSnoozeItem): Unsnooze for a snoozed conversation, the
    /// presets with their time at the trailing edge, and "Pick a date and time", which opens the Snooze until sheet.
    /// </summary>
    private NSMenuItem SnoozeMenuItem(MailOperationMenuItem snooze, MailOperationMenuItem? unsnooze, IReadOnlyList<MailItemViewModel> targets)
    {
        var submenu = new NSMenu { AutoEnablesItems = false };
        if (unsnooze is not null)
        {
            submenu.AddItem(new NSMenuItem(MailOperationDisplay.GetTitle(MailOperation.Unsnooze),
                (_, _) => RunSnooze(MailOperation.Unsnooze, targets, null, false))
            {
                Enabled = unsnooze.IsEnabled,
                Image = MailOperationPresentation.Image(MailOperation.Unsnooze)
            });
            submenu.AddItem(NSMenuItem.SeparatorItem);
        }

        var now = DateTime.Now;
        var presets = SnoozePresets.ForMail(now).Select(preset => (preset, Time: SnoozePresets.FormatShort(preset.Local, now))).ToArray();
        var font = NSFont.MenuFontOfSize(0);
        var tab = SnoozeMailSheet.DetailTabLocation(font, presets.Select(static entry => (entry.preset.Title, entry.Time)));
        foreach (var (preset, time) in presets)
        {
            var untilUtc = DateTime.SpecifyKind(preset.Local, DateTimeKind.Local).ToUniversalTime();
            submenu.AddItem(new NSMenuItem(preset.Title, (_, _) => RunSnooze(MailOperation.Snooze, targets, untilUtc, false))
            {
                AttributedTitle = SnoozeMailSheet.TitleWithDetail(preset.Title, time, font, tab),
                Image = WinoIcons.Image(WinoIconGlyph.Clock, 16),
                ToolTip = $"{preset.Title}, {time}"
            });
        }

        submenu.AddItem(NSMenuItem.SeparatorItem);
        submenu.AddItem(new NSMenuItem($"{Translator.ToDoPage_ReminderPickDateTime}…", (_, _) => RunSnooze(MailOperation.Snooze, targets, null, true))
        {
            Image = WinoIcons.Image(WinoIconGlyph.Calendar, 16)
        });

        return new NSMenuItem(MailOperationDisplay.GetTitle(MailOperation.Snooze))
        {
            Submenu = submenu,
            Enabled = snooze.IsEnabled,
            Image = MailOperationPresentation.Image(MailOperation.Snooze)
        };
    }

    /// <summary>
    /// The Remind me if no reply submenu (Windows MailContextFlyoutBuilder.CreateFollowUpItem): Cancel reminder for a
    /// message that has one, the waiting times with their moment at the trailing edge, and "Pick a date and time".
    /// </summary>
    private NSMenuItem FollowUpMenuItem(MailOperationMenuItem followUp, MailOperationMenuItem? cancelFollowUp, IReadOnlyList<MailItemViewModel> targets)
    {
        var submenu = new NSMenu { AutoEnablesItems = false };
        if (cancelFollowUp is not null)
        {
            submenu.AddItem(new NSMenuItem(MailOperationDisplay.GetTitle(MailOperation.CancelFollowUp),
                (_, _) => RunSnooze(MailOperation.CancelFollowUp, targets, null, false))
            {
                Enabled = cancelFollowUp.IsEnabled,
                Image = MailOperationPresentation.Image(MailOperation.CancelFollowUp)
            });
            submenu.AddItem(NSMenuItem.SeparatorItem);
        }

        var now = DateTime.Now;
        var presets = FollowUpPresets.For(now).Select(preset => (preset, Time: SnoozePresets.FormatShort(preset.Local, now))).ToArray();
        var font = NSFont.MenuFontOfSize(0);
        var tab = SnoozeMailSheet.DetailTabLocation(font, presets.Select(static entry => (entry.preset.Title, entry.Time)));
        foreach (var (preset, time) in presets)
        {
            var dueUtc = DateTime.SpecifyKind(preset.Local, DateTimeKind.Local).ToUniversalTime();
            submenu.AddItem(new NSMenuItem(preset.Title, (_, _) => RunSnooze(MailOperation.FollowUp, targets, dueUtc, false))
            {
                AttributedTitle = SnoozeMailSheet.TitleWithDetail(preset.Title, time, font, tab),
                Image = WinoIcons.Image(WinoIconGlyph.Reminder, 16),
                ToolTip = $"{preset.Title}, {time}"
            });
        }

        submenu.AddItem(NSMenuItem.SeparatorItem);
        submenu.AddItem(new NSMenuItem($"{Translator.ToDoPage_ReminderPickDateTime}…", (_, _) => RunSnooze(MailOperation.FollowUp, targets, null, true))
        {
            Image = WinoIcons.Image(WinoIconGlyph.Calendar, 16)
        });

        return new NSMenuItem(MailOperationDisplay.GetTitle(MailOperation.FollowUp))
        {
            Submenu = submenu,
            Enabled = followUp.IsEnabled,
            Image = MailOperationPresentation.Image(MailOperation.FollowUp)
        };
    }

    private void RunSnooze(MailOperation operation, IReadOnlyList<MailItemViewModel> targets, DateTime? untilUtc, bool pickCustom)
        => Observe(ViewModel.ExecuteMailOperationAsync(new MailOperationPreperationRequest(operation, targets.Select(static item => item.MailCopy))
        {
            SnoozeUntilUtc = untilUtc,
            StartSnoozeAtCustomTime = pickCustom
        }));

    private NSMenuItem ContextMenuItem(MailOperationMenuItem action, string title, IReadOnlyList<MailItemViewModel> targets,
        MailItemViewModel item, NSView? anchor)
    {
        var operation = action.Operation;
        var menuItem = new NSMenuItem(operation is MailOperation.Move or MailOperation.BlockSender ? $"{title}…" : title, (_, _) => RunOperation(operation, targets, item, anchor))
        {
            Enabled = action.IsEnabled,
            Image = MailOperationPresentation.Image(operation)
        };
        if (operation is MailOperation.SoftDelete or MailOperation.HardDelete or MailOperation.DiscardLocalDraft)
        {
            menuItem.AttributedTitle = new NSAttributedString(menuItem.Title, new NSStringAttributes
            {
                ForegroundColor = NSColor.SystemRed,
                Font = NSFont.MenuFontOfSize(0)
            });
        }
        return menuItem;
    }

#if DEBUG
    private static string DescribeMenu(NSMenu menu)
        => string.Join(" | ", menu.Items.Select(DescribeItem));

    private static string DescribeItem(NSMenuItem item)
    {
        if (item.IsSeparatorItem) return "---";
        var text = item.Title + (item.Enabled ? string.Empty : "[off]") + (item.AttributedTitle is null ? string.Empty : "[red]");
        return item.HasSubmenu ? $"{text}{{{string.Join(", ", item.Submenu!.Items.Select(DescribeItem))}}}" : text;
    }

    private static string Close(NSMenu menu)
    {
        menu.CancelTracking();
        return "closed";
    }
#endif

    // ---- Categories (Windows MailContextFlyoutBuilder.CreateCategoriesItem) ----

    private int _categoryMenuVersion;

    /// <summary>
    /// Adds the Category submenu. The menu is built synchronously, so the categories load in the
    /// background and fill the submenu while the menu is open; the item hides when there are none
    /// (including a mixed-account selection) or the load fails.
    /// </summary>
    private void AddCategoryMenu(NSMenu menu, IReadOnlyList<MailItemViewModel> targets)
    {
        var separator = NSMenuItem.SeparatorItem;
        var submenu = new NSMenu { AutoEnablesItems = false };
        submenu.AddItem(new NSMenuItem(Translator.MacOS_MailList_CategoriesLoading) { Enabled = false });
        var item = new NSMenuItem(Translator.MailCategoryMenuItem)
        {
            Submenu = submenu,
            Image = WinoIcons.Image(WinoIconGlyph.SpecialFolderCategory, 16)
        };
        menu.AddItem(separator);
        menu.AddItem(item);
        int version = ++_categoryMenuVersion;
        _ = LoadCategoryMenuAsync(menu, separator, item, submenu, targets, version);
    }

    private async Task LoadCategoryMenuAsync(NSMenu menu, NSMenuItem separator, NSMenuItem item, NSMenu submenu,
        IReadOnlyList<MailItemViewModel> targets, int version)
    {
        IReadOnlyList<MailCategory> categories = [];
        IReadOnlyCollection<Guid> assigned = [];
        bool failed = false;
        try { (categories, assigned) = await ViewModel.GetAvailableCategoriesAsync(targets).ConfigureAwait(false); }
        catch (Exception exception)
        {
            failed = true;
            ReportError(exception);
        }

        // The main queue also runs while the menu tracks the mouse, so an open menu fills in place.
        CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (_released || version != _categoryMenuVersion || _contextMenuDelegate is null
                || !ReferenceEquals(menu.Delegate, _contextMenuDelegate)) return;
            if (failed || categories.Count == 0)
            {
                separator.Hidden = true;
                item.Hidden = true;
                return;
            }
            submenu.RemoveAllItems();
            var favorites = categories.Where(static category => category.IsFavorite).ToArray();
            var others = categories.Where(static category => !category.IsFavorite).ToArray();
            foreach (var category in favorites) submenu.AddItem(CategoryItem(category, assigned, targets));
            if (favorites.Length > 0 && others.Length > 0) submenu.AddItem(NSMenuItem.SeparatorItem);
            foreach (var category in others) submenu.AddItem(CategoryItem(category, assigned, targets));
        });
    }

    private NSMenuItem CategoryItem(MailCategory category, IReadOnlyCollection<Guid> assigned, IReadOnlyList<MailItemViewModel> targets)
    {
        // Captured at build time on purpose: the menu closes after a click and is rebuilt on the next open.
        bool assignedToAll = assigned.Contains(category.Id);
        var menuItem = new NSMenuItem(category.Name ?? string.Empty,
            (_, _) => Observe(ViewModel.ToggleCategoryAssignmentAsync(category, targets, assignedToAll)))
        {
            State = assignedToAll ? NSCellStateValue.On : NSCellStateValue.Off,
            Image = CategoryImage(category)
        };
        return menuItem;
    }

    /// <summary>A 12pt dot in the category colour; the tinted category glyph when the colour is missing.</summary>
    private static NSImage? CategoryImage(MailCategory category)
    {
        if (WinoStyle.FromHexString(category.BackgroundColorHex) is not { } color)
            return WinoIcons.Image(WinoIconGlyph.SpecialFolderCategory, 14, WinoStyle.FromHexString(category.TextColorHex));
        var image = NSImage.ImageWithSize(new CoreGraphics.CGSize(12, 12), false, rect =>
        {
            color.SetFill();
            NSBezierPath.FromOvalInRect(rect.Inset(1, 1)).Fill();
            return true;
        });
        image.AccessibilityDescription = category.Name;
        return image;
    }

    private sealed class MailContextMenuDelegate(MailListPageViewController owner) : NSMenuDelegate
    {
        public override void MenuWillHighlightItem(NSMenu menu, NSMenuItem item)
        {
        }

        public override void NeedsUpdate(NSMenu menu) => owner.BuildContextMenu(menu);
    }
}
