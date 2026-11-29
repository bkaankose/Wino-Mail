using CoreGraphics;
using Serilog;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Platform;
using Wino.Core.Domain.Models.Printing;
using Wino.Mail.Rendering;
using Wino.Renderer.Platform.Apple;
using Wino.Renderer.UIKit;

namespace Wino.Mail.UIKit.Infrastructure;

/// <summary>
/// Prints an HTML document Wino builds (a calendar printout) the way <see cref="UIKitEngineMailPrintPresenter"/> prints a
/// message: the renderer lays it out for the paper of the system print sheet, whose own PDF option also saves it. On iPad
/// the sheet is a popover from the top trailing corner of the top-most page, where the calendar's view menu and the event
/// details panel sit. Save as PDF writes the pages on the default paper without a sheet.
/// </summary>
public sealed class UIKitEngineHtmlPrintPresenter(MailEngineHost engineHost, IUIKitShellHost host, IDispatcher dispatcher) : IHtmlPrintPresenter
{
    private const double AnchorInset = 44;

    private static bool IsPresenting { get; set; }

    public async Task<PrintingResult> PrintAsync(HtmlPrintRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        Task<PrintingResult> operation = Task.FromResult(PrintingResult.Unavailable);
        await dispatcher.ExecuteOnUIThread(() => operation = PresentAsync(request));
        return await operation;
    }

    private async Task<PrintingResult> PresentAsync(HtmlPrintRequest request)
    {
        // UIKit drops the print sheet if it is presented while the "Print calendar" sheet is still closing.
        for (var wait = 0; wait < 40 && IsSheetClosing(); wait++)
            await Task.Delay(25);

        if (host.TopViewController?.ViewIfLoaded is not { Window: not null } anchor) return PrintingResult.Unavailable;
        if (!UIPrintInteractionController.PrintingAvailable) return PrintingResult.Unavailable;
        if (IsPresenting) return PrintingResult.Abandoned;

        IsPresenting = true;
        EngineHtmlPrintSource? source = null;
        try
        {
            source = new EngineHtmlPrintSource(engineHost, request);
            var options = source.DefaultOptions;
            var printed = await MailPrintController.PresentAsync(engineHost.Backend, paper => source.Create(options with { PageSize = paper }),
                request.Title, anchor, AnchorRect(anchor));
            return printed ? PrintingResult.Submitted : PrintingResult.Canceled;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Error(exception, "Printing {Title} failed.", request.Title);
            return PrintingResult.Failed;
        }
        finally
        {
            IsPresenting = false;
            source?.Dispose();
        }
    }

    private bool IsSheetClosing()
        => host.TopViewController?.ViewIfLoaded?.Window?.RootViewController?.PresentedViewController is { IsBeingDismissed: true };

    private static CGRect AnchorRect(UIView anchor)
    {
        var safe = anchor.SafeAreaInsets;
        var x = Math.Max(0, (double)(anchor.Bounds.Width - safe.Right) - AnchorInset);
        return new CGRect(x, safe.Top, AnchorInset, AnchorInset);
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
