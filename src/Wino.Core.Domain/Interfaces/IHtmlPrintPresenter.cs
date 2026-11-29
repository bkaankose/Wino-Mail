#nullable enable
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Platform;
using Wino.Core.Domain.Models.Printing;

namespace Wino.Core.Domain.Interfaces;

/// <summary>Prints an HTML document Wino builds, or saves it as PDF, through the platform's print dialog.</summary>
public interface IHtmlPrintPresenter
{
    Task<PrintingResult> PrintAsync(HtmlPrintRequest request, CancellationToken cancellationToken = default);
    Task<PlatformOperationResult> ExportPdfAsync(HtmlPrintRequest request, string path, CancellationToken cancellationToken = default);
}
