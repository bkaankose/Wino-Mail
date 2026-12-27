#nullable enable
using System;
using MimeKit;

namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>A message of a PST file as MIME, and the state a MIME message does not carry.</summary>
/// <param name="SkippedAttachmentCount">Attachments without content in the file: links to files, and OLE objects.</param>
internal sealed record PstMessage(MimeMessage Mime, bool IsRead, bool IsFlagged, DateTime ReceivedUtc, int SkippedAttachmentCount);
