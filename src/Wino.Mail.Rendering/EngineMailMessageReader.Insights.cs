using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.AI;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.ViewModels.Helpers;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Services.Interfaces;
using Wino.Tuval;
using Wino.Tuval.Extraction;
using Wino.Tuval.Primitives;

namespace Wino.Mail.Rendering;

public sealed partial class EngineMailMessageReader
{
    private MailReaderSession? _watchedReader;
    private MailInsights? _reportedInsights;
    private CapturingTextAnalyzer? _textAnalyzer;
    private Func<DateTimeOffset?, AnalysisContext>? _analysisContextFactory;
    private DateTime _analysisReferenceLocal = DateTime.Now;
    private bool _showDates;

    /// <summary>
    /// Raised on the UI thread when the reader has analysed the shown message: its structured data and the dates in
    /// its text. Raised with <see cref="MailReaderInsights.Empty"/> when a message without analysis is shown. When the
    /// local model read the text, the insights are <see cref="AnalyzedReaderInsights"/> with its whole answer.
    /// </summary>
    public event EventHandler<MailReaderInsights>? InsightsChanged;


    private InsightKinds ToInsightKinds(MailRenderingOptions? options)
    {
        var kinds = InsightKinds.None;

        if (options?.FindStructuredData == true)
            kinds |= InsightKinds.StructuredData;

        _showDates = options?.FindDates == true;

        if (_presentation.TextAnalyzer is not null && _showDates)
            kinds |= InsightKinds.Dates;

        return kinds;
    }

    /// <summary>
    /// The local model, when it can run now. The same analyser and factory stay with this reader: the engine analyses
    /// the shown message again whenever either is replaced.
    /// </summary>
    private void PrepareTextAnalysis()
    {
        if (_engineHost.LocalAi is not { IsAvailable: true } localAi)
        {
            _presentation.TextAnalyzer = null;
            return;
        }

        _textAnalyzer ??= new CapturingTextAnalyzer(localAi, _engineHost.LocalMailAnalysis);
        _analysisContextFactory ??= sent =>
        {
            // "Friday" in a message means the Friday after it was sent.
            var reference = sent?.LocalDateTime ?? DateTime.Now;
            _analysisReferenceLocal = reference;
            return localAi.CreateContext(reference);
        };

        _presentation.TextAnalyzer = _textAnalyzer;
        _presentation.AnalysisContextFactory = _analysisContextFactory;
    }

    private void WatchInsights()
    {
        var reader = _view.Reader;
        if (ReferenceEquals(reader, _watchedReader))
            return;

        StopWatchingInsights();
        _watchedReader = reader;

        if (reader is null)
            return;

        reader.InsightsChanged += Reader_InsightsChanged;
        reader.TrackersChanged += Reader_TrackersChanged;

        // The pass may have finished before the session was watched.
        if (reader.Insights is not null)
            Reader_InsightsChanged(reader, EventArgs.Empty);
    }

    private void StopWatchingInsights()
    {
        _watchedReader?.InsightsChanged -= Reader_InsightsChanged;
        _watchedReader?.TrackersChanged -= Reader_TrackersChanged;
        _watchedReader = null;
    }

    private void Reader_InsightsChanged(object? sender, EventArgs e)
    {
        if (sender is not MailReaderSession reader || !ReferenceEquals(reader, _watchedReader))
            return;

        var insights = reader.Insights;
        if (ReferenceEquals(insights, _reportedInsights))
            return;

        _reportedInsights = insights;

        if (insights is null)
            return;

        Log.Debug("Reader insights: {StructuredCount} structured items, {DateCount} dates, limits {Limits}",
            insights.StructuredData.Count, insights.Dates.Count, string.Join(",", insights.LimitsHit));

        var dates = _showDates ? ToDomainDates(insights.Dates) : [];
        if (dates.Length > 0)
            reader.HighlightRanges(dates.Select(date => insights.Dates[date.Index].Range).ToArray(), HighlightStyle.Underline);

        var structuredData = insights.StructuredData.Select(ToDomainItem).ToArray();
        // A message shown again may get its insights from the engine without a new model run; the answer kept for it then
        // still gives its suggestions.
        var captured = _textAnalyzer?.Last is { Token.IsCancellationRequested: false } last ? last : _textAnalyzer?.ForCurrentSource();
        MailReaderInsights result = captured is not null
            ? new AnalyzedReaderInsights(structuredData, dates, captured.Analysis, captured.ReferenceLocal)
            : new MailReaderInsights(structuredData, dates);

        InsightsChanged?.Invoke(this, result);
    }

    /// <summary>The date whose text is at <paramref name="x"/>, <paramref name="y"/> in view coordinates, if any.</summary>
    public MailDetectedDate? GetDateAt(double x, double y)
    {
        if (!_showDates || _view.Reader is not { Insights: { } insights } reader)
            return null;

        if (reader.HitTest(new PxPoint((float)x, (float)y)).Date is not { } date)
            return null;

        var index = IndexOf(insights.Dates, date);
        return index < 0 ? null : ToDomainDate(insights.Dates, index);
    }

    /// <summary>The date a context menu target names by its index, while the analysis that found it is still current.</summary>
    public MailDetectedDate? GetDate(int index)
        => _showDates && _view.Reader is { Insights: { } insights } && index >= 0 && index < insights.Dates.Count
            ? ToDomainDate(insights.Dates, index)
            : null;

    private static int IndexOf(IReadOnlyList<DetectedDate> dates, DetectedDate date)
    {
        for (var i = 0; i < dates.Count; i++)
        {
            if (ReferenceEquals(dates[i], date) || dates[i] == date)
                return i;
        }

        return -1;
    }

    private MailDetectedDate[] ToDomainDates(IReadOnlyList<DetectedDate> dates)
    {
        var result = new List<MailDetectedDate>(dates.Count);
        for (var i = 0; i < dates.Count; i++)
        {
            if (ToDomainDate(dates, i) is { } date)
                result.Add(date);
        }

        return [.. result];
    }

    /// <summary>A date with the time written next to it, or a time with its date; null when the model is unsure or resolved nothing.</summary>
    private MailDetectedDate? ToDomainDate(IReadOnlyList<DetectedDate> dates, int index)
    {
        var date = dates[index];
        EntityValue? neighbour = null;

        if (index + 1 < dates.Count && DetectedDateMapping.AreAdjacent(date.Range.End, dates[index + 1].Range.Start)
            && DetectedDateMapping.CanPair(date.Value, dates[index + 1].Value))
        {
            neighbour = dates[index + 1].Value;
        }
        else if (index > 0 && DetectedDateMapping.AreAdjacent(dates[index - 1].Range.End, date.Range.Start)
                 && DetectedDateMapping.CanPair(dates[index - 1].Value, date.Value))
        {
            neighbour = dates[index - 1].Value;
        }

        return DetectedDateMapping.ToMailDate(index, date.Text, date.Value, date.Confidence, neighbour, _analysisReferenceLocal);
    }

    private static MailStructuredItem ToDomainItem(StructuredItem item)
        => new(item.Type, item.Properties.Select(static property => new MailStructuredProperty(property.Name, ToDomainValue(property.Value))).ToArray());

    private static MailStructuredValue ToDomainValue(StructuredValue value) => value switch
    {
        StructuredValue.Text text => new MailStructuredText(text.Value),
        StructuredValue.Number number => new MailStructuredNumber(number.Value),
        StructuredValue.Boolean boolean => new MailStructuredBoolean(boolean.Value),
        StructuredValue.Item item => ToDomainItem(item.Value),
        StructuredValue.List list => new MailStructuredList(list.Values.Select(ToDomainValue).ToArray()),
        _ => new MailStructuredText(string.Empty)
    };

    private void ResetInsights()
    {
        _reportedInsights = null;
        _textAnalyzer?.Forget();
        InsightsChanged?.Invoke(this, MailReaderInsights.Empty);
    }

    /// <summary>
    /// The engine's analyser for one reader. It keeps the model's last whole answer, which the engine reduces to dates,
    /// so a page that builds on the answer needs no second model run.
    /// </summary>
    private sealed class CapturingTextAnalyzer(ILocalAiService localAi, ILocalMailAnalysisService? localMailAnalysis) : ITextAnalyzer
    {
        private const int KeptAnswers = 32;
        private readonly Dictionary<StoredMail, CapturedAnalysis> _bySource = [];
        private CapturedAnalysis? _last;
        private StoredMail? _source;
        private string? _subject;

        public CapturedAnalysis? Last => Volatile.Read(ref _last);

        public void Forget() => Volatile.Write(ref _last, null);

        /// <summary>The last whole answer for the stored mail the reader shows now, from an earlier pass.</summary>
        public CapturedAnalysis? ForCurrentSource()
        {
            if (Volatile.Read(ref _source) is not { } source) return null;
            lock (_bySource) return _bySource.TryGetValue(source, out var kept) ? kept : null;
        }

        /// <summary>The stored mail the next passes read (null for a message opened from a file), and its subject.</summary>
        public void SetSource(Guid? accountId, Guid? fileId, string? subject)
        {
            Volatile.Write(ref _subject, string.IsNullOrWhiteSpace(subject) ? null : subject);
            Volatile.Write(ref _source, accountId is { } account && fileId is { } file ? new StoredMail(account, file) : null);
        }

        public async ValueTask<TextAnalysis> AnalyzeAsync(TextAnalysisRequest request, CancellationToken cancellationToken = default)
        {
            // A stored mail is read by the model once; its insights are placed into the shown text instead of a new run.
            TextAnalysis analysis;
            try
            {
                analysis = Volatile.Read(ref _source) is { } source && localMailAnalysis is not null &&
                           await localMailAnalysis.GetInsightsAsync(source.AccountId, source.FileId, cancellationToken).ConfigureAwait(false) is { } stored
                    ? StoredInsightPlacement.Place(stored, request.Text)
                    : await localAi.AnalyzeAsync(WithSubject(request), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return TextAnalysis.Empty;
            }

            // A pass the engine cancelled belongs to a message that is no longer shown.
            if (!cancellationToken.IsCancellationRequested)
            {
                var captured = new CapturedAnalysis(analysis, request.Context.ReferenceLocal, cancellationToken);
                Volatile.Write(ref _last, captured);
                if (Volatile.Read(ref _source) is { } shown)
                {
                    lock (_bySource)
                    {
                        if (_bySource.Count >= KeptAnswers && !_bySource.ContainsKey(shown)) _bySource.Clear();
                        _bySource[shown] = captured;
                    }
                }
            }

            return DateTimeEntityMerge.Merge(analysis, request.Text);
        }

        private TextAnalysisRequest WithSubject(TextAnalysisRequest request)
            => request.Subject is null && Volatile.Read(ref _subject) is { } subject
                ? request with { Subject = subject }
                : request;
    }

    private sealed record CapturedAnalysis(TextAnalysis Analysis, DateTime ReferenceLocal, CancellationToken Token);

    private sealed record StoredMail(Guid AccountId, Guid FileId);
}
