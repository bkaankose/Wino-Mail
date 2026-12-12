#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Wino.AI;
using Wino.Core.Domain.Models.Tasks;
using Wino.Mail.ViewModels.Helpers;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

/// <summary>
/// The due date, repeat and importance the local model reads in the quick add text, as pills above the box. Only the
/// pills the user turns on reach the new task, and their words leave its title.
/// </summary>
public partial class ToDoPageViewModel
{
    private ILocalAiService? _localAi;
    private SuggestionPillSet? _quickAddPills;

    public SuggestionPillSet QuickAddPills => _quickAddPills ??= new SuggestionPillSet(_localAi, BuildQuickAddPillsAsync, ExecuteUIThread);

    partial void OnComposerTextChanged(string value) => QuickAddPills.TextChanged(value);

    private async ValueTask<IReadOnlyList<SuggestionItem>?> BuildQuickAddPillsAsync(string text, TextAnalysis analysis)
    {
        // "Ask each time" is answered at add; the preview uses the list a new task would most likely go to.
        if (_localAi is null || (SelectedList ?? GetWritableDestinationList()) is not { } destination)
            return null;

        var capabilities = await _taskService.GetTaskCapabilitiesAsync(destination.Id).ConfigureAwait(false);
        return SmartTextDetails.BuildTaskItems(text, analysis, capabilities, _localAi.CreateContext(), includeDue: ComposerDueDate is null, out _);
    }

    /// <summary>The fields the turned-on pills give a task added to <paramref name="destination"/>; null when none is on.</summary>
    private async Task<QuickAddTaskFields?> ReadAppliedQuickAddFieldsAsync(string? composerText, Wino.Core.Domain.Entities.Shared.AccountTaskList destination)
    {
        var pills = QuickAddPills;
        var applied = pills.Applied.ToList();
        if (applied.Count == 0 || pills.Analysis is not { } analysis || !string.Equals(pills.AnalyzedText, composerText, StringComparison.Ordinal))
            return null;

        var text = composerText ?? string.Empty;
        var capabilities = await _taskService.GetTaskCapabilitiesAsync(destination.Id).ConfigureAwait(false);
        var accepted = applied.Select(static pill => pill.Field).ToHashSet();
        var title = SmartTextDetails.RemoveSpans(text, applied.SelectMany(static pill => pill.Item.Entities));
        var fields = SmartTextDetails.ReadTaskFields(text, analysis, capabilities, DateTime.Now).Limit(accepted, title);
        return fields with { Title = title };
    }
}
