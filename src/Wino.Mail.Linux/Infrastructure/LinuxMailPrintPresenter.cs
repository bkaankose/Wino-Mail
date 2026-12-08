using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Platform;
using Wino.Core.Domain.Models.Printing;
using Wino.Mail.Rendering;
using Wino.Presentation.Linux;
using Wino.Tuval;
using Wino.Tuval.Gtk;
using Wino.Tuval.Platform.Linux;
using Wino.Tuval.Print;

namespace Wino.Mail.Linux.Infrastructure;

/// <summary>
/// Print and Save as PDF for the reader over the native renderer (macOS <c>MacEngineMailPrintPresenter</c>). Print opens
/// GTK's print dialog modal to the reader's window; the message is laid out for the dialog's paper and drawn as vectors,
/// so "Print to File" saves the same pages. Save as PDF writes the pages on the default paper without a dialog, on a
/// worker thread. Errors are results.
/// </summary>
internal sealed class LinuxMailPrintPresenter(MailEngineHost engineHost, Func<Gtk.Widget?> view, Func<MailReaderSession?> reader,
    Func<PrintHeader> createHeader, IDispatcher dispatcher) : IMailPrintPresenter
{
    private bool _printing;

    public async Task<PrintingResult> PrintAsync(MailPrintRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        Task<PrintingResult> operation = Task.FromResult(PrintingResult.Unavailable);
        await dispatcher.ExecuteOnUIThread(() => operation = BeginPrint(request));
        return await operation;
    }

    private Task<PrintingResult> BeginPrint(MailPrintRequest request)
    {
        if (reader() is not { Current: not null } || view()?.GetRoot() is not Gtk.Window) return Task.FromResult(PrintingResult.Unavailable);
        if (_printing) return Task.FromResult(PrintingResult.Abandoned);
        _printing = true;
        var completion = new TaskCompletionSource<PrintingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Started from an idle callback: the caller (a menu item's activation) must not wait inside the dialog's main loop.
        MainLoop.Post(async () =>
        {
            try { completion.TrySetResult(await ShowDialogAsync(request)); }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Serilog.Log.Warning(exception, "Printing the message failed.");
                completion.TrySetResult(PrintingResult.Failed);
            }
            finally { _printing = false; }
        });
        return completion.Task;
    }

    private async Task<PrintingResult> ShowDialogAsync(MailPrintRequest request)
    {
        if (reader() is not { Current: not null } session || view()?.GetRoot() is not Gtk.Window window) return PrintingResult.Unavailable;
        var header = createHeader();
        var title = string.IsNullOrWhiteSpace(request.Title) ? header.Subject ?? Translator.MailItemNoSubject : request.Title;
        var printed = await MailPrintDialog.ShowAsync(window, engineHost.Backend,
            paper => session.CreatePrintDocument(EnginePrintDocuments.CreateOptions(title, header) with { PageSize = paper }), title);
        return printed ? PrintingResult.Submitted : PrintingResult.Canceled;
    }

    public async Task<PlatformOperationResult> ExportPdfAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path)) return new PlatformOperationResult(PlatformOperationStatus.Failed, "No PDF path was given.");

        try
        {
            PrintDocument? document = null;
            string? title = null;
            await dispatcher.ExecuteOnUIThread(() =>
            {
                if (reader() is not { Current: not null } session) return;
                var header = createHeader();
                title = header.Subject;
                document = session.CreatePrintDocument(EnginePrintDocuments.CreateOptions(header.Subject, header));
            });
            if (document is null) return new PlatformOperationResult(PlatformOperationStatus.Unavailable, Translator.Info_PDFSaveFailedTitle);

            var full = Path.GetFullPath(path);
            var written = await Task.Run(() =>
            {
                if (Path.GetDirectoryName(full) is { Length: > 0 } directory) Directory.CreateDirectory(directory);
                return LinuxPrint.ExportPdf(engineHost.Backend, document, full, title);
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
            Serilog.Log.Error(exception, "Saving the message as PDF failed.");
            return new PlatformOperationResult(PlatformOperationStatus.Failed, exception.Message);
        }
    }
}
