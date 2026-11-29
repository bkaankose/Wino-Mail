#nullable enable
namespace Wino.Core.Domain.Models.Printing;

/// <summary>An HTML document Wino builds itself (a calendar printout), printed or saved as PDF without a view.</summary>
public sealed record HtmlPrintRequest(string Title, string Html, string? DateText, bool Landscape, bool PrintBackgrounds);
