using System;
using Wino.Core.Domain.Models.Printing;
using Wino.Renderer;
using Wino.Renderer.Policy;
using Wino.Renderer.Primitives;
using Wino.Renderer.Print;

namespace Wino.Mail.Rendering;

/// <summary>
/// An HTML document laid out for paper without a view: a reader session of the engine with the HTML loaded, remote
/// content blocked. A head's print dialog asks it for documents (again on a paper or orientation change) and disposes
/// it when the dialog is done. Use it on one thread.
/// </summary>
public sealed class EngineHtmlPrintSource : IDisposable
{
    private readonly MailReaderSession _reader;
    private bool _disposed;

    public EngineHtmlPrintSource(MailEngineHost engineHost, HtmlPrintRequest request)
    {
        ArgumentNullException.ThrowIfNull(engineHost);
        ArgumentNullException.ThrowIfNull(request);

        Request = request;
        _reader = engineHost.Engine.CreateReader();

        try
        {
            _reader.Load(HtmlMailContent.FromHtml(request.Html), new ReaderLoadOptions
            {
                User = new UserPolicyAdjustments
                {
                    RemoteContent = RemoteContentMode.BlockAll,
                    Linkify = false
                },
                Mode = ReaderRenderMode.Original,
                RemoteFonts = false,
                FontStylesheets = false
            });
        }
        catch
        {
            _ = _reader.DisposeAsync().AsTask();
            throw;
        }
    }

    public HtmlPrintRequest Request { get; }

    /// <summary>The options the document opens with in a print dialog, and the paper of a PDF export.</summary>
    public PrintOptions DefaultOptions => EnginePrintDocuments.CreateHtmlOptions(Request);

    public PrintDocument Create(PrintOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(options);

        return _reader.CreatePrintDocument(options with { Backgrounds = Request.PrintBackgrounds, Header = null });
    }

    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        _ = _reader.DisposeAsync().AsTask();
    }
}
