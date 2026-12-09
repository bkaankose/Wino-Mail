using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.MailItem;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Advanced Search in the local search box. While the feature is on, the index answers first and its mails are
/// listed in rank order; the keyword search then adds the mails the index did not return. Any failure of the index
/// leaves the keyword search exactly as it is without the feature.
/// </summary>
public partial class MailListPageViewModel
{
    private static readonly MailFetchPage EmptyMailFetchPage = new(Array.Empty<MailCopy>(), null, false);

    private readonly IAdvancedSearchService _advancedSearch;
    private AdvancedSearchQuery _advancedSearchQuery = AdvancedSearchQuery.Empty;

    // The last query the index parsed, kept for the keyword search of the same text (its operators are applied as
    // filters or dropped from the words).
    private volatile AdvancedSearchQuery _keywordSearchSource = AdvancedSearchQuery.Empty;

    // The mails the index listed for the query on screen. A listed result rarely contains the typed words, so a later
    // change to it (read, flagged, synchronized) must not drop it as a mail that stopped matching the search.
    private volatile AdvancedSearchMatches _advancedSearchMatches = AdvancedSearchMatches.None;

    private sealed record AdvancedSearchMatches(string Query, HashSet<Guid> UniqueIds)
    {
        public static AdvancedSearchMatches None { get; } = new(string.Empty, []);
    }

    /// <summary>What the index understood in the typed query; each chip removes its part of the query.</summary>
    public ObservableCollection<AdvancedSearchChip> AdvancedSearchChips { get; } = [];

    [ObservableProperty]
    public partial bool HasAdvancedSearchChips { get; set; }

    /// <summary>The list shows index results in rank order instead of by date.</summary>
    [ObservableProperty]
    public partial bool IsRankedSearch { get; set; }

    partial void OnIsRankedSearchChanged(bool value) => RefreshMailListOptions();

    /// <summary>The query the index parsed, without the part one chip stands for.</summary>
    public string GetQueryWithoutAdvancedSearchChip(AdvancedSearchChip chip)
        => chip == null ? SearchQuery ?? string.Empty : _advancedSearchQuery.Without(chip);

    /// <summary>The index's mails for the query, best first, or null when the index did not answer.</summary>
    private async Task<List<MailCopy>> RunAdvancedSearchAsync(MailListLoadContext context)
    {
        if (_advancedSearch is not { IsEnabled: true } || string.IsNullOrWhiteSpace(context.Query))
            return null;

        try
        {
            var folderIds = context.HandlingFolders.Select(folder => folder.Id).Distinct().ToList();
            var result = await _advancedSearch
                .SearchAsync(new AdvancedSearchRequest(context.Query, folderIds), context.CancellationToken)
                .ConfigureAwait(false);
            _keywordSearchSource = result.Query ?? AdvancedSearchQuery.Empty;

            if (result.Status != AdvancedSearchResultStatus.Ok)
            {
                _logger.Debug("Advanced Search did not answer ({Status}); the keyword search runs alone.", result.Status);
                return null;
            }

            await ExecuteUIThread(() => PublishAdvancedSearchChips(result.Query, context));

            var uniqueIds = new List<Guid>();
            var seen = new HashSet<Guid>();
            foreach (var hit in result.Hits)
            {
                foreach (var id in hit.UniqueIds)
                {
                    if (seen.Add(id))
                        uniqueIds.Add(id);
                }
            }

            if (IsCurrentMailLoad(context))
                _advancedSearchMatches = new AdvancedSearchMatches(context.Query, seen);

            var mails = await _mailService.GetMailCopiesByUniqueIdsAsync(uniqueIds).ConfigureAwait(false);
            _logger.Debug("Advanced Search returned {HitCount} hits ({MailCount} mails) in {Elapsed} ms.",
                result.Hits.Count, mails.Count, (int)result.Elapsed.TotalMilliseconds);
            return mails;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Advanced Search failed; the keyword search runs alone.");
            return null;
        }
    }

    /// <summary>
    /// Index mails first in rank order, then the keyword page without them. The cursor and the end state come from
    /// the keyword page, so loading more continues the keyword search and skips the mails already listed.
    /// The ranked count is how many index mails the view kept (its filters can drop them all).
    /// </summary>
    private async Task<(MailFetchPage Page, int RankedCount)> FetchRankedSearchPageAsync(MailListLoadContext context, List<MailCopy> rankedMails)
    {
        var rankedOptions = CreateInitializationOptions(
            context,
            string.Empty,
            new ConcurrentDictionary<Guid, bool>(),
            rankedMails,
            deduplicateByServerId: false,
            preservePreFetchedOrder: true);
        var rankedPage = await _mailService
            .FetchMailPageAsync(rankedOptions, cancellationToken: context.CancellationToken)
            .ConfigureAwait(false);

        var listed = new ConcurrentDictionary<Guid, bool>();
        foreach (var mail in rankedPage.Items)
            listed.TryAdd(mail.UniqueId, true);

        var keywordOptions = CreateInitializationOptions(context, context.Query, listed);
        if (SkipsKeywordSearch(context.Query, context.SearchCriteria))
            return (new MailFetchPage(rankedPage.Items, null, false), rankedPage.Items.Count);

        var keywordPage = await _mailService
            .FetchMailPageAsync(keywordOptions, cancellationToken: context.CancellationToken)
            .ConfigureAwait(false);

        var items = rankedPage.Items
            .Concat(keywordPage.Items)
            .DistinctBy(mail => mail.UniqueId)
            .ToList();
        return (new MailFetchPage(items, keywordPage.NextCursor, keywordPage.HasMore), rankedPage.Items.Count);
    }

    /// <summary>
    /// While Advanced Search is on, the keyword search of a query with operators searches its plain words only:
    /// <c>from:</c> becomes the sender filter and <c>has:attachment</c> the attachment filter, unless the search
    /// filters already set them. With the switch off the query is searched as typed.
    /// </summary>
    private MailListInitializationOptions ApplyAdvancedSearchOperators(MailListInitializationOptions options)
    {
        if (GetAdvancedKeywordQuery(options.SearchQuery) is not { } keyword)
            return options;

        return options with
        {
            SearchQuery = keyword.Text,
            Sender = string.IsNullOrWhiteSpace(options.Sender) ? keyword.Sender : options.Sender,
            RequireAttachments = options.RequireAttachments || keyword.RequireAttachments,
        };
    }

    /// <summary>The query holds only operators the keyword search cannot apply and no filter is set: running it would list every mail.</summary>
    private bool SkipsKeywordSearch(string searchQuery, MailSearchCriteria criteria)
        => criteria?.HasFilters != true && GetAdvancedKeywordQuery(searchQuery) is { SkipsKeywordSearch: true };

    private AdvancedSearchKeywordQuery GetAdvancedKeywordQuery(string searchQuery)
    {
        if (_advancedSearch is not { IsEnabled: true } || string.IsNullOrWhiteSpace(searchQuery))
            return null;

        var source = _keywordSearchSource;
        if (source == null || !string.Equals(source.Text, searchQuery, StringComparison.Ordinal))
            return null;

        return source.ToKeywordQuery();
    }

    private void PublishAdvancedSearchChips(AdvancedSearchQuery query, MailListLoadContext context)
    {
        if (!IsCurrentMailLoad(context))
            return;

        _advancedSearchQuery = query ?? AdvancedSearchQuery.Empty;
        AdvancedSearchChips.Clear();
        foreach (var chip in _advancedSearchQuery.Chips)
            AdvancedSearchChips.Add(chip);
        HasAdvancedSearchChips = AdvancedSearchChips.Count > 0;
    }

    /// <summary>
    /// Whether a mail belongs to the Advanced Search results of <paramref name="searchQuery"/>: a mail the index listed,
    /// or one the keyword search of the query's plain words would list. Null when the index did not parse this query,
    /// so the caller matches the typed text as without the feature.
    /// </summary>
    private bool? MatchesAdvancedSearch(MailCopy mail, string searchQuery)
    {
        if (GetAdvancedKeywordQuery(searchQuery) is not { } keyword)
            return null;

        var matches = _advancedSearchMatches;
        if (string.Equals(matches.Query, searchQuery, StringComparison.Ordinal) && matches.UniqueIds.Contains(mail.UniqueId))
            return true;

        if (keyword.SkipsKeywordSearch)
            return false;

        if (keyword.RequireAttachments && !mail.HasAttachments)
            return false;

        if (!string.IsNullOrWhiteSpace(keyword.Sender) && !ContainsText(mail.FromName, keyword.Sender) && !ContainsText(mail.FromAddress, keyword.Sender))
            return false;

        var text = keyword.Text?.Trim();
        return string.IsNullOrEmpty(text)
            || ContainsText(mail.Subject, text)
            || ContainsText(mail.PreviewText, text)
            || ContainsText(mail.FromName, text)
            || ContainsText(mail.FromAddress, text);
    }

    private static bool ContainsText(string value, string text)
        => !string.IsNullOrEmpty(value) && value.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase);

    private void ClearAdvancedSearchChips()
    {
        _advancedSearchMatches = AdvancedSearchMatches.None;
        _advancedSearchQuery = AdvancedSearchQuery.Empty;
        if (AdvancedSearchChips.Count > 0)
            AdvancedSearchChips.Clear();
        HasAdvancedSearchChips = false;
    }
}
