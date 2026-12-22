using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Mail.ViewModels;
using Wino.Tuval;
using Wino.Tuval.Compose;

namespace Wino.Mail.Rendering;

public sealed partial class EngineMailEditorSession : IComposeTemplateEditor
{
    public async Task<bool> HasQuotedOriginalAsync(CancellationToken cancellationToken = default)
    {
        var hasQuote = false;
        await RunAsync(async () => hasQuote = await WhenIdleAsync(cancellationToken) is { HasQuotedOriginal: true });
        return hasQuote;
    }

    public Task ApplyTemplateAsync(string html, string? signatureHtml, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(html);

        return RunAsync(async () =>
        {
            if (await WhenIdleAsync(cancellationToken) is not { } composer) return;

            using (composer.Editor.History.Group())
            {
                composer.ReplaceOwnContent(html);
                composer.SetSignature(string.IsNullOrWhiteSpace(signatureHtml) ? null : new SignatureContent(signatureHtml), null);
            }
        });
    }
}
