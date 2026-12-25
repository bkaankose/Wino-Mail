#if DEBUG
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Entities.Intelligence;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Contracts.Flow;
using Wino.Mail.Contracts.Intelligence;
using Wino.Services;
using Wino.Services.Interfaces;

namespace Wino.Mail.UIKit.Views.Extras;

/// <summary>
/// Debug bridge data for the open items panel (the Mac ShellExtrasDebug): <c>briefing seed</c> writes invented open items
/// for the first account's demo mail (<c>seedmail</c>) into the briefing store (<c>briefing seed old</c> takes its oldest mail,
/// which the list has not paged in), <c>briefing clear</c> removes them, and
/// <c>briefing access</c> shows the bar button without a subscription.
/// </summary>
internal static class BriefingOpenItemsDebug
{
    private const string DemoPrefix = "demo-";

    public static IServiceProvider? Services { get; set; }

    private static T Resolve<T>() where T : notnull
        => (Services ?? throw new InvalidOperationException("The bridge has no services.")).GetRequiredService<T>();

    /// <summary>
    /// Invented open items in every category, each opened by one of the first account's demo mails, so the panel, its
    /// buttons and the reader card can be checked without the server. Links are https on example.com and marked as from
    /// a verified sender.
    /// </summary>
    public static async Task<string> SeedAsync(bool oldest = false)
    {
        var accounts = await Resolve<IAccountService>().GetAccountsAsync();
        if (accounts.Count == 0) return "no account (run seedmail first)";
        var account = accounts[0];
        var mails = await Resolve<IDatabaseService>().Connection.QueryAsync<MailCopy>(
            """
            SELECT m.* FROM MailCopy m INNER JOIN MailItemFolder f ON f.Id = m.FolderId
            WHERE f.MailAccountId = ? AND m.IsDraft = 0
            ORDER BY m.CreationDate DESC LIMIT 20
            """.Replace("DESC", oldest ? "ASC" : "DESC"), account.Id);
        mails = mails.Where(static mail => mail.FileId != Guid.Empty).GroupBy(static mail => mail.FileId).Select(static group => group.First()).ToList();
        if (mails.Count < 15) return $"only {mails.Count} demo mails; 15 needed";

        var today = DateOnly.FromDateTime(DateTime.Today);
        var now = DateTime.UtcNow;
        var seeds = new (MailFlowAction Action, string Title, bool IsOpen, bool IsNew, string Url, double HoursAgo)[]
        {
            (new MailFlowReplyExpected("a1", "Can you confirm by today?", 0, "Confirm the venue for the team offsite", today), "Confirm the venue for the team offsite", true, true, "", 2),
            (new MailFlowPaymentDue("a1", "Payment is due", 1, 84.20m, "EUR", today.AddDays(-2), "Studio Nord"), "Pay the studio invoice", true, true, "https://pay.example.com/invoice/2041", 30),
            (new MailFlowTask("a1", "Please send it back", 0, "Send the signed lease back", today.AddDays(3)), "Send the signed lease back", true, false, "", 20),
            (new MailFlowTask("a1", "Do not forget", 0, "Renew the passport", null), "Renew the passport", true, false, "", 50),
            (new MailFlowTask("a1", "When you can", 0, "Share the photos from the trip", today.AddDays(-25)), "Share the photos from the trip", true, false, "", 700),
            (new MailFlowWaitingForAnswer("a1", "Let me know", 0, "Answer about the quote for the kitchen", today.AddDays(2)), "Answer about the quote for the kitchen", true, true, "", 5),
            (new MailFlowWaitingForAnswer("a1", "I will check", 0, "Room booking for the workshop", null), "Room booking for the workshop", true, false, "", 40),
            (new MailFlowShipment("a1", "Your parcel is on its way", 1, "Demo Parcel", "DP123456789"), "Your parcel from Demo Shop is on its way", true, true, "https://track.example.com/DP123456789", 3),
            (new MailFlowBooking("a1", "Your flight", 1, BookingKind.Flight, "XK7Q2M", DateTime.Today.AddDays(5).AddHours(9), null), "Flight to Lisbon on Monday", true, false, "https://checkin.example.com/XK7Q2M", 26),
            (new MailFlowCalendarEvent("a1", "Join us", 0, "Design review", DateTime.Today.AddDays(1).AddHours(15), DateTime.Today.AddDays(1).AddHours(16), "Room 4"), "Design review tomorrow at 3 PM", true, false, "", 8),
            (new MailFlowOrder("a1", "Thanks for your order", 0, "Demo Books", "DB-55812"), "Order DB-55812 from Demo Books", true, false, "", 60),
            (new MailFlowSecurityNotice("a1", "New sign-in", 0, SecurityEventKind.NewSignIn), "New sign-in to your demo account", true, false, "", 12),
            (new MailFlowReplyExpected("a1", "Thanks", 0, "Thank Deniz for the notes", null), "Thank Deniz for the notes", false, false, "", 80),
            (new MailFlowTask("a1", "Upload", 0, "Upload the slides", today.AddDays(-1)), "Upload the slides", false, false, "", 100),
        };

        var lines = new List<BriefingLineRow>();
        var mailRows = new List<BriefingMailRow>();
        for (var index = 0; index < seeds.Length; index++)
        {
            var (action, title, isOpen, isNew, url, hoursAgo) = seeds[index];
            var mail = mails[index];
            var key = BriefingMailRow.BuildKey(account.Id, mail.FileId);
            var time = now.AddHours(-hoursAgo);
            mailRows.Add(new BriefingMailRow
            {
                Key = key,
                LocalAccountId = account.Id,
                MailUniqueId = mail.UniqueId,
                FileId = mail.FileId,
                RemoteMessageId = mail.MessageId ?? string.Empty,
                ThreadId = DemoPrefix + index,
                FromName = mail.FromName ?? string.Empty,
                FromAddress = mail.FromAddress ?? string.Empty,
                TimeUtc = time,
                Note = title,
                ActionsJson = JsonSerializer.Serialize(new List<MailFlowAction> { action }, BriefingDemoJsonContext.Default.ListMailFlowAction),
                SenderVerified = true,
            });
            lines.Add(new BriefingLineRow
            {
                Id = DemoPrefix + "line-" + index,
                ThreadKey = DemoPrefix + index,
                IsOpen = isOpen,
                ActionType = MailFlowActionTypeIds.Get(action.Type),
                ActionJson = JsonSerializer.Serialize(action, BriefingDemoJsonContext.Default.MailFlowAction),
                Text = title,
                Date = action switch
                {
                    MailFlowReplyExpected { DueDate: { } d } => d.ToString("yyyy-MM-dd"),
                    MailFlowWaitingForAnswer { DueDate: { } d } => d.ToString("yyyy-MM-dd"),
                    MailFlowTask { DueDate: { } d } => d.ToString("yyyy-MM-dd"),
                    MailFlowPaymentDue { DueDate: { } d } => d.ToString("yyyy-MM-dd"),
                    _ => string.Empty,
                },
                OpenedUtc = time,
                OpenedBy = action.Quote,
                OpenedByName = mail.FromName ?? string.Empty,
                OpenedByAddress = mail.FromAddress ?? string.Empty,
                OpeningMailKey = key,
                LastActivityUtc = time,
                ActionUrl = url,
                ActionSite = url.Length == 0 ? string.Empty : new Uri(url).Host,
                ActionMailKey = key,
                ClosedBy = isOpen ? string.Empty : "me",
                ClosedUtc = isOpen ? null : now.AddHours(-hoursAgo / 2),
                IsNew = isNew,
            });
        }

        var codeMail = mails[seeds.Length];
        mailRows.Add(new BriefingMailRow
        {
            Key = BriefingMailRow.BuildKey(account.Id, codeMail.FileId),
            LocalAccountId = account.Id,
            MailUniqueId = codeMail.UniqueId,
            FileId = codeMail.FileId,
            ThreadId = DemoPrefix + "code",
            FromName = "Demo Bank",
            FromAddress = "no-reply@bank.example.com",
            TimeUtc = now,
            ActionsJson = JsonSerializer.Serialize(new List<MailFlowAction> { new MailFlowOneTimeCode("c1", "Your code", 0, "482913", 15) }, BriefingDemoJsonContext.Default.ListMailFlowAction),
            SenderVerified = true,
        });

        await Resolve<MailIntelligenceStore>().WriteBriefingAsync(connection =>
        {
            foreach (var row in mailRows) connection.InsertOrReplace(row);
            foreach (var row in lines) connection.InsertOrReplace(row);
        });
        Resolve<IMessenger>().Send(new IntelligenceMetadataChanged(account.Id, new HashSet<string>(), IntelligenceMetadataChangeScope.MailboxReset));
        return $"seeded {lines.Count} items and a code for {account.Address}";
    }

    public static async Task<string> ClearAsync()
    {
        await Resolve<MailIntelligenceStore>().WriteBriefingAsync(connection =>
        {
            connection.Execute("DELETE FROM BriefingLine WHERE Id LIKE ?", DemoPrefix + "%");
            connection.Execute("DELETE FROM BriefingMail WHERE ThreadId LIKE ?", DemoPrefix + "%");
        });
        Resolve<IMessenger>().Send(new IntelligenceMetadataChanged(null, new HashSet<string>(), IntelligenceMetadataChangeScope.MailboxReset));
        return "cleared";
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(MailFlowAction))]
[JsonSerializable(typeof(List<MailFlowAction>))]
internal sealed partial class BriefingDemoJsonContext : JsonSerializerContext;
#endif
