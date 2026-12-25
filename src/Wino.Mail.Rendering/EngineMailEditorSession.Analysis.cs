using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Wino.AI;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.ViewModels.Helpers;
using Wino.Tuval;
using Wino.Tuval.Extraction;

namespace Wino.Mail.Rendering;

/// <summary>
/// The local model in the composer: dates and times in the user's own text are marked as they type, the head's menu
/// acts on a marked one, and Send reads the whole own text once (an attachment the text mentions, a promise).
/// Only the mail composer turns it on; signatures, templates and event notes are not analysed.
/// </summary>
public sealed partial class EngineMailEditorSession
{
    private bool _isTextAnalysisEnabled;
    private Func<AnalysisContext>? _analysisContextProvider;

    /// <summary>Turns the local model on for this editor. Without a local model in the host, or after disposal, it does nothing.</summary>
    public Task EnableTextAnalysisAsync()
        => RunAsync(() =>
        {
            if (_disposed || _engineHost.LocalAi is null || _isTextAnalysisEnabled)
                return Task.CompletedTask;

            _isTextAnalysisEnabled = true;
            ApplyTextAnalysis();
            return Task.CompletedTask;
        });

    public Task<TextAnalysis> AnalyzeOwnTextAsync(CancellationToken cancellationToken = default)
        => RunAsync(async () =>
        {
            if (!_isTextAnalysisEnabled || await WhenIdleAsync(cancellationToken) is not { TextAnalyzer: not null } composer)
                return TextAnalysis.Empty;

            _untouchedAnalyzer?.IsOpen = true;
            try
            {
                return DateTimeEntityMerge.Split(await composer.AnalyzeOwnTextAsync(cancellationToken));
            }
            finally
            {
                _untouchedAnalyzer?.IsOpen = false;
            }
        });

    public Task<string> GetOwnTextAsync(CancellationToken cancellationToken = default)
        => RunAsync(async () =>
        {
            if (await WhenIdleAsync(cancellationToken) is not { } composer)
                return string.Empty;

            var parts = composer.GetTextParts(new TextPartOptions
            {
                Scope = TextPartScope.Document,
                Sections = ContentSections.CurrentMessage,
                Skip = TextPartSkip.None
            });

            return string.Join('\n', parts.Parts.Select(static part => InlineMarker().Replace(AtomMarker().Replace(part.Text, " "), string.Empty)));
        });

    [GeneratedRegex(@"\u27E6p\d+\u27E7")]
    private static partial Regex AtomMarker();

    [GeneratedRegex(@"\u27E6/?i\d+\u27E7")]
    private static partial Regex InlineMarker();

    /// <summary>
    /// The date a composer menu target names by its index in the marked entities, with the time written next to it.
    /// Call on the UI thread, from the menu the engine asked for.
    /// </summary>
    public MailDetectedDate? GetEntityDate(int index)
    {
        if (_view.Composer is not { } composer)
            return null;

        var entities = composer.Entities;
        if (index < 0 || index >= entities.Count)
            return null;

        var entity = entities[index];
        var (start, end) = composer.GetEntityRange(entity);
        if (start < 0)
            return null;

        EntityValue? neighbour = null;

        if (index + 1 < entities.Count && DetectedDateMapping.CanPair(entity.Value, entities[index + 1].Value)
            && DetectedDateMapping.AreAdjacent(end, composer.GetEntityRange(entities[index + 1]).Start))
        {
            neighbour = entities[index + 1].Value;
        }
        else if (index > 0 && DetectedDateMapping.CanPair(entities[index - 1].Value, entity.Value)
                 && composer.GetEntityRange(entities[index - 1]) is { Start: >= 0 } previous
                 && DetectedDateMapping.AreAdjacent(previous.End, start))
        {
            neighbour = entities[index - 1].Value;
        }

        return DetectedDateMapping.ToMailDate(index, entity.Text, entity.Value, entity.Confidence, neighbour, DateTime.Now);
    }

    private DateTimeMergingTextAnalyzer? _mergingAnalyzer;
    private UntouchedDraftAnalyzer? _untouchedAnalyzer;
    private bool _isOwnTextTouched;

    public event EventHandler? OwnTextEdited;

    /// <summary>
    /// Only after the first caret or edit change in an analysed composer, which stands for the body getting focus because
    /// the engine reports none: the draft opening and the signature written before that read nothing.
    /// </summary>
    private void RaiseOwnTextEdited()
    {
        if (_disposed || !_isTextAnalysisEnabled || !_isOwnTextTouched)
            return;

        OwnTextEdited?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The engine reads the whole own text as soon as it has an analyser, and a signature written into a new draft counts
    /// as own text. It gets the working analyser with the first caret or edit change, so opening a composer does not load
    /// the model.
    /// </summary>
    private void StartTextAnalysisOnTouch()
    {
        if (_disposed || !_isTextAnalysisEnabled || _isOwnTextTouched || _loadTask is { IsCompleted: false })
            return;

        _isOwnTextTouched = true;
        ApplyTextAnalysis();
    }

    private ITextAnalyzer? ComposerTextAnalyzer
    {
        get
        {
            if (!_isTextAnalysisEnabled || _engineHost.LocalAi is not { } localAi)
                return null;

            _mergingAnalyzer ??= new DateTimeMergingTextAnalyzer(localAi);
            return _isOwnTextTouched ? _mergingAnalyzer : _untouchedAnalyzer ??= new UntouchedDraftAnalyzer(_mergingAnalyzer);
        }
    }

    private Func<AnalysisContext>? ComposerAnalysisContextProvider
    {
        get
        {
            if (!_isTextAnalysisEnabled || _engineHost.LocalAi is not { } localAi)
                return null;

            return _analysisContextProvider ??= () => localAi.CreateContext();
        }
    }

    private void ApplyTextAnalysis()
    {
        if (_view.Composer is not { } composer)
            return;

        if (!ReferenceEquals(composer.AnalysisContextProvider, ComposerAnalysisContextProvider))
            composer.AnalysisContextProvider = ComposerAnalysisContextProvider;

        if (!ReferenceEquals(composer.TextAnalyzer, ComposerTextAnalyzer))
            composer.TextAnalyzer = ComposerTextAnalyzer;
    }

    /// <summary>Answers the engine's own passes with nothing; only the reading before Send opens it.</summary>
    private sealed class UntouchedDraftAnalyzer(ITextAnalyzer analyzer) : ITextAnalyzer
    {
        private volatile bool _isOpen;

        public bool IsOpen { set => _isOpen = value; }

        public ValueTask<TextAnalysis> AnalyzeAsync(TextAnalysisRequest request, CancellationToken cancellationToken = default)
            => _isOpen ? analyzer.AnalyzeAsync(request, cancellationToken) : ValueTask.FromResult(TextAnalysis.Empty);
    }
}
