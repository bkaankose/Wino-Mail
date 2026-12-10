#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>
/// One instance per app. A head that draws suggestions sets <see cref="HasPresenter"/>; without one no input is
/// analyzed and nothing is filled, so a head never changes a field the user cannot see being changed or undo.
/// </summary>
public sealed class SmartSuggestionOptions
{
    private readonly HashSet<Guid> _dismissedMails = [];

    public SmartSuggestionOptions(SuggestionMuteStore? muteStore = null)
    {
        MuteStore = muteStore;
    }

    public bool HasPresenter { get; init; }

    /// <summary>The head opens the review popup with Command-period (macOS), so announcements name that key.</summary>
    public bool ReviewUsesCommandKey { get; init; }

    public SuggestionPresentation Presentation { get; set; } = SuggestionPresentation.Preview;

    /// <summary>The details the user muted; null in a host that keeps none.</summary>
    public SuggestionMuteStore? MuteStore { get; }

    /// <summary>The reader's suggestions for this message were dismissed; they stay away until the app closes.</summary>
    public void DismissForMail(Guid mailUniqueId)
    {
        lock (_dismissedMails)
            _dismissedMails.Add(mailUniqueId);
    }

    public bool IsDismissedForMail(Guid mailUniqueId)
    {
        lock (_dismissedMails)
            return _dismissedMails.Contains(mailUniqueId);
    }
}
