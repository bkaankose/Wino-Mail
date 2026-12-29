using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;

namespace Wino.Mail.MacOS.Views.Mail;

public sealed partial class MailListPageViewController
{
#if DEBUG
    private static readonly string[] SampleReasons =
    [
        "Invoice of 3 March: car insurance 2026, 1,240.00 PLN, paid by card.",
        "Confirms that the policy was renewed for one year.",
        "Reminder that the second part, 310.00 PLN, is due on 1 September.",
        "Says that the price does not change after the move.",
        "Receipt for the second part."
    ];

    /// <summary>Shows the sample answer with a sample list of people: "ask", "one" or "both".</summary>
    private static void ShowSamplePeople(MailListPageViewModel viewModel, string choice)
    {
        List<Wino.Core.Domain.Models.SmartSearch.SmartSearchPerson> people =
            [new("Anna Kowalska", ["anna.kowalska@contoso.com", "anna@example.com"]), new("Anna Berg", ["anna.berg@fabrikam.com"])];
        Wino.Core.Domain.Models.SmartSearch.SmartSearchPeopleChoice? picked = choice switch { "one" => new(people[0]), "both" => new(null), _ => null };
        typeof(MailListPageViewModel).GetMethod("ShowSmartSearchPeople", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(viewModel, [new Wino.Core.Domain.Models.SmartSearch.SmartSearchPeople("Anna", people, picked)]);
    }

    private void ShowSampleCard(SmartSearchCardState state)
    {
        (ViewModel.SmartSearchTitle, ViewModel.SmartSearchMessage, ViewModel.SmartSearchNote) = state switch
        {
            SmartSearchCardState.Searching => (Translator.SmartSearch_Searching, string.Empty, string.Empty),
            SmartSearchCardState.Answered => (Translator.SmartSearch_AnswerTitle,
                "You paid 1,550.00 PLN for the car insurance this year: 1,240.00 PLN on 3 March and 310.00 PLN on 1 September.",
                $"{Translator.SmartSearch_CheckAnswer} {Translator.SmartSearch_MailMissing}"),
            SmartSearchCardState.NotFound => (Translator.SmartSearch_NotFoundTitle, Translator.SmartSearch_NotFoundMessage, string.Empty),
            SmartSearchCardState.TurnedOff => (Translator.SmartSearch_NotAllowedTitle, Translator.SmartSearch_NotAllowedMessage, string.Empty),
            SmartSearchCardState.NotReady => (Translator.SmartSearch_NotReadyTitle, Translator.SmartSearch_NotReadyMessage, string.Empty),
            SmartSearchCardState.Failed => (Translator.SmartSearch_FailedTitle, WinoAccountApiErrorTranslator.Translate(null), string.Empty),
            _ => (string.Empty, string.Empty, string.Empty)
        };
        ViewModel.SmartSearchState = state;
    }
#endif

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
        // "smart available on|off" shows or hides the Smart pill; "smart card STATE" shows one state of the answer card
        // (searching, answered, notfound, turnedoff, notready, failed, none) with sample text; "smart reasons [off]" gives the
        // first five mails a sample reason; "smart" alone prints the state.
        MacDebugBridge.Register("smart", args =>
        {
            if (_released) return Task.FromResult("released");
            switch (args.FirstOrDefault())
            {
                case "available": ViewModel.IsSmartSearchAvailable = args[1] == "on"; break;
                case "card": ShowSampleCard(Enum.Parse<SmartSearchCardState>(args[1], true)); break;
                case "people": ShowSampleCard(SmartSearchCardState.Answered); ShowSamplePeople(ViewModel, args[1]); break;
                case "reasons":
                    foreach (var (item, index) in _entries.Select(static entry => entry.Row).OfType<Wino.Mail.Controls.Core.MailListRow>().Take(5).Select((row, index) => (Leaves(row).First(), index)))
                        item.SearchReason = args.Length > 1 ? string.Empty : SampleReasons[index];
                    ReloadNow();
                    break;
            }
            return Task.FromResult($"available={ViewModel.IsSmartSearchAvailable} reach={_reach} state={ViewModel.SmartSearchState} searchMode={ViewModel.IsInSearchMode} cardHidden={_smartCard.Hidden} emptyHidden={_emptyState.Hidden} density={Density}");
        });
        // "mail-sampletags" searches with sample filters, so the tags of the scope bar show.
        MacDebugBridge.Register("mail-sampletags", async _ =>
        {
            ViewModel.SearchFilters = MailSearchFilters.Empty with { Sender = "anna", IsFlagged = true, HasAttachments = true, ReadStatus = MailReadStatusFilter.Unread };
            await RerunSearchAsync();
            return $"filters={ViewModel.ActiveSearchFilterCount}";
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
