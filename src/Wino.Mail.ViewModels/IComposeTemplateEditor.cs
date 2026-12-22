#nullable enable
using System.Threading;
using System.Threading.Tasks;

namespace Wino.Mail.ViewModels;

/// <summary>
/// A composer that takes an email template. A head sets it on <see cref="ComposePageViewModel.TemplateEditor"/>.
/// </summary>
public interface IComposeTemplateEditor
{
    /// <summary>Whether the message quotes an original, as a reply or a forward does.</summary>
    Task<bool> HasQuotedOriginalAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the user's own text and signature with the template and <paramref name="signatureHtml"/> (null for no
    /// signature) as one undo step. The quoted original stays.
    /// </summary>
    Task ApplyTemplateAsync(string html, string? signatureHtml, CancellationToken cancellationToken = default);
}
