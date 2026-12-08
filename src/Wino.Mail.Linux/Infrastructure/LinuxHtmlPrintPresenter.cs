using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Platform;
using Wino.Core.Domain.Models.Printing;
using Wino.Mail.Rendering;
using Wino.Presentation.Linux;
using Wino.Tuval.Gtk;
using Wino.Tuval.Platform.Linux;
using Wino.Tuval.Print;

namespace Wino.Mail.Linux.Infrastructure;

/// <summary>
/// Prints an HTML document Wino builds (a calendar printout) the way <see cref="LinuxMailPrintPresenter"/> prints a
/// message (macOS <c>MacEngineHtmlPrintPresenter</c>): the renderer lays it out for the paper of GTK's print dialog,
/// modal to the active window, and "Print to File" saves the same pages. Save as PDF writes the pages on the default
/// paper without a dialog. One job at a time; errors are results.
/// </summary>
internal sealed class LinuxHtmlPrintPresenter(MailEngineHost engineHost, IDispatcher dispatcher) : IHtmlPrintPresenter
{
    private string? _busy;

    public async Task<PrintingResult> PrintAsync(HtmlPrintRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        Task<PrintingResult> operation = Task.FromResult(PrintingResult.Unavailable);
        await dispatcher.ExecuteOnUIThread(() => operation = BeginPrint(request));
        var result = await operation;
        return cancellationToken.IsCancellationRequested ? PrintingResult.Canceled : result;
    }

#if DEBUG
    internal string DebugDescribe() => _busy is { } job ? $"busy {job}" : "idle";
#endif

    private Task<PrintingResult> BeginPrint(HtmlPrintRequest request)
    {
        if (_busy is not null || ActiveWindow() is null) return Task.FromResult(PrintingResult.Unavailable);
        _busy = "print";
        var completion = new TaskCompletionSource<PrintingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Started from an idle callback: the caller must not wait inside the dialog's main loop.
        MainLoop.Post(async () =>
        {
            try { completion.TrySetResult(await ShowDialogAsync(request)); }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Serilog.Log.Error(exception, "Printing {Title} failed.", request.Title);
                completion.TrySetResult(PrintingResult.Failed);
            }
            finally { _busy = null; }
        });
        return completion.Task;
    }

    // The source is created, laid out and disposed on the main thread, where the print dialog asks for the pages.
    // The dialog starts on the default paper in portrait; a landscape request (the month grid) is the PDF export's paper only.
    private async Task<PrintingResult> ShowDialogAsync(HtmlPrintRequest request)
    {
        if (ActiveWindow() is not { } window) return PrintingResult.Unavailable;
        using var source = new EngineHtmlPrintSource(engineHost, request);
        var options = source.DefaultOptions;
        var printed = await MailPrintDialog.ShowAsync(window, engineHost.Backend, paper => source.Create(options with { PageSize = paper }), request.Title);
        return printed ? PrintingResult.Submitted : PrintingResult.Canceled;
    }

    public async Task<PlatformOperationResult> ExportPdfAsync(HtmlPrintRequest request, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(path)) return new PlatformOperationResult(PlatformOperationStatus.Failed, "No PDF path was given.");

        EngineHtmlPrintSource? source = null;
        try
        {
            PrintDocument? document = null;
            await dispatcher.ExecuteOnUIThread(() =>
            {
                source = new EngineHtmlPrintSource(engineHost, request);
                document = source.Create(source.DefaultOptions);
            });
            if (document is null) return new PlatformOperationResult(PlatformOperationStatus.Failed, Translator.Info_PDFSaveFailedTitle);

            var full = Path.GetFullPath(path);
            var written = await Task.Run(() =>
            {
                if (Path.GetDirectoryName(full) is { Length: > 0 } directory) Directory.CreateDirectory(directory);
                return LinuxPrint.ExportPdf(engineHost.Backend, document, full, request.Title);
            }, cancellationToken);
            return written
                ? new PlatformOperationResult(PlatformOperationStatus.Succeeded)
                : new PlatformOperationResult(PlatformOperationStatus.Failed, Translator.Info_PDFSaveFailedTitle);
        }
        catch (OperationCanceledException)
        {
            return new PlatformOperationResult(PlatformOperationStatus.Cancelled);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Serilog.Log.Error(exception, "Saving {Title} as PDF failed.", request.Title);
            return new PlatformOperationResult(PlatformOperationStatus.Failed, exception.Message);
        }
        finally
        {
            if (source is { } created) await dispatcher.ExecuteOnUIThread(created.Dispose);
        }
    }

    private static Gtk.Window? ActiveWindow()
        => Gio.Application.GetDefault() is Gtk.Application application ? application.GetActiveWindow() : null;
}
