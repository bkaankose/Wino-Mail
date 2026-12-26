using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Helpers;
using Wino.Mail.ViewModels;
using Wino.Tuval;
using Wino.Tuval.Compose;
using Wino.Tuval.Editing;

namespace Wino.Mail.Rendering;

public sealed partial class EngineMailEditorSession : IComposeTemplateEditor
{
    public async Task<bool> HasQuotedOriginalAsync(CancellationToken cancellationToken = default)
    {
        var hasQuote = false;
        await RunAsync(async () => hasQuote = await WhenIdleAsync(cancellationToken) is { HasQuotedOriginal: true });
        return hasQuote;
    }

    public Task ApplyTemplateAsync(string html, string? signatureHtml, Func<string, string?> resolve, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentNullException.ThrowIfNull(resolve);

        return RunAsync(async () =>
        {
            if (await WhenIdleAsync(cancellationToken) is not { } composer) return;

            using (composer.Editor.History.Group())
            {
                composer.ReplaceOwnContent(html);
                composer.ReplaceDelimitedText(TemplatePlaceholders.Open, TemplatePlaceholders.Close, resolve);
                composer.SetSignature(string.IsNullOrWhiteSpace(signatureHtml) ? null : new SignatureContent(signatureHtml), null);
            }
        });
    }

    public async Task<IReadOnlyList<ComposePlaceholder>> GetPlaceholdersAsync(CancellationToken cancellationToken = default)
    {
        ComposePlaceholder[] placeholders = [];

        await RunAsync(async () =>
        {
            if (await WhenIdleAsync(cancellationToken) is not { } composer) return;

            placeholders = composer.FindDelimitedText(TemplatePlaceholders.Open, TemplatePlaceholders.Close)
                .Select(static found => new ComposePlaceholder(found.Text, found.Kind == DelimitedTextKind.Text))
                .ToArray();
        });

        return placeholders;
    }

    public Task ResolvePlaceholdersAsync(Func<string, string?> resolve, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolve);

        return RunAsync(async () =>
        {
            if (await WhenIdleAsync(cancellationToken) is { } composer)
                composer.ReplaceDelimitedText(TemplatePlaceholders.Open, TemplatePlaceholders.Close, resolve);
        });
    }

    public Task InsertTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);

        return RunAsync(async () =>
        {
            if (await WhenIdleAsync(cancellationToken) is null) return;

            _view.Execute(EditCommandKind.InsertText, new TextArgs(text));
            _view.RequestFocus();
        });
    }
}
