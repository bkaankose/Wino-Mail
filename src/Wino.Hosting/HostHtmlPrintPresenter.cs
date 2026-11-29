using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Platform;
using Wino.Core.Domain.Models.Printing;

namespace Wino.Hosting;

/// <summary>A host has no print dialog and no PDF printer: every request is recorded and answered as unavailable.</summary>
internal sealed class HostHtmlPrintPresenter(HostInteractionLog log) : IHtmlPrintPresenter
{
    private const string Unavailable = "unavailable";

    public Task<PrintingResult> PrintAsync(HtmlPrintRequest request, CancellationToken cancellationToken = default)
    {
        log.Record(HostInteractionKind.Dialog, nameof(PrintAsync), request.Title, Unavailable);
        return Task.FromResult(PrintingResult.Unavailable);
    }

    public Task<PlatformOperationResult> ExportPdfAsync(HtmlPrintRequest request, string path, CancellationToken cancellationToken = default)
    {
        log.Record(HostInteractionKind.Dialog, nameof(ExportPdfAsync), $"{request.Title} -> {path}", Unavailable);
        return Task.FromResult(new PlatformOperationResult(PlatformOperationStatus.Unavailable));
    }
}
