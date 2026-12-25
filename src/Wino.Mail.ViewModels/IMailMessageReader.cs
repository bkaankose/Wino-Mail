#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using Wino.Core.Domain.Models.Reader;
using Wino.Services.Models.Reader;

namespace Wino.Mail.ViewModels;

/// <summary>
/// What a head that renders MIME itself needs to show one message.
/// </summary>
/// <param name="MimePath">The folder or file the message was read from, or null when it has none.</param>
/// <param name="Options">The user's rendering options; <see cref="MailRenderingOptions.RemoteContent"/> already holds the effective mode for this message.</param>
/// <param name="AccountId">With <paramref name="FileId"/>, the stored mail being shown; null for a message opened from a file.</param>
public sealed record MailMessageRenderRequest(
    MimeMessage Message,
    string? MimePath,
    MailRenderingOptions Options,
    bool IsReaderView,
    Guid? AccountId = null,
    Guid? FileId = null);

/// <summary>
/// A reader that takes the parsed message instead of prepared HTML. A head sets it on
/// <see cref="MailRenderingPageViewModel.MessageReader"/>; heads without one keep the HTML path.
/// </summary>
public interface IMailMessageReader
{
    /// <summary>
    /// Shows the message and returns what the reader page needs from it: attachments, unsubscribe information,
    /// signatures, the encryption flag, blocked resources, the remote image count, the accessible text and the
    /// options it rendered with. <see cref="MailRenderModel.RenderHtml"/> may be empty. Called on the UI thread.
    /// </summary>
    Task<MailRenderModel> RenderAsync(MailMessageRenderRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// The loaded message's own words as plain text, without the quoted earlier messages and the signature. Empty when
    /// nothing is loaded or the message has no text. Called on the UI thread.
    /// </summary>
    string GetCurrentMessageText() => string.Empty;

    /// <summary>Removes the shown message. Called on the UI thread.</summary>
    Task ClearAsync();
}

public enum MailFindDirection
{
    Start,
    Next,
    Previous
}

/// <param name="CurrentIndex">Zero-based index of the current match, or -1 when there is none.</param>
public readonly record struct MailFindResult(int CurrentIndex, int Count);

/// <summary>
/// Searches the text of the message a reader shows. A head sets it on <see cref="MailRenderingPageViewModel.MessageFinder"/>.
/// Matching ignores case. Called on the UI thread.
/// </summary>
public interface IMailMessageFinder
{
    MailFindResult Find(string query, MailFindDirection direction);

    /// <summary>Removes the match highlights; <paramref name="keepSelection"/> leaves the current match selected.</summary>
    void ClearFind(bool keepSelection);
}
