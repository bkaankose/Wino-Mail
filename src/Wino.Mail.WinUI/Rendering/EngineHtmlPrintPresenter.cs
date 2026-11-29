using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Windows.Graphics.Printing;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Platform;
using Wino.Core.Domain.Models.Printing;
using Wino.Mail.Rendering;
using Wino.Mail.WinUI.Interfaces;
using Wino.Renderer.Platform.Windows;
using Wino.Renderer.WinUI;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>
/// Prints an HTML document Wino builds (a calendar printout) through the print dialog of the active window, or saves
/// it as PDF. Call on the UI thread.
/// </summary>
public sealed class EngineHtmlPrintPresenter(MailEngineHost engineHost, IWinoWindowManager windowManager) : IHtmlPrintPresenter
{
    public async Task<PrintingResult> PrintAsync(HtmlPrintRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var windowHandle = GetWindowHandle();
        if (!WindowsPrintSession.IsUsableWindow(windowHandle))
            return PrintingResult.Unavailable;

        if (!await WindowsPrintSession.Gate.WaitAsync(0, cancellationToken))
            return PrintingResult.Unavailable;

        EngineHtmlPrintSource? source = null;
        try
        {
            source = new EngineHtmlPrintSource(engineHost, request);
            var result = await MailPrintDialog.ShowAsync(
                windowHandle,
                engineHost.Backend,
                source.Create,
                source.DefaultOptions,
                request.Title,
                message => Log.Debug("Calendar print: {Message}", message));

            if (cancellationToken.IsCancellationRequested)
                return PrintingResult.Canceled;

            if (!result.Shown)
                return PrintingResult.Abandoned;

            return result.Completion switch
            {
                PrintTaskCompletion.Submitted => PrintingResult.Submitted,
                PrintTaskCompletion.Canceled => PrintingResult.Canceled,
                PrintTaskCompletion.Failed => PrintingResult.Failed,
                _ => PrintingResult.Abandoned
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error(ex, "Printing {Title} failed.", request.Title);
            return PrintingResult.Failed;
        }
        finally
        {
            source?.Dispose();
            WindowsPrintSession.Gate.Release();
        }
    }

    public async Task<PlatformOperationResult> ExportPdfAsync(HtmlPrintRequest request, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(path);
        cancellationToken.ThrowIfCancellationRequested();

        if (!WindowsPrintSession.IsPrinterInstalled(WindowsPrint.PdfPrinterName))
            return new PlatformOperationResult(PlatformOperationStatus.Failed, string.Format(Translator.Info_PDFSavePrinterMissing, WindowsPrint.PdfPrinterName));

        try
        {
            using var source = new EngineHtmlPrintSource(engineHost, request);
            var document = source.Create(source.DefaultOptions);
            var result = await WindowsPrint.ExportPdfAsync(engineHost.Backend, document, path, request.Title, cancellationToken: cancellationToken);

            if (cancellationToken.IsCancellationRequested)
                return new PlatformOperationResult(PlatformOperationStatus.Cancelled);

            if (result.Succeeded)
                return new PlatformOperationResult(PlatformOperationStatus.Succeeded);

            Log.Warning("Saving {Title} as PDF ended with {Completion} (0x{HResult:X8}).", request.Title, result.Completion, result.HResult);
            return new PlatformOperationResult(PlatformOperationStatus.Failed, $"{Translator.Info_PDFSaveFailedTitle} (0x{result.HResult:X8})");
        }
        catch (OperationCanceledException)
        {
            return new PlatformOperationResult(PlatformOperationStatus.Cancelled);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error(ex, "Saving {Title} as PDF failed.", request.Title);
            return new PlatformOperationResult(PlatformOperationStatus.Failed, ex.Message);
        }
    }

    private nint GetWindowHandle()
    {
        var window = windowManager.ActiveWindow ?? windowManager.GetWindows().FirstOrDefault();
        return window is null ? nint.Zero : WinRT.Interop.WindowNative.GetWindowHandle(window);
    }
}
