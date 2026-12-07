using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Menus;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reminders;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.Core;
using Wino.Mail.Controls.UIKit.MailList;
using Wino.Mail.UIKit.Phone.Shell;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Phone.Mail;

public sealed partial class MailListPageViewController
{
    private UIBarButtonItem? _mailboxesItem;
    private UIBarButtonItem? _cancelItem;
    private UIBarButtonItem? _filterBarItem;
    private UIBarButtonItem? _selectBarItem;
    private UIBarButtonItem? _selectAllItem;
    private bool _enteringSelectionByInteraction;
    private UINavigationController? _moveSheet;
    private UINavigationController? _filterSheet;
    private UIBarButtonItem[] _editToolbar = [];
    private UIButton[] _editButtons = [];

    // ---- Navigation bar and edit mode ----

    /// <summary>True while the list is in edit (multi-select) mode.</summary>
    internal bool IsInSelectionMode => _selectionMode;

    /// <summary>
    /// The compact bar: the shell's account avatar (drawer with Mailboxes) leading, the folder name, and the search glyph
    /// trailing, with Filter and Select beside it when the folder has no Focused/Other. Edit mode swaps
    /// them for Select All, "N selected" and Cancel. The select button itself sits in the header row of the zone.
    /// </summary>
    private void BuildBarItems()
    {
        _filterBarItem = PhoneBarItems.MenuButton(WinoIconGlyph.Filter, Translator.Accessibility_FilterMessages, _filterButton.Menu ?? UIMenu.Create([]));
        _selectBarItem = PhoneBarItems.Button(WinoIconGlyph.CheckmarkCircle, Translator.Buttons_Multiselect, () => ViewModel.IsMultiSelectionModeEnabled = true);
        _cancelItem = PhoneBarItems.Button(WinoIconGlyph.Dismiss, Translator.Buttons_Cancel, () => ViewModel.IsMultiSelectionModeEnabled = false);
        _selectAllItem = PhoneBarItems.Button(WinoIconGlyph.CheckmarkCircle, Translator.MacOSMenu_SelectAll, ToggleSelectAll);
        var more = PhoneBarItems.RowButton(WinoIconGlyph.More, Translator.More, null);
        more.Menu = UIMenu.Create([UIDeferredMenuElement.CreateUncached(completion => completion(SelectionMenuElements(ViewModel.SelectedItems.ToArray())))]);
        _editButtons =
        [
            PhoneBarItems.RowButton(WinoIconGlyph.Archive, Translator.MailOperation_Archive, () => RunOnSelection(ViewModel.IsArchiveSpecialFolder ? MailOperation.UnArchive : MailOperation.Archive)),
            PhoneBarItems.RowButton(WinoIconGlyph.Delete, Translator.MailOperation_Delete, () => RunOnSelection(MailOperation.SoftDelete)),
            PhoneBarItems.RowButton(WinoIconGlyph.Move, Translator.MailOperation_Move, () => ShowMoveSheet(ViewModel.SelectedItems.ToArray())),
            PhoneBarItems.RowButton(WinoIconGlyph.Flag, Translator.MailOperation_Flag, () =>
                RunOnSelection(ViewModel.SelectedItems.All(static item => item.IsFlagged) ? MailOperation.ClearFlag : MailOperation.SetFlag)),
            PhoneBarItems.RowButton(WinoIconGlyph.MarkRead, Translator.MailOperation_MarkAsRead, () =>
                RunOnSelection(ViewModel.SelectedItems.All(static item => item.IsRead) ? MailOperation.MarkAsUnread : MailOperation.MarkAsRead)),
            more
        ];
        _editToolbar = PhoneBarItems.Row(_editButtons);
        ApplyNavigationItems();
    }

    /// <summary>The shell's account avatar, which leads the bar outside edit mode and opens the drawer.</summary>
    internal bool HasMenuItem => _mailboxesItem is not null;

    internal void SetMenuItem(UIBarButtonItem item)
    {
        _mailboxesItem = item;
        ApplyNavigationItems();
    }

    private void ApplyNavigationItems()
    {
        if (_filterBarItem is null || _selectBarItem is null || _cancelItem is null || _selectAllItem is null) return;
        if (_selectionMode)
        {
            NavigationItem.SetHidesBackButton(true, true);
            NavigationItem.SetLeftBarButtonItems([_cancelItem], true);
            NavigationItem.SetRightBarButtonItems([_selectAllItem], true);
        }
        else
        {
            NavigationItem.SetHidesBackButton(false, true);
            NavigationItem.SetLeftBarButtonItems(_mailboxesItem is { } avatar ? [avatar] : [], true);
            // With Focused/Other the zone's header row holds the filter and Select; without it the row is gone and they join
            // the search glyph in the bar (Outlook). New message is the floating button.
            NavigationItem.SetRightBarButtonItems(HasPivots ? [] : [_selectBarItem, _filterBarItem], false);
        }
        ApplyHeaderRow();
    }

    /// <summary>
    /// Edit mode: the table's own editing with multiple selection (selection circles, one-finger drags over the circles
    /// and two-finger pans select ranges, like Mail and Photos), the selection toolbar in place of the tab bar and no
    /// swipe actions. The selection reaches the shared ViewModel through <see cref="SyncSelectionFromTable"/>.
    /// </summary>
    private void ApplySelectionMode(bool enabled)
    {
        if (_selectionMode == enabled && IsViewLoaded && _table.Editing == enabled) return;
        _selectionMode = enabled;
        if (enabled) SetHeaderCollapsed(false);
        PhoneShellViewController.Of(this)?.UpdateFloatingButton();
        _page.AvoidsFloatingButton = !enabled;
        // A two-finger pan that starts edit mode selects as it goes; only the button and the ViewModel start from nothing.
        if (!_enteringSelectionByInteraction) ClearSelection();
        if (_table.Editing != enabled) _table.SetEditing(enabled, true);
        foreach (var cell in _table.VisibleCells.OfType<WinoMailRowCell>()) cell.IsSelectionMode = enabled;
        // The check narrows the text column, which can wrap the tile line.
        NoteHeightsChanged();
        ToolbarItems = enabled ? _editToolbar : [];
        // The selection toolbar takes the tab bar's place, as the reader toolbar does.
        if (TabBarController is { } tabs)
        {
            if (OperatingSystem.IsIOSVersionAtLeast(18)) tabs.SetTabBarHidden(enabled, true);
            else tabs.TabBar.Hidden = enabled;
        }
        NavigationController?.SetToolbarHidden(!enabled, true);
        ApplyNavigationItems();
        UpdateEditToolbar();
        UpdateTitle();
    }

    private void UpdateEditToolbar()
    {
        bool any = ViewModel.SelectedItemsCount > 0 && !SelectionTakesNoActions;
        foreach (var button in _editButtons) button.Enabled = any;
        if (_selectAllItem is not null)
        {
            bool allSelected = any && ViewModel.IsAllItemsSelected;
            _selectAllItem.AccessibilityLabel = allSelected ? Translator.Buttons_UnselectAll : Translator.MacOSMenu_SelectAll;
            _selectAllItem.Image = WinoIcons.TemplateImage(allSelected ? WinoIconGlyph.CheckmarkCircleFilled : WinoIconGlyph.CheckmarkCircle, 22);
            _selectAllItem.TintColor = allSelected ? WinoStyle.Accent : null;
        }
    }

    /// <summary>The table's multiple-selection interaction (two-finger pan) began: enter edit mode keeping its selection.</summary>
    private void BeginSelectionByInteraction()
    {
        if (_selectionMode) return;
        // Applied here, synchronously, so the pan's rows are not cleared; the ViewModel binding then finds it applied.
        _enteringSelectionByInteraction = true;
        try { ApplySelectionMode(true); }
        finally { _enteringSelectionByInteraction = false; }
        ViewModel.IsMultiSelectionModeEnabled = true;
    }

    private void ToggleSelectAll()
    {
        if (ViewModel.IsAllItemsSelected && ViewModel.SelectedItemsCount > 0) ClearSelection();
        else SelectAllRows();
    }

    void IPhoneFloatingActionPage.FloatingActionInvoked() => Compose();

    private void Compose()
    {
        if (_mailClient is { } mail) Observe(mail.OnMenuItemInvokedAsync(mail.CreatePrimaryMenuItem));
    }

    // ---- Operations ----

    private void RunOnSelection(MailOperation operation)
    {
        if (ViewModel.SelectedItemsCount == 0 || SelectionTakesNoActions) return;
        Observe(ViewModel.ExecuteMailOperationCommand.ExecuteAsync(operation));
        if (_selectionMode && operation is MailOperation.Archive or MailOperation.UnArchive or MailOperation.SoftDelete or MailOperation.HardDelete)
            ViewModel.IsMultiSelectionModeEnabled = false;
    }

    /// <summary>Runs an operation on explicit targets (swipe, long press), like the Mac list.</summary>
    private void RunOperation(MailOperation operation, IReadOnlyList<MailItemViewModel> items, MailItemViewModel? composeTarget)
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
                ShowMoveSheet(items);
                return;
            default:
                Observe(ViewModel.ExecuteMailOperationAsync(new MailOperationPreperationRequest(operation, items.Select(static item => item.MailCopy))));
                return;
        }
    }

    /// <summary>A row whose messages the server holds until their send time offers no swipe, long press or menu (Windows MailListPage).</summary>
    private static bool TakesNoActions(MailListRow row)
    {
        var leaves = Leaves(row);
        return leaves.Count > 0 && leaves.All(static leaf => leaf.TakesNoActions);
    }

    private bool SelectionTakesNoActions => ViewModel.SelectedItems.Any(static item => item.IsServerScheduledSend);

    private static IReadOnlyList<MailItemViewModel> Leaves(MailListRow row)
        => (row.IsThreadHead ? row.LeafItems : new[] { row.SourceItem }).OfType<MailItemViewModel>().ToArray();

    /// <summary>The mails a long press or swipe acts on: a thread's leaves, the edit-mode selection, or the row.</summary>
    private IReadOnlyList<MailItemViewModel> Targets(MailListRow row)
    {
        if (row.IsThreadHead) return Leaves(row);
        if (row.SourceItem is not MailItemViewModel item) return Array.Empty<MailItemViewModel>();
        return _selectionMode && ViewModel.IsMailSelected(item.UniqueId) ? ViewModel.SelectedItems.ToArray() : new[] { item };
    }

    // ---- Swipe actions (the shared swipe preference; trailing adds More) ----

    private UISwipeActionsConfiguration? SwipeActions(NSIndexPath indexPath, bool leading)
    {
        if (_selectionMode || RowAt(indexPath) is not { } row || TakesNoActions(row)) return null;
        var operation = ViewModel.ResolveSwipeOperation(row, leading);
        if (operation == MailOperation.None) return null;
        var primary = Swipe(operation, () => Observe(ViewModel.ExecuteSwipeAsync(row, leading)));
        UIContextualAction[] actions = leading ? [primary] : [primary, SwipeMore(row, Leaves(row), row.SourceItem as MailItemViewModel, operation)];
        var configuration = UISwipeActionsConfiguration.FromActions(actions);
        configuration.PerformsFirstActionWithFullSwipe = true;
        return configuration;
    }

    private static UIContextualAction Swipe(MailOperation operation, Action run)
    {
        var title = operation == MailOperation.SetFlag ? Translator.MailOperation_Flag : MailOperationDisplay.GetTitle(operation);
        bool destructive = operation is MailOperation.SoftDelete or MailOperation.HardDelete;
        var action = UIContextualAction.FromContextualActionStyle(destructive ? UIContextualActionStyle.Destructive : UIContextualActionStyle.Normal, title, (_, _, done) =>
        {
            run();
            done(true);
        });
        action.BackgroundColor = operation switch
        {
            MailOperation.SoftDelete or MailOperation.HardDelete => UIColor.SystemRed,
            MailOperation.Archive or MailOperation.UnArchive => UIColor.SystemGreen,
            MailOperation.SetFlag or MailOperation.ClearFlag => UIColor.SystemOrange,
            _ => WinoStyle.Accent
        };
        if (MailOperationDisplay.GetGlyph(operation) is var glyph && glyph != WinoIconGlyph.None)
            action.Image = WinoIcons.TemplateImage(glyph, 20);
        return action;
    }

    /// <summary>The trailing More action: an action sheet with the rest of the shared actions for the row.</summary>
    private UIContextualAction SwipeMore(MailListRow row, IReadOnlyList<MailItemViewModel> items, MailItemViewModel? composeTarget, MailOperation swiped)
    {
        var action = UIContextualAction.FromContextualActionStyle(UIContextualActionStyle.Normal, Translator.More, (_, _, done) =>
        {
            done(true);
            var sheet = UIAlertController.Create(null, null, UIAlertControllerStyle.ActionSheet);
            foreach (var available in ViewModel.GetAvailableMailActions(items))
            {
                if (available.Operation == MailOperation.Seperator || available.Operation == swiped || !available.IsEnabled) continue;
                var title = MailOperationDisplay.GetTitle(available.Operation);
                if (string.IsNullOrEmpty(title)) continue;
                var operation = available.Operation;
                sheet.AddAction(UIAlertAction.Create(AsksForMore(operation) ? $"{title}…" : title, UIAlertActionStyle.Default,
                    _ => RunOperation(operation, items, composeTarget)));
            }
            bool allPinned = items.All(static item => item.MailCopy.IsPinned);
            sheet.AddAction(UIAlertAction.Create(allPinned ? Translator.FolderOperation_Unpin : Translator.FolderOperation_Pin, UIAlertActionStyle.Default,
                _ => Observe(ViewModel.ChangePinnedStatusAsync(items, !allPinned))));
            if (PersonTarget(items) is { } person)
                sheet.AddAction(UIAlertAction.Create(Translator.PersonHub_ShowPerson, UIAlertActionStyle.Default, _ => ShowPerson(person, row)));
            sheet.AddAction(UIAlertAction.Create(Translator.Buttons_Cancel, UIAlertActionStyle.Cancel, null));
            if (sheet.PopoverPresentationController is { } popover && IndexPathOf(row) is { } indexPath && _table.CellAt(indexPath) is { } cell)
            {
                popover.SourceView = cell;
                popover.SourceRect = cell.Bounds;
            }
            PresentViewController(sheet, true, null);
        });
        action.BackgroundColor = UIColor.SystemGray;
        action.Image = WinoIcons.TemplateImage(WinoIconGlyph.More, 20);
        return action;
    }

    // ---- Long press: edit mode (Outlook) ----

    /// <summary>
    /// A long press on a mail enters edit mode with that mail selected (owner review of 18 Oct 2026, Outlook); the
    /// actions live in the edit toolbar and its More menu, and in the row's More swipe.
    /// </summary>
    private void RowLongPressed(UILongPressGestureRecognizer recognizer)
    {
        if (recognizer.State != UIGestureRecognizerState.Began || _selectionMode || _released) return;
        if (_table.IndexPathForRowAtPoint(recognizer.LocationInView(_table)) is not { } indexPath || RowAt(indexPath) is not { } row || TakesNoActions(row)) return;
        BeginSelectionByInteraction();
        _table.SelectRow(indexPath, false, UITableViewScrollPosition.None);
        SyncSelectionFromTable();
        var haptics = OperatingSystem.IsIOSVersionAtLeast(17, 5)
            ? UIImpactFeedbackGenerator.GetFeedbackGenerator(UIImpactFeedbackStyle.Medium, _table)
#pragma warning disable CA1422 // The view-bound generator exists only from iOS 17.5; the plain one still works before it.
            : new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Medium);
#pragma warning restore CA1422
        haptics.ImpactOccurred();
    }

    /// <summary>
    /// The shared actions for <paramref name="targets"/> the edit toolbar does not show: Reply, Reply all and Forward, the
    /// Create submenu, then Pin and the Category submenu. Archive, Delete and Move are on the toolbar, and Flag and Read are
    /// state buttons there, so they stay out.
    /// </summary>
    private UIMenuElement[] SelectionMenuElements(IReadOnlyList<MailItemViewModel> targets, MailItemViewModel? composeTarget = null)
    {
        if (targets.Count == 0 || targets.Any(static item => item.IsServerScheduledSend)) return [];
        var elements = new List<UIMenuElement>();
        var group = new List<UIMenuElement>();
        var actions = ViewModel.GetAvailableMailActions(targets).ToArray();
        for (int index = 0; index < actions.Length; index++)
        {
            var available = actions[index];
            if (available.Placement == MailOperationMenuPlacement.CreateSubmenu)
            {
                var children = new List<MailOperationMenuItem>();
                while (index < actions.Length && actions[index].Placement == MailOperationMenuPlacement.CreateSubmenu) children.Add(actions[index++]);
                index--;
                group.Add(CreateSubmenu(MailOperationMenuPlacement.CreateSubmenu, children, targets, composeTarget));
                continue;
            }
            if (available.Operation == MailOperation.Snooze)
            {
                MailOperationMenuItem? unsnooze = null;
                if (index + 1 < actions.Length && actions[index + 1].Operation == MailOperation.Unsnooze) unsnooze = actions[++index];
                group.Add(SnoozeSubmenu(available, unsnooze, targets));
                continue;
            }
            if (available.Operation == MailOperation.FollowUp)
            {
                MailOperationMenuItem? cancelFollowUp = null;
                if (index + 1 < actions.Length && actions[index + 1].Operation == MailOperation.CancelFollowUp) cancelFollowUp = actions[++index];
                group.Add(FollowUpSubmenu(available, cancelFollowUp, targets));
                continue;
            }
            if (available.Operation == MailOperation.Seperator)
            {
                if (group.Count > 0) elements.Add(PhoneBarItems.Inline(group.ToArray()));
                group = [];
                continue;
            }
            if (available.Operation is MailOperation.Archive or MailOperation.UnArchive or MailOperation.SoftDelete or MailOperation.Move
                or MailOperation.SetFlag or MailOperation.ClearFlag or MailOperation.MarkAsRead or MailOperation.MarkAsUnread) continue;
            var title = MailOperationDisplay.GetTitle(available.Operation);
            if (string.IsNullOrEmpty(title)) continue;
            var operation = available.Operation;
            group.Add(PhoneBarItems.Action(AsksForMore(operation) ? $"{title}…" : title, MailOperationDisplay.GetGlyph(operation),
                () => RunOperation(operation, targets, composeTarget), available.IsEnabled,
                operation is MailOperation.SoftDelete or MailOperation.HardDelete));
        }
        if (group.Count > 0) elements.Add(PhoneBarItems.Inline(group.ToArray()));

        bool allPinned = targets.All(static target => target.MailCopy.IsPinned);
        var pin = PhoneBarItems.Action(allPinned ? Translator.FolderOperation_Unpin : Translator.FolderOperation_Pin, allPinned ? WinoIconGlyph.UnPin : WinoIconGlyph.Pin,
            () => Observe(ViewModel.ChangePinnedStatusAsync(targets, !allPinned)));
        elements.Add(PhoneBarItems.Inline(pin, CategoryMenu(targets)));
        if (PersonTarget(targets) is { } person)
            elements.Add(PhoneBarItems.Inline(PhoneBarItems.Action(Translator.PersonHub_ShowPerson, WinoIconGlyph.Person, () => ShowPerson(person, null))));
        return elements.ToArray();
    }

    /// <summary>The one mail whose sender "Show person" opens; null for several mails or a mail without a sender address.</summary>
    private static MailItemViewModel? PersonTarget(IReadOnlyList<MailItemViewModel> targets)
        => targets.Count == 1 && !string.IsNullOrWhiteSpace(targets[0].MailCopy.FromAddress) ? targets[0] : null;

    /// <summary>Opens the person hub for the sender of <paramref name="item"/>, anchored to its row when there is one.</summary>
    private void ShowPerson(MailItemViewModel item, MailListRow? row)
    {
        UIView? anchor = row is not null && IndexPathOf(row) is { } indexPath ? _table.CellAt(indexPath) : null;
        var name = string.IsNullOrWhiteSpace(item.MailCopy.FromName) ? null : item.MailCopy.FromName;
        _personHub.Show(this, anchor, item.MailCopy.FromAddress, name, null, item.MailCopy.AssignedAccount?.Id);
    }

    private static bool AsksForMore(MailOperation operation) => operation is MailOperation.Move or MailOperation.Snooze or MailOperation.FollowUp or MailOperation.BlockSender;

    /// <summary>
    /// The Snooze submenu (Windows MailContextFlyoutBuilder.CreateSnoozeItem, Mac SnoozeMenuItem): Unsnooze for a snoozed
    /// conversation, the presets with their time as the subtitle, and "Pick a date and time", which opens the Snooze until
    /// sheet with the calendar shown.
    /// </summary>
    private UIMenu SnoozeSubmenu(MailOperationMenuItem snooze, MailOperationMenuItem? unsnooze, IReadOnlyList<MailItemViewModel> targets)
    {
        var groups = new List<UIMenuElement>();
        if (unsnooze is not null)
            groups.Add(PhoneBarItems.Inline(PhoneBarItems.Action(MailOperationDisplay.GetTitle(MailOperation.Unsnooze), MailOperationDisplay.GetGlyph(MailOperation.Unsnooze),
                () => RunSnooze(MailOperation.Unsnooze, targets, null, false), unsnooze.IsEnabled)));

        var now = DateTime.Now;
        var presets = new List<UIMenuElement>();
        foreach (var preset in SnoozePresets.ForMail(now))
        {
            var untilUtc = DateTime.SpecifyKind(preset.Local, DateTimeKind.Local).ToUniversalTime();
            var action = PhoneBarItems.Action(preset.Title, WinoIconGlyph.Clock, () => RunSnooze(MailOperation.Snooze, targets, untilUtc, false), snooze.IsEnabled);
            action.Subtitle = SnoozePresets.FormatShort(preset.Local, now);
            presets.Add(action);
        }
        groups.Add(PhoneBarItems.Inline(presets.ToArray()));
        groups.Add(PhoneBarItems.Inline(PhoneBarItems.Action($"{Translator.ToDoPage_ReminderPickDateTime}…", WinoIconGlyph.Calendar,
            () => RunSnooze(MailOperation.Snooze, targets, null, true), snooze.IsEnabled)));

        return UIMenu.Create(MailOperationDisplay.GetTitle(MailOperation.Snooze), WinoIcons.TemplateImage(MailOperationDisplay.GetGlyph(MailOperation.Snooze), 18),
            UIMenuIdentifier.None, default, groups.ToArray());
    }

    /// <summary>
    /// The "Remind me if no reply" submenu (Windows MailContextFlyoutBuilder.CreateFollowUpItem): Cancel reminder when one
    /// is set, the waiting times with their due time as the subtitle, and "Pick a date and time".
    /// </summary>
    private UIMenu FollowUpSubmenu(MailOperationMenuItem followUp, MailOperationMenuItem? cancelFollowUp, IReadOnlyList<MailItemViewModel> targets)
    {
        var groups = new List<UIMenuElement>();
        if (cancelFollowUp is not null)
            groups.Add(PhoneBarItems.Inline(PhoneBarItems.Action(MailOperationDisplay.GetTitle(MailOperation.CancelFollowUp), MailOperationDisplay.GetGlyph(MailOperation.CancelFollowUp),
                () => RunSnooze(MailOperation.CancelFollowUp, targets, null, false), cancelFollowUp.IsEnabled)));

        var now = DateTime.Now;
        var presets = new List<UIMenuElement>();
        foreach (var preset in FollowUpPresets.For(now))
        {
            var dueUtc = DateTime.SpecifyKind(preset.Local, DateTimeKind.Local).ToUniversalTime();
            var action = PhoneBarItems.Action(preset.Title, WinoIconGlyph.Reminder, () => RunSnooze(MailOperation.FollowUp, targets, dueUtc, false), followUp.IsEnabled);
            action.Subtitle = SnoozePresets.FormatShort(preset.Local, now);
            presets.Add(action);
        }
        groups.Add(PhoneBarItems.Inline(presets.ToArray()));
        groups.Add(PhoneBarItems.Inline(PhoneBarItems.Action($"{Translator.ToDoPage_ReminderPickDateTime}…", WinoIconGlyph.Calendar,
            () => RunSnooze(MailOperation.FollowUp, targets, null, true), followUp.IsEnabled)));

        return UIMenu.Create(MailOperationDisplay.GetTitle(MailOperation.FollowUp), WinoIcons.TemplateImage(MailOperationDisplay.GetGlyph(MailOperation.FollowUp), 18),
            UIMenuIdentifier.None, default, groups.ToArray());
    }

    private void RunSnooze(MailOperation operation, IReadOnlyList<MailItemViewModel> targets, DateTime? untilUtc, bool pickCustom)
        => Observe(RunSnoozeAsync(operation, targets, untilUtc, pickCustom));

    private async Task RunSnoozeAsync(MailOperation operation, IReadOnlyList<MailItemViewModel> targets, DateTime? untilUtc, bool pickCustom)
    {
        if (targets.Count == 0) return;
        await ViewModel.ExecuteMailOperationAsync(new MailOperationPreperationRequest(operation, targets.Select(static item => item.MailCopy))
        {
            SnoozeUntilUtc = untilUtc,
            StartSnoozeAtCustomTime = pickCustom
        });
        // Snoozed rows leave the list; the selection they were picked from has nothing left to act on.
        if ((operation is MailOperation.Snooze or MailOperation.Unsnooze) && _selectionMode && !_released) ViewModel.IsMultiSelectionModeEnabled = false;
    }

    /// <summary>The Create submenu (Task, Event) that sits below Move.</summary>
    private UIMenu CreateSubmenu(MailOperationMenuPlacement placement, IReadOnlyList<MailOperationMenuItem> children,
        IReadOnlyList<MailItemViewModel> targets, MailItemViewModel? composeTarget)
    {
        var actions = new List<UIMenuElement>(children.Count);
        foreach (var child in children)
        {
            var title = MailOperationDisplay.GetSubmenuItemTitle(child.Operation);
            if (string.IsNullOrEmpty(title)) continue;
            var operation = child.Operation;
            actions.Add(PhoneBarItems.Action(title, MailOperationDisplay.GetGlyph(operation), () => RunOperation(operation, targets, composeTarget), child.IsEnabled));
        }
        return UIMenu.Create(MailOperationDisplay.GetSubmenuTitle(placement), WinoIcons.TemplateImage(MailOperationDisplay.GetSubmenuGlyph(placement), 18),
            UIMenuIdentifier.None, default, actions.ToArray());
    }

    /// <summary>The Category submenu; categories load when it opens and it says so while there are none.</summary>
    private UIMenu CategoryMenu(IReadOnlyList<MailItemViewModel> targets)
    {
        var deferred = UIDeferredMenuElement.CreateUncached(completion => Observe(LoadCategoriesAsync(targets, completion)));
        return UIMenu.Create(Translator.MailCategoryMenuItem, WinoIcons.TemplateImage(WinoIconGlyph.SpecialFolderCategory, 18), UIMenuIdentifier.None,
            default, [deferred]);
    }

    private async Task LoadCategoriesAsync(IReadOnlyList<MailItemViewModel> targets, UIDeferredMenuElementCompletionHandler completion)
    {
        IReadOnlyList<MailCategory> categories = Array.Empty<MailCategory>();
        IReadOnlyCollection<Guid> assigned = Array.Empty<Guid>();
        try { (categories, assigned) = await ViewModel.GetAvailableCategoriesAsync(targets); }
        catch (Exception exception) { ReportError(exception); }
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            // No categories (or a mixed-account selection): the submenu stays empty, like the Mac's hidden item.
            if (categories.Count == 0)
            {
                completion([]);
                return;
            }
            var favorites = categories.Where(static category => category.IsFavorite).Select(category => CategoryAction(category, assigned, targets)).ToArray();
            var others = categories.Where(static category => !category.IsFavorite).Select(category => CategoryAction(category, assigned, targets)).ToArray();
            var elements = new List<UIMenuElement>();
            if (favorites.Length > 0) elements.Add(PhoneBarItems.Inline(favorites));
            if (others.Length > 0) elements.Add(PhoneBarItems.Inline(others));
            completion(elements.ToArray());
        });
    }

    private UIMenuElement CategoryAction(MailCategory category, IReadOnlyCollection<Guid> assigned, IReadOnlyList<MailItemViewModel> targets)
    {
        bool assignedToAll = assigned.Contains(category.Id);
        var color = WinoStyle.FromHexString(category.BackgroundColorHex);
        var image = color is null
            ? WinoIcons.TemplateImage(WinoIconGlyph.SpecialFolderCategory, 18)
            : new UIGraphicsImageRenderer(new CoreGraphics.CGSize(14, 14)).CreateImage(_ =>
            {
                color.SetFill();
                UIBezierPath.FromOval(new CoreGraphics.CGRect(1, 1, 12, 12)).Fill();
            }).ImageWithRenderingMode(UIImageRenderingMode.AlwaysOriginal);
        var action = UIAction.Create(category.Name ?? string.Empty, image, null, _ => Observe(ViewModel.ToggleCategoryAssignmentAsync(category, targets, assignedToAll)));
        action.State = assignedToAll ? UIMenuElementState.On : UIMenuElementState.Off;
        return action;
    }

    // ---- Move (a sheet-presented folder picker over the shared folder structure) ----

    private void ShowMoveSheet(IReadOnlyList<MailItemViewModel> items)
    {
        var mails = items.Select(static item => item.MailCopy).ToArray();
        if (!TryShowMove(mails))
        {
            // Mixed accounts: the shared path picks the folder (or reports the problem).
            if (mails.Length > 0) Observe(ViewModel.ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.Move, mails)));
        }
    }

    /// <summary>
    /// Opens the Move sheet for <paramref name="mails"/> (the list's Move and, through <see cref="PhoneMailMovePresenter"/>,
    /// the reader toolbar's Move). False when the mails span accounts or there are none.
    /// </summary>
    internal bool TryShowMove(IReadOnlyList<MailCopy> mails)
    {
        if (_released || mails.Count == 0) return false;
        var accountIds = mails.Select(static mail => mail.AssignedAccount?.Id).Distinct().ToArray();
        if (accountIds.Length != 1 || accountIds[0] is not Guid accountId) return false;
        Observe(ShowMoveSheetAsync(mails, accountId));
        return true;
    }

    private async Task ShowMoveSheetAsync(IReadOnlyList<MailCopy> mails, Guid accountId)
    {
        IReadOnlyList<IMailItemFolder> folders = await _folderService.GetFolderStructureForDisplayAsync(accountId);
        var sourceFolderIds = mails.Select(static mail => mail.AssignedFolder?.Id).OfType<Guid>().ToHashSet();
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (_released) return;
            DismissMoveSheet();
            var account = mails[0].AssignedAccount;
            var context = new MoveFolderSheetContext(mails.Count, mails.Count == 1 ? mails[0].Subject : null, account?.Name, account?.Address);
            var picker = new MoveFolderSheetViewController(folders, sourceFolderIds, context, folder =>
            {
                DismissMoveSheet();
                Observe(ViewModel.ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.Move, mails, moveTargetFolder: folder)));
                if (_selectionMode) ViewModel.IsMultiSelectionModeEnabled = false;
            }, DismissMoveSheet);
            _moveSheet = _host.PresentSheet(picker, PhoneSheetSize.MediumAndLarge, () => _moveSheet = null);
        });
    }

    private void DismissMoveSheet()
    {
        if (_moveSheet is not { } sheet) return;
        _moveSheet = null;
        _ = _host.DismissSheetAsync(sheet);
    }

    private void DismissOwnSheets()
    {
        DismissMoveSheet();
        DismissFilterSheet();
    }
}
