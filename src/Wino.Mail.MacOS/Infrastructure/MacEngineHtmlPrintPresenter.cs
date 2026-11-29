using AppKit;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Platform;
using Wino.Core.Domain.Models.Printing;
using Wino.Mail.Rendering;
using Wino.Renderer.AppKit;
using Wino.Renderer.Platform.Apple;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// Prints an HTML document Wino builds (a calendar printout) the way <see cref="MacEngineMailPrintPresenter"/> prints a
/// message: the renderer lays it out for the paper of the Mac print panel, shown as a sheet on the key window, and the
/// panel's PDF menu saves the same pages. Save as PDF writes the pages on the default paper without a panel.
/// </summary>
public sealed class MacEngineHtmlPrintPresenter(MailEngineHost engineHost, IDispatcher dispatcher) : IHtmlPrintPresenter
{
    public async Task<PrintingResult> PrintAsync(HtmlPrintRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        Task<PrintingResult> operation = Task.FromResult(PrintingResult.Unavailable);
        await dispatcher.ExecuteOnUIThread(() => operation = ShowPanelAsync(request));
        return await operation;
    }

    // The source is created, laid out and disposed on the main thread, where the print panel asks for the pages.
    private async Task<PrintingResult> ShowPanelAsync(HtmlPrintRequest request)
    {
        var application = NSApplication.SharedApplication;
        if ((application.KeyWindow ?? application.MainWindow) is not { } window) return PrintingResult.Unavailable;
        if (window.AttachedSheet is not null) return PrintingResult.Abandoned;

        EngineHtmlPrintSource? source = null;
        var shared = NSPrintInfo.SharedPrintInfo;
        var orientation = shared.Orientation;
        try
        {
            source = new EngineHtmlPrintSource(engineHost, request);
            var options = source.DefaultOptions;
            // The panel starts from a copy of the shared print info; the month grid asks for landscape paper and the
            // person can still change it there. The shared orientation is restored so mail printing keeps its own.
            if (request.Landscape) shared.Orientation = NSPrintingOrientation.Landscape;
            var printed = await MailPrintPanel.ShowAsync(window, engineHost.Backend, paper => source.Create(options with { PageSize = paper }), request.Title);
            return printed ? PrintingResult.Submitted : PrintingResult.Canceled;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Error(exception, "Printing {Title} failed.", request.Title);
            return PrintingResult.Failed;
        }
        finally
        {
            shared.Orientation = orientation;
            source?.Dispose();
        }
    }

    public async Task<PlatformOperationResult> ExportPdfAsync(HtmlPrintRequest request, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(path))
            return new PlatformOperationResult(PlatformOperationStatus.Failed, "No PDF path was given.");

        byte[]? bytes = null;
        try
        {
            await dispatcher.ExecuteOnUIThread(() =>
            {
                using var source = new EngineHtmlPrintSource(engineHost, request);
                bytes = ApplePrint.ExportPdfBytes(engineHost.Backend, source.Create(source.DefaultOptions), request.Title);
            });
            if (bytes is null)
                return new PlatformOperationResult(PlatformOperationStatus.Failed, Translator.Info_PDFSaveFailedTitle);

            cancellationToken.ThrowIfCancellationRequested();
            await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
            return new PlatformOperationResult(PlatformOperationStatus.Succeeded);
        }
        catch (OperationCanceledException)
        {
            return new PlatformOperationResult(PlatformOperationStatus.Cancelled);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Error(exception, "Saving {Title} as PDF failed.", request.Title);
            return new PlatformOperationResult(PlatformOperationStatus.Failed, exception.Message);
        }
    }
}
