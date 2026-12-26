using System;
using System.IO;
using System.Linq;
using Wino.Core.Domain.Models.MailItem;

namespace Wino.Services.Extensions;

public static class MimeExtensions
{
    public static string GetBase64MimeMessage(this MimeKit.MimeMessage message)
    {
        using MemoryStream memoryStream = new();

        message.WriteTo(memoryStream);

        return Convert.ToBase64String(memoryStream.ToArray());
    }

    public static MimeKit.MimeMessage GetMimeMessageFromBase64(this string base64)
        => MimeKit.MimeMessage.Load(new System.IO.MemoryStream(Convert.FromBase64String(base64)));

    /// <summary>The To line the mail list shows for mail the user wrote, or null when the message has no To.</summary>
    public static string GetToDisplay(this MimeKit.InternetAddressList addresses)
        => addresses == null ? null : MailRecipientDisplay.Format(addresses.Mailboxes.Select(mailbox => (mailbox.Name, mailbox.Address)));
}
