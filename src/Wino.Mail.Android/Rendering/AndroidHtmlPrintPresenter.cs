using System.Globalization;
using Android.Content;
using Android.OS;
using Android.Print;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Platform;
using Wino.Core.Domain.Models.Printing;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Rendering;
using Wino.Renderer.Android;

namespace Wino.Mail.Android.Rendering;

/// <summary>
/// Prints an HTML document Wino builds (a calendar printout) through the system print dialog of the current activity,
/// whose "Save as PDF" printer also saves it as PDF. The document is laid out by the renderer like a printed message.
/// </summary>
public sealed class AndroidHtmlPrintPresenter(MailEngineHost engineHost, AndroidActivityTracker activities, IDispatcher dispatcher) : IHtmlPrintPresenter
{
    public async Task<PrintingResult> PrintAsync(HtmlPrintRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var result = PrintingResult.Unavailable;
        await dispatcher.ExecuteOnUIThread(() => result = Present(request));
        return result;
    }

    // The source is created, laid out and disposed on the main thread, where PrintManager calls the adapter.
    private PrintingResult Present(HtmlPrintRequest request)
    {
        if (activities.Current is not { } activity || activity.GetSystemService(Context.PrintService) is not PrintManager printer)
            return PrintingResult.Unavailable;

        EngineHtmlPrintSource? source = null;
        try
        {
            source = new EngineHtmlPrintSource(engineHost, request);
            var adapter = new DisposingPrintAdapter(new MailPrintAdapter(activity, engineHost.Backend, source.Create, source.DefaultOptions, request.Title), source);
            source = null;
            printer.Print(request.Title, adapter, CreateAttributes(request));
            return PrintingResult.Submitted;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Serilog.Log.Error(ex, "Printing {Title} failed.", request.Title);
            return PrintingResult.Failed;
        }
        finally
        {
            source?.Dispose();
        }
    }

    // Android has no folder for a direct export (PdfExport is off); the print dialog's "Save as PDF" printer saves it.
    public Task<PlatformOperationResult> ExportPdfAsync(HtmlPrintRequest request, string path, CancellationToken cancellationToken = default)
        => Task.FromResult(new PlatformOperationResult(PlatformOperationStatus.Unavailable));

    // The month grid asks for landscape paper; the dialog opens on the region's paper so the person can still change it.
    private static PrintAttributes? CreateAttributes(HtmlPrintRequest request)
    {
        if (!request.Landscape) return null;
        var paper = RegionInfo.CurrentRegion.IsMetric ? PrintAttributes.MediaSize.IsoA4 : PrintAttributes.MediaSize.NaLetter;
        return paper?.AsLandscape() is { } landscape ? new PrintAttributes.Builder().SetMediaSize(landscape)?.Build() : null;
    }

    /// <summary>Forwards to the renderer's adapter and releases the laid-out document when the print dialog is done.</summary>
    private sealed class DisposingPrintAdapter(MailPrintAdapter inner, IDisposable source) : PrintDocumentAdapter
    {
        public override void OnStart() => inner.OnStart();

        public override void OnLayout(PrintAttributes? oldAttributes, PrintAttributes? newAttributes, CancellationSignal? cancellationSignal,
            LayoutResultCallback? callback, Bundle? extras)
            => inner.OnLayout(oldAttributes, newAttributes, cancellationSignal, callback, extras);

        public override void OnWrite(PageRange[]? pages, ParcelFileDescriptor? destination, CancellationSignal? cancellationSignal, WriteResultCallback? callback)
            => inner.OnWrite(pages, destination, cancellationSignal, callback);

        public override void OnFinish()
        {
            inner.OnFinish();
            source.Dispose();
            inner.Dispose();
        }
    }
}
