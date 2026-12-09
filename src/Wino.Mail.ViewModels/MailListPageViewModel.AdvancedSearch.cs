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
    private readonly IAdvancedSearchService _advancedSearch;
    private AdvancedSearchQuery _advancedSearchQuery = AdvancedSearchQuery.Empty;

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
    /// </summary>
    private async Task<MailFetchPage> FetchRankedSearchPageAsync(MailListLoadContext context, List<MailCopy> rankedMails)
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
        var keywordPage = await _mailService
            .FetchMailPageAsync(keywordOptions, cancellationToken: context.CancellationToken)
            .ConfigureAwait(false);

        var items = rankedPage.Items
            .Concat(keywordPage.Items)
            .DistinctBy(mail => mail.UniqueId)
            .ToList();
        return new MailFetchPage(items, keywordPage.NextCursor, keywordPage.HasMore);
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

    private void ClearAdvancedSearchChips()
    {
        _advancedSearchQuery = AdvancedSearchQuery.Empty;
        if (AdvancedSearchChips.Count > 0)
            AdvancedSearchChips.Clear();
        HasAdvancedSearchChips = false;
    }
}
