#nullable enable
using System;
namespace Wino.Services.ContentProcessing;

public interface IHtmlContentSanitizer
{
    SanitizedMailBody Sanitize(string html, int maxInputCharacters);
}
