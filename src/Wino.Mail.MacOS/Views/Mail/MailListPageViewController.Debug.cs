using AppKit;
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Mail;

public sealed partial class MailListPageViewController
{
    /// <summary>
    /// Debug-bridge commands for the mail list parity surfaces (DEBUG builds only):
    /// <c>mail-actionbar</c> (visibility and buttons), <c>mail-undo [run]</c> (undo pack, bar and Cmd+Z state;
    /// <c>run</c> undoes), <c>mail-ctxcats ROW</c> (categories for a mail row with their assigned state),
    /// <c>mail-syncbar</c> (sync-disabled bar and Other link), <c>mail-searchfilters [close]</c> (opens the
    /// filter editor from the header pull-down) and <c>mail-multiselect-pane</c> (bulk action titles).
    /// </summary>
    private void RegisterParityDebugCommands()
    {
#if DEBUG
        MacDebugBridge.Register("mail-actionbar", _ => Task.FromResult(_released ? "released" :
            $"pref={_preferences.IsMailListActionBarEnabled} hidden={_actionBarRow.Hidden} items={ViewModel.ActionItems.Count} selected={ViewModel.SelectedItemsCount}"
            + Environment.NewLine + _actionBar.Dump()));
        MacDebugBridge.Register("mail-undo", args =>
        {
            if (_released) return Task.FromResult("released");
            if (args.Length > 0 && args[0] == "run") UndoMailAction(null);
            var responder = ViewLoaded ? View.Window?.FirstResponder : null;
            return Task.FromResult($"pack={ViewModel.CurrentVisibleUndoMailActionPack?.Title ?? "none"} open={ViewModel.IsUndoMailActionBarOpen} " +
                $"barHidden={_undoBarHost.Hidden} interval={ViewModel.UndoMailActionBarDismissInterval} canUndo={CanUndoMailAction} " +
                $"responds={RespondsToSelector(UndoSelector)} firstResponder={responder?.GetType().Name ?? "none"}");
        });
        MacDebugBridge.Register("mail-ctxcats", async args =>
        {
            if (_released) return "released";
            int ordinal = args.Length > 0 ? int.Parse(args[0]) : 0;
            var row = _entries.Select(static entry => entry.Row).OfType<Wino.Mail.Controls.Core.MailListRow>().ElementAtOrDefault(ordinal);
            if (row is null) return "no such row";
            var targets = Leaves(row);
            var (categories, assigned) = await ViewModel.GetAvailableCategoriesAsync(targets);
            return categories.Count == 0 ? "no categories (item hidden)"
                : string.Join(", ", categories.Select(category => $"{(category.IsFavorite ? "*" : string.Empty)}{category.Name}{(assigned.Contains(category.Id) ? " [x]" : string.Empty)}"));
        });
        MacDebugBridge.Register("mail-syncbar", _ => Task.FromResult(_released ? "released" :
            $"folder={ViewModel.ActiveFolder?.FolderName ?? "none"} syncEnabled={ViewModel.IsFolderSynchronizationEnabled} syncButton={ViewModel.IsSyncButtonVisible} " +
            $"dismissed={_syncBarDismissed} barHidden={_syncBarRow.Hidden} | other={ViewModel.IsOtherInboxUnreadNoticeVisible} otherHidden={_otherInboxRow.Hidden} text='{_otherInboxText.StringValue}'"));
        MacDebugBridge.Register("mail-searchfilters", args =>
        {
            if (_released) return Task.FromResult("released");
            if (args.Length > 0 && args[0] == "close") CloseSearchFilters();
            else if (_filterPopover?.IsShown != true) ShowSearchFilters(_filterButton);
            // "mail-searchfilters file TEXT" types TEXT into the File name field, as typing does.
            if (args.Length > 1 && args[0] == "file") _filterPopover?.DebugTypeFileName(string.Join(' ', args[1..]));
            return Task.FromResult(_filterPopover?.Dump() ?? "closed");
        });
        MacDebugBridge.Register("mail-multiselect-pane", _ => Task.FromResult(_released ? "released" : _multiSelectionView.Dump()));
        // "mail-serverscheduled ROW [HOURS]" stores mail row ROW as held by the server until HOURS (default 3) from now, as an
        // Outlook Send later does, so the [Scheduled] tag and the reader bar show without an Outlook account.
        MacDebugBridge.Register("mail-serverscheduled", async args =>
        {
            if (_released) return "released";
            int ordinal = args.Length > 0 ? int.Parse(args[0]) : 0;
            var row = _entries.Select(static entry => entry.Row).OfType<Wino.Mail.Controls.Core.MailListRow>().ElementAtOrDefault(ordinal);
            if (row is null || Leaves(row).FirstOrDefault() is not { } item) return "no such row";
            var sendAt = DateTime.UtcNow.AddHours(args.Length > 1 ? double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 3);
            await MacDebugBridge.Get<Wino.Services.Interfaces.IMailService>().ApplyMailStateUpdatesAsync(
                [new Wino.Core.Domain.Models.MailItem.MailCopyStateUpdate(item.MailCopy.Id, IsDraft: false, ServerScheduledSendUtc: sendAt)]);
            return $"{item.MailCopy.Subject} scheduled={item.IsServerScheduledSend} takesNoActions={item.TakesNoActions}";
        });
        // "mail-convfolder ROW [REMOTEFOLDER]" stores a reply in the conversation of mail row ROW in folder REMOTEFOLDER
        // (default "Sent"), so the expanded conversation shows a message from another folder.
        MacDebugBridge.Register("mail-convfolder", async args =>
        {
            if (_released) return "released";
            int ordinal = args.Length > 0 ? int.Parse(args[0]) : 0;
            var row = _entries.Select(static entry => entry.Row).OfType<Wino.Mail.Controls.Core.MailListRow>().ElementAtOrDefault(ordinal);
            if (row is null || Leaves(row).FirstOrDefault() is not { } item || item.MailCopy.AssignedAccount is not { } account) return "no such row";
            var folder = args.Length > 1 ? args[1] : "Sent";
            var messageId = $"{Guid.NewGuid():N}@wino.test";
            var mime = new MimeKit.MimeMessage { Subject = "Re: " + item.MailCopy.Subject, MessageId = messageId, Date = DateTimeOffset.Now };
            mime.From.Add(new MimeKit.MailboxAddress(account.SenderName, account.Address));
            mime.To.Add(new MimeKit.MailboxAddress(item.MailCopy.FromName, item.MailCopy.FromAddress));
            mime.Body = new MimeKit.TextPart("html") { Text = "<p>Thanks, sounds good.</p>" };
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
                Importance = Wino.Core.Domain.Enums.MailImportance.Normal
            };
            var created = await MacDebugBridge.Get<Wino.Services.Interfaces.IMailService>().CreateMailAsync(account.Id,
                new Wino.Services.Models.MailItem.NewMailItemPackage(copy, mime, folder));
            return $"created={created} thread={copy.ThreadId} folder={folder}";
        });
#endif
    }
}
