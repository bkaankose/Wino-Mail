using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.SmartSearch;
using Wino.Mail.Controls.Core.SearchBar;

namespace Wino.Mail.ViewModels;

/// <summary>What the Smart Search card above the mail list shows.</summary>
public enum SmartSearchCardState
{
    None,
    Searching,
    Answered,
    NotFound,
    TurnedOff,
    NotReady,
    Failed,
}

/// <summary>
/// Smart Search in the search box: the typed text is a question, the answer goes into a card above the list, and the
/// list holds only the mails the answer comes from, each with the reason in place of its preview text.
/// </summary>
public partial class MailListPageViewModel
{
    private readonly ISmartSearchService _smartSearch;

    // The answer belongs to the criteria object of one submit. A reload of the same list (sorting, a setting) shows it
    // again; only a new submit asks, and pays, again.
    private volatile SmartSearchListing _smartListing = SmartSearchListing.None;

    // The list on screen was projected for an answer: its mails stand alone, without their threads.
    private bool _isSmartListProjection;

    private sealed record SmartSearchListing(MailSearchCriteria Criteria, SmartSearchResult Result, IReadOnlyDictionary<Guid, string> Reasons)
    {
        public static SmartSearchListing None { get; } = new(null, null, new Dictionary<Guid, string>());
    }

    /// <summary>The search box shows the Smart pill.</summary>
    [ObservableProperty]
    public partial bool IsSmartSearchAvailable { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSmartSearching))]
    [NotifyPropertyChangedFor(nameof(IsSmartSearchCardVisible))]
    [NotifyPropertyChangedFor(nameof(IsSmartSearchAnswer))]
    [NotifyPropertyChangedFor(nameof(SmartSearchActionText))]
    [NotifyPropertyChangedFor(nameof(HasSmartSearchAction))]
    public partial SmartSearchCardState SmartSearchState { get; set; }

    [ObservableProperty]
    public partial string SmartSearchTitle { get; set; } = string.Empty;

    /// <summary>The answer, or what to do when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSmartSearchMessage))]
    public partial string SmartSearchMessage { get; set; } = string.Empty;

    /// <summary>A quiet line under the answer: check it, and whether mail is still being downloaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSmartSearchNote))]
    public partial string SmartSearchNote { get; set; } = string.Empty;

    public bool HasSmartSearchMessage => SmartSearchMessage.Length > 0;
    public bool HasSmartSearchNote => SmartSearchNote.Length > 0;
    public bool IsSmartSearching => SmartSearchState == SmartSearchCardState.Searching;
    public bool IsSmartSearchCardVisible => SmartSearchState != SmartSearchCardState.None;
    public bool IsSmartSearchAnswer => SmartSearchState == SmartSearchCardState.Answered;
    public bool HasSmartSearchAction => SmartSearchState == SmartSearchCardState.TurnedOff;
    public string SmartSearchActionText => HasSmartSearchAction ? Translator.SmartSearch_OpenSettings : string.Empty;

    /// <summary>The search on screen, or the one that runs, is a question.</summary>
    public bool IsSmartSearch => SearchCriteria.ExecutionMode == SearchMode.Smart;

    /// <summary>Reads again whether the user has Smart Search. Call it when the page opens and when the entitlement changes.</summary>
    public async Task RefreshSmartSearchAvailabilityAsync()
    {
        if (_smartSearch == null)
            return;

        try
        {
            var isAvailable = await _smartSearch.IsAvailableAsync().ConfigureAwait(false);
            await ExecuteUIThread(() => IsSmartSearchAvailable = isAvailable);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not read whether Smart Search is available.");
        }
    }

    /// <summary>
    /// The folders one search covers. A question is about the whole mailbox: it always covers every folder of the
    /// accounts on screen, and the scope and the filters of the other searches do not apply to it.
    /// </summary>
    public static MailSearchScope GetEffectiveSearchScope(MailSearchScope scope, SearchBarReach reach)
        => reach == SearchBarReach.Smart ? MailSearchScope.AllFolders : scope;

    /// <summary>The reach the search on screen was run with, for a search that repeats it.</summary>
    public SearchBarReach CurrentSearchReach => SearchCriteria.ExecutionMode switch
    {
        SearchMode.Smart => SearchBarReach.Smart,
        SearchMode.Online => SearchBarReach.IncludeServer,
        _ => SearchCriteria.Reach == MailSearchReach.IncludeServer ? SearchBarReach.IncludeServer : SearchBarReach.DownloadedOnly,
    };

    [RelayCommand]
    private void OpenSmartSearchSettings()
        => NavigationService.Navigate(WinoPage.SettingsPage, WinoPage.WinoIntelligencePage);

    /// <summary>Asks the question and publishes the card. Returns the mails to list, the most useful first.</summary>
    private async Task<List<MailCopy>> RunSmartSearchAsync(MailListLoadContext context)
    {
        var listing = _smartListing;
        if (!ReferenceEquals(listing.Criteria, context.SearchCriteria))
        {
            await ExecuteUIThread(() =>
            {
                if (!IsCurrentMailLoad(context))
                    return;

                ShowSmartSearchPeople(null);
                ShowSmartSearchCard(SmartSearchCardState.Searching, Translator.SmartSearch_Searching, string.Empty, string.Empty);
            });

            var folders = context.HandlingFolders.OfType<MailItemFolder>().ToList();
            var result = _smartSearch == null
                ? SmartSearchResult.Of(SmartSearchStatus.NotReady)
                : await _smartSearch.AskAsync(new SmartSearchRequest(context.Query, folders, GetSmartSearchChoice(context.SearchCriteria)), context.CancellationToken).ConfigureAwait(false);

            var reasons = new Dictionary<Guid, string>();
            foreach (var mail in result.Mails)
            {
                foreach (var uniqueId in mail.UniqueIds)
                    reasons.TryAdd(uniqueId, mail.Reason);
            }

            listing = new SmartSearchListing(context.SearchCriteria, result, reasons);
            if (!IsCurrentMailLoad(context))
                throw new OperationCanceledException(context.CancellationToken);

            _smartListing = listing;
        }

        await ExecuteUIThread(() =>
        {
            if (!IsCurrentMailLoad(context))
                return;

            // A reload of the same answer keeps the list of people as the user left it.
            if (!ReferenceEquals(_smartPeople, listing.Result.People))
                ShowSmartSearchPeople(listing.Result.People);
            ShowSmartSearchResult(listing.Result);
        });

        return await _mailService.GetMailCopiesByUniqueIdsAsync(listing.Result.Mails.SelectMany(static mail => mail.UniqueIds).ToList()).ConfigureAwait(false);
    }

    /// <summary>The cited mails as they are: no thread around them, no list filter, no virtual folder or pivot over them.</summary>
    private MailListInitializationOptions CreateSmartSearchOptions(MailListLoadContext context, List<MailCopy> mails)
        => new(context.HandlingFolders,
               FilterOptionType.All,
               context.Sorting.Type,
               false,
               null,
               string.Empty,
               new System.Collections.Concurrent.ConcurrentDictionary<Guid, bool>(),
               mails,
               DeduplicateByServerId: true,
               PreservePreFetchedOrder: true);

    private void ShowSmartSearchResult(SmartSearchResult result)
    {
        var missing = result.IsMailMissing ? Translator.SmartSearch_MailMissing : string.Empty;
        switch (result.Status)
        {
            case SmartSearchStatus.Answered:
                ShowSmartSearchCard(SmartSearchCardState.Answered, Translator.SmartSearch_AnswerTitle, result.Answer,
                    missing.Length == 0 ? Translator.SmartSearch_CheckAnswer : $"{Translator.SmartSearch_CheckAnswer} {missing}");
                break;
            case SmartSearchStatus.NotFound:
                ShowSmartSearchCard(SmartSearchCardState.NotFound, Translator.SmartSearch_NotFoundTitle, Translator.SmartSearch_NotFoundMessage, missing);
                break;
            case SmartSearchStatus.TurnedOff:
                ShowSmartSearchCard(SmartSearchCardState.TurnedOff, Translator.SmartSearch_NotAllowedTitle, Translator.SmartSearch_NotAllowedMessage, string.Empty);
                break;
            case SmartSearchStatus.NotReady:
                ShowSmartSearchCard(SmartSearchCardState.NotReady, Translator.SmartSearch_NotReadyTitle, Translator.SmartSearch_NotReadyMessage, string.Empty);
                break;
            default:
                ShowSmartSearchCard(SmartSearchCardState.Failed, Translator.SmartSearch_FailedTitle, WinoAccountApiErrorTranslator.Translate(result.ErrorCode), string.Empty);
                break;
        }
    }

    private void ShowSmartSearchCard(SmartSearchCardState state, string title, string message, string note)
    {
        SmartSearchTitle = title;
        SmartSearchMessage = message ?? string.Empty;
        SmartSearchNote = note;
        SmartSearchState = state;
        NotifyItemFoundState();
    }

    /// <summary>Removes the card and the answer. Runs on the UI thread when another search or folder takes the list.</summary>
    private void ResetSmartSearch()
    {
        if (!IsSmartSearch)
        {
            _smartListing = SmartSearchListing.None;
            _smartPick = null;
        }

        ShowSmartSearchPeople(null);
        if (SmartSearchState != SmartSearchCardState.None)
            ShowSmartSearchCard(SmartSearchCardState.None, string.Empty, string.Empty, string.Empty);
        OnPropertyChanged(nameof(IsSmartSearch));
    }

    private bool IsInSmartListing(MailCopy mail) => _smartListing.Reasons.ContainsKey(mail.UniqueId);
}
