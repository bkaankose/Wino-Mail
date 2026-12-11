#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;
using Wino.AI;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>
/// The pills above a quick add box: the text is read by the local model a moment after typing stops, and
/// <paramref name="build"/> turns the answer into one detail per field. A detail that is still found after more typing
/// keeps its pill and whether it is used.
/// </summary>
public sealed partial class SuggestionPillSet(
    ILocalAiService? localAi,
    Func<string, TextAnalysis, ValueTask<IReadOnlyList<SuggestionItem>?>> build,
    Func<Action, Task> runOnUiThread,
    Action<SuggestionPillViewModel>? appliedChanged = null) : ObservableObject
{
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(350);

    private CancellationTokenSource? _pending;
    private CancellationTokenSource? _warmUp;

    public ObservableCollection<SuggestionPillViewModel> Pills { get; } = [];

    [ObservableProperty]
    public partial bool HasPills { get; private set; }

    /// <summary>The text the shown pills were read from.</summary>
    public string AnalyzedText { get; private set; } = string.Empty;

    public TextAnalysis? Analysis { get; private set; }

    public bool IsAvailable => localAi is { IsAvailable: true };

    public IEnumerable<SuggestionPillViewModel> Applied => Pills.Where(static pill => pill.IsApplied);

    public void TextChanged(string? text)
    {
        _pending?.Cancel();
        _pending = null;

        // No IsAvailable check here: it stays false until the model has started once, and AnalyzeAsync starts it.
        if (string.IsNullOrWhiteSpace(text) || localAi is null)
        {
            _ = runOnUiThread(Clear);
            return;
        }

        var cancel = new CancellationTokenSource();
        _pending = cancel;
        _ = ReadAsync(text, cancel.Token);
    }

    /// <summary>
    /// The input got focus: loads the model now, so the first pills do not wait for it. Nothing loads at page navigation
    /// or app start; <see cref="InputLostFocus"/> cancels a load that has not started.
    /// </summary>
    public void InputFocused()
    {
        if (localAi is null || _warmUp is not null)
            return;

        var cancel = new CancellationTokenSource();
        _warmUp = cancel;
        _ = WarmUpAsync(cancel.Token);
    }

    public void InputLostFocus()
    {
        _warmUp?.Cancel();
        _warmUp = null;
    }

    private async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (localAi is not null)
                await localAi.WarmUpAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning(ex, "Loading the local model for suggestions failed.");
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Reads the current text again, for a change outside the text that changes what can be offered.</summary>
    public void Refresh() => TextChanged(AnalyzedText);

    /// <summary>Removes every pill without taking back what they filled.</summary>
    public void Clear()
    {
        _pending?.Cancel();
        _pending = null;
        AnalyzedText = string.Empty;
        Analysis = null;

        foreach (var pill in Pills)
            pill.IsSilent = true;

        Pills.Clear();
        HasPills = false;
    }

    private async Task ReadAsync(string text, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TypingPause, cancellationToken).ConfigureAwait(false);
            if (localAi is null)
                return;

            var analysis = await localAi.AnalyzeAsync(text, AnalyzerProfile.QuickAdd, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                return;

            var items = analysis.Entities.Count == 0 ? null : await build(text, analysis).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                return;

            await runOnUiThread(() =>
            {
                if (!cancellationToken.IsCancellationRequested)
                    Show(text, analysis, items);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Reading the typed text for suggestions failed.");
        }
    }

    /// <summary>
    /// Updates the pills in place: a detail still found keeps its pill (and whether it is used), so only new pills
    /// appear and only gone ones leave.
    /// </summary>
    private void Show(string text, TextAnalysis analysis, IReadOnlyList<SuggestionItem>? items)
    {
        var kept = items?
            .Where(static item => item.Field != SuggestionField.Title && item.Band != SuggestionConfidenceBand.Dropped)
            .ToList() ?? [];

        AnalyzedText = text;
        Analysis = analysis;

        for (var i = Pills.Count - 1; i >= 0; i--)
        {
            if (!kept.Exists(Pills[i].Matches))
            {
                Pills[i].IsSilent = true;
                Pills.RemoveAt(i);
            }
        }

        for (var i = 0; i < kept.Count; i++)
        {
            var item = kept[i];
            var existing = Pills.FirstOrDefault(pill => pill.Matches(item));
            if (existing is null)
            {
                Pills.Insert(Math.Min(i, Pills.Count), new SuggestionPillViewModel(item, OnAppliedChanged));
                continue;
            }

            existing.Item = item;
            var index = Pills.IndexOf(existing);
            if (index != i && i < Pills.Count)
                Pills.Move(index, i);
        }

        HasPills = Pills.Count > 0;
    }

    private void OnAppliedChanged(SuggestionPillViewModel pill) => appliedChanged?.Invoke(pill);
}
