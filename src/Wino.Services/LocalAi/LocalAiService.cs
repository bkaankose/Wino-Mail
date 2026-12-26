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

public sealed class LocalAiService : ILocalAiService, IDisposable
{
    private static readonly MailAnalysis[] NoAnalysis = [];

    private readonly ILocalAiAvailability _availability;
    private readonly ITextAnalyzer _textAnalyzer;
    private readonly IMailAnalyzer _mailAnalyzer;
    private readonly ILocalAiRuntimeState _runtime;
    private readonly IPreferencesService _preferences;
    private readonly Lock _gate = new();
    private CancellationTokenSource _available = new();

    public LocalAiService(
        ILocalAiAvailability availability,
        ITextAnalyzer textAnalyzer,
        IMailAnalyzer mailAnalyzer,
        ILocalAiRuntimeState runtime,
        IPreferencesService preferences)
    {
        _availability = availability;
        _textAnalyzer = textAnalyzer;
        _mailAnalyzer = mailAnalyzer;
        _runtime = runtime;
        _preferences = preferences;
        _availability.StateChanged += AvailabilityChanged;
    }

    public bool IsAvailable => _availability.IsAvailable;

    public AnalysisContext CreateContext(DateTime? referenceLocal = null)
    {
        var settings = _preferences.GetCurrentCalendarSettings();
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

        return await RunAsync(token => _textAnalyzer.AnalyzeAsync(request, token), cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<MailAnalysis>> AnalyzeMailAsync(
        IReadOnlyList<MailAnalysisInput> messages,
        bool unloadWhenDone,
        CancellationToken cancellationToken = default)
    {
        if (messages is null || messages.Count == 0 || !await IsAvailableNowAsync(cancellationToken).ConfigureAwait(false))
            return NoAnalysis;

        return await RunAsync(token => _mailAnalyzer.AnalyzeAsync(messages, unloadWhenDone, token), cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _availability.StateChanged -= AvailabilityChanged;
        lock (_gate)
            _available.Cancel();
    }

    /// <summary>Stops the analysis when the AI Features are turned off, and leaves no model behind that it loaded meanwhile.</summary>
    private async ValueTask<T> RunAsync<T>(Func<CancellationToken, ValueTask<T>> analyse, CancellationToken cancellationToken)
    {
        CancellationToken available;
        lock (_gate)
            available = _available.Token;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, available);
        try
        {
            return await analyse(linked.Token).ConfigureAwait(false);
        }
        finally
        {
            if (!_availability.IsAvailable)
                await _runtime.TrimAsync().ConfigureAwait(false);
        }
    }

    private void AvailabilityChanged(object? sender, EventArgs e)
    {
        if (_availability.IsAvailable)
            return;

        CancellationTokenSource stopped;
        lock (_gate)
        {
            stopped = _available;
            _available = new CancellationTokenSource();
        }

        stopped.Cancel();
    }

    private async ValueTask<bool> IsAvailableNowAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _availability.GetStateAsync(cancellationToken).ConfigureAwait(false) == LocalAiState.Available;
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
        var folder = WinoTranslationDictionary.GetLanguageFileNameRelativePath(_preferences.CurrentLanguage);
        if (!string.IsNullOrEmpty(folder))
            languages.Add(folder.Replace('_', '-'));

        var culture = CultureInfo.CurrentUICulture.Name;
        if (!string.IsNullOrEmpty(culture) && !languages.Contains(culture, StringComparer.OrdinalIgnoreCase))
            languages.Add(culture);

        return languages;
    }
}
