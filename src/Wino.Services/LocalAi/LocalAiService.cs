#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wino.AI;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Translations;
using Wino.Services.Interfaces;

namespace Wino.Services.LocalAi;

public sealed class LocalAiService(
    ILocalAiAvailability availability,
    ITextAnalyzer textAnalyzer,
    IMailCategoryClassifier categoryClassifier,
    IPreferencesService preferences) : ILocalAiService
{
    private static readonly (MailCategory Category, float Confidence)[] NoCategories = [];

    public bool IsAvailable => availability.IsAvailable;

    public AnalysisContext CreateContext(DateTime? referenceLocal = null)
    {
        var settings = preferences.GetCurrentCalendarSettings();
        return new AnalysisContext(
            referenceLocal ?? DateTime.Now,
            TimeZoneInfo.Local.Id,
            settings.DayHeaderDisplayType == DayHeaderDisplayType.TwentyFourHour,
            settings.FirstDayOfWeek,
            GetPreferredLanguages());
    }

    public ValueTask<TextAnalysis> AnalyzeAsync(string text, AnalyzerProfile profile, CancellationToken cancellationToken = default)
        => AnalyzeAsync(new TextAnalysisRequest(text ?? string.Empty, profile, CreateContext()), cancellationToken);

    public async ValueTask<TextAnalysis> AnalyzeAsync(TextAnalysisRequest request, CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Text) || !await IsAvailableNowAsync(cancellationToken).ConfigureAwait(false))
            return TextAnalysis.Empty;

        return await textAnalyzer.AnalyzeAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<(MailCategory Category, float Confidence)>> ClassifyAsync(
        IReadOnlyList<(string Subject, string Body)> messages,
        CancellationToken cancellationToken = default)
    {
        if (messages is null || messages.Count == 0 || !await IsAvailableNowAsync(cancellationToken).ConfigureAwait(false))
            return NoCategories;

        return await categoryClassifier.ClassifyAsync(messages, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<bool> IsAvailableNowAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await availability.GetStateAsync(cancellationToken).ConfigureAwait(false) == LocalAiState.Available;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>The UI language first, then the system culture; hints only, the models are multilingual.</summary>
    private List<string> GetPreferredLanguages()
    {
        var languages = new List<string>(2);
        var folder = WinoTranslationDictionary.GetLanguageFileNameRelativePath(preferences.CurrentLanguage);
        if (!string.IsNullOrEmpty(folder))
            languages.Add(folder.Replace('_', '-'));

        var culture = CultureInfo.CurrentUICulture.Name;
        if (!string.IsNullOrEmpty(culture) && !languages.Contains(culture, StringComparer.OrdinalIgnoreCase))
            languages.Add(culture);

        return languages;
    }
}
