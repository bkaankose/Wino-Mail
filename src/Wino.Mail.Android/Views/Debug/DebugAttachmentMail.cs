#if DEBUG
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Mail.Android.Views.Debug;

/// <summary>
/// Debug-only: adds a demo inbox mail with two real attachments ("Q1-contract.pdf" and "meeting-notes.txt"), so the
/// reader's attachment menu and the search by attachment file name can be tried without a server. Run seedmail first.
/// </summary>
internal static class DebugAttachmentMail
{
    public static async Task<string> SeedAsync(IServiceProvider services)
    {
        var accounts = await services.GetRequiredService<IAccountService>().GetAccountsAsync();
        if (accounts.FirstOrDefault(static account => account.Address == "alex@example.com") is not { } account)
            return "no demo account; run seedmail first";

        var messageId = $"{Guid.NewGuid():N}@wino.test";
        var date = DateTime.Now.AddMinutes(-5);
        const string text = "Here is the signed contract and my notes from the call.";
        var body = new BodyBuilder { TextBody = text };
        body.Attachments.Add("Q1-contract.pdf", Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n"),
            new ContentType("application", "pdf"));
        body.Attachments.Add("meeting-notes.txt", Encoding.UTF8.GetBytes("Kick-off on Monday.\nBudget approved.\n"), new ContentType("text", "plain"));

        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress("Sofia Martins", "sofia@contoso.example"));
        mime.To.Add(new MailboxAddress(account.SenderName, account.Address));
        mime.Subject = "Signed contract";
        mime.Date = new DateTimeOffset(date);
        mime.MessageId = messageId;
        mime.Body = body.ToMessageBody();

        var copy = new MailCopy
        {
            Id = messageId,
            MessageId = messageId,
            ThreadId = $"thread-{messageId}",
            FromName = "Sofia Martins",
            FromAddress = "sofia@contoso.example",
            Subject = mime.Subject,
            PreviewText = text,
            CreationDate = date.ToUniversalTime(),
            HasAttachments = true,
            FileId = Guid.NewGuid(),
            Importance = MailImportance.Normal
        };
        var created = await services.GetRequiredService<IMailService>().CreateMailAsync(account.Id, new NewMailItemPackage(copy, mime, "INBOX"));
        return created ? "added the attachment mail" : "the attachment mail was not added";
    }
}
#endif
