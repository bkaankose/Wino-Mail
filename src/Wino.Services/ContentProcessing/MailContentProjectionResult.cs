#nullable enable
using System;
using System.Collections.Generic;
using Wino.Mail.Contracts.Content;
using Wino.Tuval.Extraction;

namespace Wino.Services.ContentProcessing;

public sealed class MailContentProjectionResult
{
    private readonly TextPartDocument? _document;
    private readonly IReadOnlyDictionary<string, string>? _partIds;
    private IReadOnlyDictionary<string, string>? _appliedTranslations;
    private string? _appliedLanguage;
    private string _appliedHtml = string.Empty;

    internal MailContentProjectionResult(MailContentProjection projection, TextPartDocument? document, IReadOnlyDictionary<string, string>? partIds)
    {
        Projection = projection;
        _document = document;
        _partIds = partIds;
    }

    public MailContentProjection Projection { get; }

    /// <summary>
    /// Writes translated segments back into their blocks and returns the body HTML. A segment the translation changed
    /// beyond its markers keeps its source text. <paramref name="language"/> is written as lang (and dir) on the
    /// translated blocks.
    /// </summary>
    public string ApplyTranslations(IReadOnlyDictionary<string, string> translations, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(translations);
        if (_document is null || _partIds is null)
            throw new InvalidOperationException("Only a text part projection takes translations.");

        if (ReferenceEquals(translations, _appliedTranslations) && string.Equals(language, _appliedLanguage, StringComparison.Ordinal))
            return _appliedHtml;

        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (segmentId, text) in translations)
        {
            if (_partIds.TryGetValue(segmentId, out var partId) && !string.IsNullOrWhiteSpace(text))
                replacements[partId] = text;
        }

        _document.Replace(replacements, new TextReplaceOptions { Language = string.IsNullOrWhiteSpace(language) ? null : language });
        _appliedTranslations = translations;
        _appliedLanguage = language;
        _appliedHtml = _document.ToHtml();
        return _appliedHtml;
    }
}
