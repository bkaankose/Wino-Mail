#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Wino.Mail.ViewModels;

/// <summary>
/// A placeholder in the editor's text, with its braces. <paramref name="IsReplaceable"/> is false for one that is not
/// closed or is inside a link address or another attribute.
/// </summary>
public readonly record struct ComposePlaceholder(string Text, bool IsReplaceable);

/// <summary>
/// An editor that takes and holds an email template. A head sets it on <see cref="ComposePageViewModel.TemplateEditor"/>
/// and <see cref="CreateEmailTemplatePageViewModel.TemplateEditor"/>. The quoted original never changes. The functions
/// give the text for a placeholder, or null to keep it.
/// </summary>
public interface IComposeTemplateEditor
{
    /// <summary>Raised on the UI thread for every edit.</summary>
    event EventHandler? ContentChanged;

    /// <summary>Whether the message quotes an original, as a reply or a forward does.</summary>
    Task<bool> HasQuotedOriginalAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the user's own text and signature with the template and <paramref name="signatureHtml"/> (null for no
    /// signature) as one undo step.
    /// </summary>
    Task ApplyTemplateAsync(string html, string? signatureHtml, Func<string, string?> resolve, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ComposePlaceholder>> GetPlaceholdersAsync(CancellationToken cancellationToken = default);

    Task ResolvePlaceholdersAsync(Func<string, string?> resolve, CancellationToken cancellationToken = default);

    /// <summary>Writes plain text at the caret.</summary>
    Task InsertTextAsync(string text, CancellationToken cancellationToken = default);
}
