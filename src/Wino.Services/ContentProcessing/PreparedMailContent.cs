#nullable enable
using System;
namespace Wino.Services.ContentProcessing;

public sealed record PreparedMailContent(string From, string Subject, string Body, string CanonicalText, string ContentHash, bool WasTruncated)
{
    public string Sender => From;

    public PreparedMailContent(string sender, string subject, string body, string contentHash, bool wasTruncated)
        : this(sender, subject, body, $"From: {sender}\nSubject: {subject}\nBody: {body}", contentHash, wasTruncated)
    {
    }
}
