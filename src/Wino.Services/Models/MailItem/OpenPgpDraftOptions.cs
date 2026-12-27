#nullable enable
using System;
using MimeKit;
using Wino.Core.Domain;

namespace Wino.Services.Models.MailItem;

/// <summary>The OpenPGP choices of a draft, kept in the draft itself.</summary>
public readonly record struct OpenPgpDraftOptions(bool Sign, bool Encrypt)
{
    private const string SignValue = "sign";
    private const string EncryptValue = "encrypt";

    public static OpenPgpDraftOptions? Read(MimeMessage message)
        => message.Headers[Constants.OpenPgpDraftHeader] is { } value
            ? new OpenPgpDraftOptions(value.Contains(SignValue, StringComparison.OrdinalIgnoreCase), value.Contains(EncryptValue, StringComparison.OrdinalIgnoreCase))
            : null;

    public void Write(MimeMessage message)
    {
        message.Headers.Remove(Constants.OpenPgpDraftHeader);

        if (Sign || Encrypt)
            message.Headers.Add(Constants.OpenPgpDraftHeader, $"{(Sign ? SignValue : string.Empty)} {(Encrypt ? EncryptValue : string.Empty)}".Trim());
    }
}
