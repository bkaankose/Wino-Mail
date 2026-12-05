#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Mail.Android.Views.Debug;

/// <summary>
/// Debug-only: adds the demo account's reply in Sent and an older message in Archive to its "Quarterly planning notes"
/// conversation (MailDebugSeed), so the expanded conversation in Inbox shows the other folders' names next to the time.
/// </summary>
internal static class DebugConversationMail
{
    private const string Thread = "thread-planning";

    public static async Task<string> SeedAsync(IServiceProvider services)
    {
        var accounts = await services.GetRequiredService<IAccountService>().GetAccountsAsync();
        if (accounts.FirstOrDefault(static account => account.Address == "alex@example.com") is not { } account)
            return "no demo account; run seedmail first";

        var mail = services.GetRequiredService<IMailService>();
        var now = DateTime.Now;
        int created = 0;
        if (await mail.CreateMailAsync(account.Id, Package(account.SenderName, account.Address, "emma@northwind.example", "Emma Lindqvist",
                "Sent", now.AddMinutes(-20), "Looks good to me. Let's keep the two polish weeks.")))
            created++;
        if (await mail.CreateMailAsync(account.Id, Package("Emma Lindqvist", "emma@northwind.example", account.Address, account.SenderName,
                "Archive", now.AddDays(-4), "First draft of the plan, for reference.")))
            created++;
        return $"added {created} conversation mails";
    }

    private static NewMailItemPackage Package(string fromName, string fromAddress, string toAddress, string toName, string folder, DateTime date, string text)
    {
        var messageId = $"{Guid.NewGuid():N}@wino.test";
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(fromName, fromAddress));
        mime.To.Add(new MailboxAddress(toName, toAddress));
        mime.Subject = "Re: Quarterly planning notes";
        mime.Date = new DateTimeOffset(date);
        mime.MessageId = messageId;
        mime.Body = new TextPart("plain") { Text = text };
        var copy = new MailCopy
        {
            Id = messageId,
            MessageId = messageId,
            ThreadId = Thread,
            FromName = fromName,
            FromAddress = fromAddress,
            Subject = mime.Subject,
            PreviewText = text,
            CreationDate = date.ToUniversalTime(),
            IsRead = true,
            FileId = Guid.NewGuid(),
            Importance = MailImportance.Normal
        };
        return new NewMailItemPackage(copy, mime, folder);
    }
}
#endif
