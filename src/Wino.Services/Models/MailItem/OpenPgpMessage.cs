#nullable enable
using System.Collections.Generic;
using MimeKit;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Security;

namespace Wino.Services.Models.MailItem;

/// <summary>A message as the user reads it. <paramref name="Message"/> must never be written to disk or indexed when it was decrypted.</summary>
public sealed record OpenPgpMessage(
    MimeMessage Message,
    bool IsEncrypted,
    OpenPgpOpenFailure Failure,
    IReadOnlyList<OpenPgpSignatureInfo> Signatures)
{
    public bool IsDecrypted => IsEncrypted && Failure == OpenPgpOpenFailure.None;

    /// <summary>Public keys the message carries, for a signature whose key Wino does not have.</summary>
    public IReadOnlyList<byte[]> CarriedKeys { get; init; } = [];
}
