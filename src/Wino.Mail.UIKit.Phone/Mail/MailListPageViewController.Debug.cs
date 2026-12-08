using UIKit;
using Wino.Core.Domain.Enums;
#if DEBUG
using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels.Data;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;
#endif

namespace Wino.Mail.UIKit.Phone.Mail;

public sealed partial class MailListPageViewController
{
    /// <summary>
    /// Debug bridge commands for the Simulator: selectmail N (opens row N as a tap does) · mailop OPERATION ·
    /// mailinfo · editmode on|off · selectall · search TEXT · searchclear · filters · movesheet · readerbar ·
    /// expand N · listbar.
    /// </summary>
#if DEBUG
    private static string DescribeMenuElement(UIMenuElement element) => element switch
    {
        UIMenu menu when menu.Options.HasFlag(UIMenuOptions.DisplayInline) => "[" + string.Join(", ", menu.Children.Select(DescribeMenuElement)) + "]",
        UIMenu menu => $"{menu.Title}{{{string.Join(", ", menu.Children.Select(DescribeMenuElement))}}}",
        UIAction action => action.Title
            + (action.Attributes.HasFlag(UIMenuElementAttributes.Destructive) ? "[red]" : string.Empty)
            + (action.Attributes.HasFlag(UIMenuElementAttributes.Disabled) ? "[off]" : string.Empty),
        _ => element.GetType().Name,
    };
#endif

    private void RegisterDebugCommands()
    {
#if DEBUG
        UIKitDebugBridge.Register("selectmail", args =>
        {
            if (_released) return Task.FromResult("released");
            var rows = DisplayedRows().ToArray();
            int ordinal = args.Length > 0 && int.TryParse(args[0], out var parsed) ? parsed : 0;
            if (ordinal < 0 || ordinal >= rows.Length) return Task.FromResult("no such row");
            var indexPath = rows[ordinal].IndexPath;
            if (!_selectionMode) foreach (var other in _table.IndexPathsForSelectedRows ?? []) _table.DeselectRow(other, false);
            _table.SelectRow(indexPath, false, UITableViewScrollPosition.Middle);
            SyncSelectionFromTable();
            return Task.FromResult("ok " + SelectionKey(rows[ordinal].Row));
        });
        UIKitDebugBridge.Register("mailop", args =>
        {
            if (_released) return Task.FromResult("released");
            if (ViewModel.SelectedItemsCount == 0) return Task.FromResult("no selection");
            RunOnSelection(Enum.Parse<MailOperation>(args[0], true));
            return Task.FromResult("ok");
        });
        UIKitDebugBridge.Register("mailinfo", _ => Task.FromResult(_released ? "released" :
            $"rows={_rowsByKey.Count} sections={_sectionTitles.Count} selected={ViewModel.SelectedItemsCount} edit={_selectionMode} " +
            $"covered={IsCoveredByReader} folder='{ViewModel.ActiveFolder?.FolderName}' pivots={ViewModel.PivotFolders.Count} " +
            string.Join(" | ", ViewModel.SelectedItems.Take(3).Select(item => $"'{item.Subject}' read={item.IsRead} flagged={item.IsFlagged}"))));
        // "mail-sync": the list's Synchronize (pull to refresh, the virtual folder empty state); "mail-rows": subjects and account chips.
        UIKitDebugBridge.Register("mail-sync", _ =>
        {
            if (ViewModel.SyncFolderCommand.CanExecute(null)) ViewModel.SyncFolderCommand.Execute(null);
            return Task.FromResult($"virtual={ViewModel.IsVirtualFolderView} subtitle='{ViewModel.VirtualFolderSubtitle}' missing={ViewModel.IsVirtualFolderSourceMissing}");
        });
        UIKitDebugBridge.Register("mail-rows", _ => Task.FromResult(string.Join(" | ", ViewModel.MailCollection.Items.OfType<Wino.Mail.ViewModels.Data.MailItemViewModel>().Take(12).Select(item =>
            $"'{item.MailCopy.Subject}' read={item.MailCopy.IsRead} account={item.MailCopy.AssignedAccount?.Name} folder={item.MailCopy.AssignedFolder?.FolderName}"))));
        UIKitDebugBridge.Register("editmode", args =>
        {
            ViewModel.IsMultiSelectionModeEnabled = args.Length == 0 || args[0].StartsWith("on", StringComparison.OrdinalIgnoreCase);
            return Task.FromResult("ok");
        });
        UIKitDebugBridge.Register("selectall", _ => { SelectAllRows(); return Task.FromResult("ok " + ViewModel.SelectedItemsCount); });
        // "mail-more-dump" prints the More menu for the selection (inline groups in brackets); "mail-more-open" opens the edit toolbar's More menu.
        UIKitDebugBridge.Register("mail-more-dump", _ =>
        {
            if (_released || ViewModel.SelectedItemsCount == 0) return Task.FromResult("no selection");
            return Task.FromResult(string.Join(" | ", SelectionMenuElements(ViewModel.SelectedItems.ToArray()).Select(DescribeMenuElement)));
        });
        UIKitDebugBridge.Register("mail-more-open", _ =>
        {
            if (_released || !_selectionMode || _editButtons.Length == 0) return Task.FromResult("not in edit mode");
            _editButtons[^1].SendActionForControlEvents(UIControlEvent.PrimaryActionTriggered);
            return Task.FromResult("opened");
        });
        // Selects rows FROM..TO as a range drag over the selection circles does (enters edit mode like a two-finger pan).
        UIKitDebugBridge.Register("selectrange", args =>
        {
            if (_released) return Task.FromResult("released");
            var rows = DisplayedRows().ToArray();
            int from = args.Length > 0 && int.TryParse(args[0], out var first) ? first : 0;
            int to = args.Length > 1 && int.TryParse(args[1], out var last) ? last : from;
            if (rows.Length == 0) return Task.FromResult("no rows");
            from = Math.Clamp(from, 0, rows.Length - 1);
            to = Math.Clamp(to, from, rows.Length - 1);
            BeginSelectionByInteraction();
            for (int index = from; index <= to; index++) _table.SelectRow(rows[index].IndexPath, false, UITableViewScrollPosition.None);
            SyncSelectionFromTable();
            return Task.FromResult($"ok editing={_table.Editing} selected={ViewModel.SelectedItemsCount}");
        });
        UIKitDebugBridge.Register("searchbutton", _ => { ShowSearch(); return Task.FromResult("ok"); });
        UIKitDebugBridge.Register("barinfo", _ => Task.FromResult(
            $"title='{NavigationItem.Title}' left=[{string.Join(",", (NavigationItem.LeftBarButtonItems ?? []).Select(static item => item.AccessibilityLabel ?? item.Title))}] " +
            $"right=[{string.Join(",", (NavigationItem.RightBarButtonItems ?? []).Select(static item => item.AccessibilityLabel ?? item.Title))}] " +
            $"search={(NavigationItem.SearchController is not null)} bar={NavigationController?.NavigationBar.Frame} column={_page.Column.Frame} " +
            $"largeTitles={NavigationController?.NavigationBar.PrefersLargeTitles} editing={_table.Editing}"));
        UIKitDebugBridge.Register("search", async args =>
        {
            var text = string.Join(' ', args);
            AttachSearch();
            _search.Active = true;
            SetSearchText(text);
            await SearchSubmittedAsync(text);
            return "ok " + ViewModel.MailCollection.Count;
        });
        UIKitDebugBridge.Register("searchclear", async _ =>
        {
            _search.Active = false;
            await SearchClearedAsync();
            return "ok";
        });
        UIKitDebugBridge.Register("filters", _ => { ShowSearchFilters(); return Task.FromResult("ok"); });
        UIKitDebugBridge.Register("movesheet", _ => { ShowMoveSheet(ViewModel.SelectedItems.ToArray()); return Task.FromResult("ok"); });
        UIKitDebugBridge.Register("readerbar", _ =>
        {
            var top = NavigationController?.TopViewController;
            var items = top?.ToolbarItems ?? [];
            var states = items.SelectMany(item => item.CustomView?.Subviews.OfType<UIButton>().Select(button => (Label: button.AccessibilityLabel, button.Enabled))
                    ?? [(item.AccessibilityLabel, item.Enabled)])
                .Where(state => state.Label is not null)
                .Select(state => $"{state.Label}={(state.Enabled ? "on" : "off")}");
            return Task.FromResult($"top={top?.GetType().Name} toolbarHidden={NavigationController?.ToolbarHidden} " + string.Join(", ", states));
        });
        UIKitDebugBridge.Register("expand", args =>
        {
            var rows = DisplayedRows().Select(entry => entry.Row).Where(row => row.IsThreadHead).ToArray();
            int ordinal = args.Length > 0 && int.TryParse(args[0], out var parsed) ? parsed : 0;
            if (ordinal < 0 || ordinal >= rows.Length) return Task.FromResult("no thread");
            ToggleThread(rows[ordinal]);
            return Task.FromResult("ok");
        });
        // "mail-schedule N" marks row N's message as held by the server until two hours from now (Send later on Outlook);
        // "mail-actions N" reports what the row offers (swipes, long press).
        UIKitDebugBridge.Register("mail-schedule", async args =>
        {
            var rows = DisplayedRows().ToArray();
            int ordinal = args.Length > 0 && int.TryParse(args[0], out var parsed) ? parsed : 0;
            if (ordinal < 0 || ordinal >= rows.Length || rows[ordinal].Row.SourceItem is not MailItemViewModel item) return "no such row";
            if (UIKitDebugBridge.Services?.GetService(typeof(IMailService)) is not IMailService mailService) return "no mail service";
            await mailService.ApplyMailStateUpdatesAsync([new MailCopyStateUpdate(item.MailCopy.Id, IsDraft: false, ServerScheduledSendUtc: DateTime.UtcNow.AddHours(2))]);
            return "scheduled " + item.Subject;
        });
        // "mail-thread-other N [REMOTEFOLDER]" files a reply to row N's conversation in another folder (Sent by default),
        // so the expanded conversation shows a message from outside the viewed folder.
        UIKitDebugBridge.Register("mail-thread-other", async args =>
        {
            var rows = DisplayedRows().ToArray();
            int ordinal = args.Length > 0 && int.TryParse(args[0], out var parsed) ? parsed : 0;
            if (ordinal < 0 || ordinal >= rows.Length || rows[ordinal].Row.SourceItem is not MailItemViewModel item) return "no such row";
            if (UIKitDebugBridge.Services?.GetService(typeof(IMailService)) is not IMailService mailService) return "no mail service";
            var account = item.MailCopy.AssignedAccount;
            if (account is null) return "no account";
            var folder = args.Length > 1 ? args[1] : "Sent";
            var messageId = $"{Guid.NewGuid():N}@wino.test";
            var mime = new MimeKit.MimeMessage { Subject = "Re: " + item.Subject, MessageId = messageId, Date = DateTimeOffset.Now };
            mime.From.Add(new MimeKit.MailboxAddress(account.SenderName, account.Address));
            mime.To.Add(new MimeKit.MailboxAddress(item.FromName, item.FromAddress));
            mime.Body = new MimeKit.TextPart("plain") { Text = "Thanks, sounds good." };
            var copy = new Wino.Core.Domain.Entities.Mail.MailCopy
            {
                Id = messageId,
                MessageId = messageId,
                ThreadId = item.MailCopy.ThreadId,
                FromName = account.SenderName,
                FromAddress = account.Address,
                Subject = mime.Subject,
                PreviewText = "Thanks, sounds good.",
                CreationDate = DateTime.UtcNow,
                IsRead = true,
                FileId = Guid.NewGuid(),
                Importance = MailImportance.Normal
            };
            return await mailService.CreateMailAsync(account.Id, new NewMailItemPackage(copy, mime, folder)) ? "created in " + folder : "not created";
        });
        UIKitDebugBridge.Register("mail-actions", args =>
        {
            var rows = DisplayedRows().ToArray();
            int ordinal = args.Length > 0 && int.TryParse(args[0], out var parsed) ? parsed : 0;
            if (ordinal < 0 || ordinal >= rows.Length) return Task.FromResult("no such row");
            var (indexPath, row) = rows[ordinal];
            return Task.FromResult($"takesNoActions={TakesNoActions(row)} leading={SwipeActions(indexPath, true) is not null} trailing={SwipeActions(indexPath, false) is not null} " +
                $"selectionMenu={SelectionMenuElements(Leaves(row)).Length}");
        });
        UIKitDebugBridge.Register("listbar", _ =>
        {
            ViewModel.BarSeverity = InfoBarMessageType.Success;
            ViewModel.BarTitle = ViewModel.ActiveFolder?.FolderName ?? string.Empty;
            ViewModel.BarMessage = "up to date";
            ViewModel.IsBarOpen = true;
            return Task.FromResult("ok");
        });
#endif
    }
}
