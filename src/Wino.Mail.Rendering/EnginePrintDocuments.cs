using System.Globalization;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Printing;
using Wino.Renderer.Primitives;
using Wino.Renderer.Print;

namespace Wino.Mail.Rendering;

/// <summary>The print options every head lays a message out with: paper, margins, the header and the page numbers.</summary>
public static class EnginePrintDocuments
{
    private const float MarginPx = 96;
    private const float HtmlMarginPx = 48;

    // A print dialog replaces the paper with the printer's; this size is only the default it opens with and the paper
    // of a PDF export.
    public static PrintOptions CreateOptions(string? title, PrintHeader header)
        => new(DefaultPaper(), PrintOptions.UniformMargins(MarginPx), 1, Backgrounds: false)
        {
            Header = header,
            MarginBoxes = PrintOptions.StandardMarginBoxes(title, header.Date, Translator.Reader_Print_PageWord, Translator.Reader_Print_OfWord)
        };

    /// <summary>The options of a document Wino builds (a calendar printout): no header block, the title and date in the margin.</summary>
    public static PrintOptions CreateHtmlOptions(HtmlPrintRequest request)
    {
        var paper = DefaultPaper();
        var size = request.Landscape ? new PxSize(paper.Height, paper.Width) : paper;

        return new(size, PrintOptions.UniformMargins(HtmlMarginPx), 1, request.PrintBackgrounds)
        {
            Header = null,
            MarginBoxes = PrintOptions.StandardMarginBoxes(request.Title, request.DateText, Translator.Reader_Print_PageWord, Translator.Reader_Print_OfWord)
        };
    }

    private static PxSize DefaultPaper() => RegionInfo.CurrentRegion.IsMetric ? PrintOptions.A4 : PrintOptions.Letter;
}
