#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.MimeBackfill;
using Wino.Core.Domain.Models.SmartSearch;
using Wino.Mail.Api.Contracts.Ai;
using Wino.Mail.Api.Contracts.Common;
using Wino.Services.Assistant;
using Wino.Services.Interfaces;

namespace Wino.Services.SmartSearch;

/// <summary>
/// The two steps of Smart Search around the local index. The search service and the download service exist only on the
/// apps with full-content search, so both are optional; without them the Smart pill does not show.
/// </summary>
public sealed partial class SmartSearchService(
    IWinoIntelligenceCoordinator intelligence,
    IWinoAccountProfileService profile,
    IMimeFileService mimeFiles,
    IMailService mails,
    ITranslationService translation,
    IPlatformCapabilities capabilities,
    IAdvancedSearchService? search = null,
    IMimeBackfillService? backfill = null,
    IMainDatabaseMailReader? mainDatabase = null,
    IAccountService? accounts = null,
    IAgentRuntimeHost? memory = null) : ISmartSearchService
{
    private const int MaxHits = 50;
    private const int MailsWithTwoParts = 6;
    private const int LanguageSample = 80;
    private const int MaxLanguages = 4;
    private const int FileReaders = 4;

    private static readonly ILogger Logger = Log.ForContext<SmartSearchService>();

    private readonly ConcurrentDictionary<Guid, IReadOnlyDictionary<string, int>> _languages = new();

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        if (search is null || !capabilities.LocalSearch)
            return false;

        try
        {
            return await intelligence.HasIntelligenceAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.Warning(ex, "Could not read whether Smart Search is available.");
            return false;
        }
    }

    public async Task<SmartSearchResult> AskAsync(SmartSearchRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await AnswerAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Smart Search failed.");
            return SmartSearchResult.Of(SmartSearchStatus.Failed, errorCode: ApiErrorCodes.AiProviderUnavailable);
        }
    }

    private async Task<SmartSearchResult> AnswerAsync(SmartSearchRequest request, CancellationToken cancellationToken)
    {
        if (search is null)
            return SmartSearchResult.Of(SmartSearchStatus.NotReady);

        var folders = await SearchableFoldersAsync(request.Folders, cancellationToken).ConfigureAwait(false);
        if (folders.Count == 0)
            return SmartSearchResult.Of(SmartSearchStatus.TurnedOff);

        var accountIds = folders.Select(static folder => folder.MailAccountId).Distinct().ToList();
        var isMailMissing = await IsMailMissingAsync(accountIds, cancellationToken).ConfigureAwait(false);
        var question = Cut(request.Question.Trim(), SmartSearchAnswerRequest.MaxQuestionCharacters);
        var today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // A person picked on the answer card repeats the question that was just planned.
        var plan = request.People is not null && _lastPlan is { } last && last.Question == question && last.Today == today ? last.Plan : null;
        if (plan is null)
        {
            var planned = await profile
                .PlanSmartSearchAsync(new SmartSearchPlanRequest(question, today, await LanguagesAsync(accountIds, cancellationToken).ConfigureAwait(false)), cancellationToken)
                .ConfigureAwait(false);
            if (!planned.IsSuccess || planned.Result is null)
                return Failure(planned.ErrorCode, isMailMissing, cancellationToken);

            plan = planned.Result;
            _lastPlan = new PlannedQuestion(question, today, plan);
        }

        var folderIds = folders.Select(static folder => folder.Id).ToList();
        var after = Day(plan.After);
        var before = Day(plan.Before);
        var sender = await FindSenderAsync(plan, folderIds, after, before, request.People, cancellationToken).ConfigureAwait(false);
        var allWords = plan.Words
            .Append(plan.From)
            .SelectMany(static word => (word ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var words = sender is null ? allWords : WithoutName(allWords, plan.From);
        var found = await search
            .SearchWordsAsync(new AdvancedSearchWordsRequest(words, folderIds, after, before, MaxHits, sender?.Addresses), cancellationToken)
            .ConfigureAwait(false);

        // A date the model read into the question must not hide everything.
        if (found.Status == AdvancedSearchResultStatus.Ok && found.Hits.Count < (sender is null ? 3 : 1) && (after ?? before) is not null)
        {
            found = await search
                .SearchWordsAsync(new AdvancedSearchWordsRequest(words, folderIds, MaxResults: MaxHits, Senders: sender?.Addresses), cancellationToken)
                .ConfigureAwait(false);
        }

        if (found.Status == AdvancedSearchResultStatus.Unavailable)
            return SmartSearchResult.Of(SmartSearchStatus.NotReady, isMailMissing);
        if (found.Status != AdvancedSearchResultStatus.Ok)
            return SmartSearchResult.Of(SmartSearchStatus.Failed, isMailMissing, ApiErrorCodes.AiProviderUnavailable);

        var candidates = await ReadMailsAsync(found.Hits, words, cancellationToken).ConfigureAwait(false);
        // Without a pick there is nothing to ask when no mail answers; with one, the user can take another person.
        var chosenPeople = sender?.People is { Choice: not null } chosen ? chosen : null;
        if (candidates.Count == 0)
            return SmartSearchResult.Of(SmartSearchStatus.NotFound, isMailMissing) with { People = chosenPeople };

        var answered = await profile
            .AnswerSmartSearchAsync(new SmartSearchAnswerRequest(question, today, candidates.Select(static item => item.Mail).ToList()), cancellationToken)
            .ConfigureAwait(false);
        if (!answered.IsSuccess || answered.Result is not { } answer)
            return Failure(answered.ErrorCode, isMailMissing, cancellationToken);

        var results = answer.Mails
            .Where(mail => mail.Index >= 0 && mail.Index < candidates.Count)
            .DistinctBy(static mail => mail.Index)
            .Select(mail => new SmartSearchMailResult(candidates[mail.Index].Hit.UniqueIds, mail.Reason))
            .ToList();
        Logger.Information("Smart Search read {Read} of {Found} mails and listed {Listed}.", candidates.Count, found.Hits.Count, results.Count);
        return answer.Found && results.Count > 0
            ? new SmartSearchResult(SmartSearchStatus.Answered, answer.Answer, results, isMailMissing) { People = sender?.People }
            : SmartSearchResult.Of(SmartSearchStatus.NotFound, isMailMissing) with { People = chosenPeople };
    }

    /// <summary>The user asks, as with a summary, so AI provider access is enough: an account needs no smart labels set up.</summary>
    private async Task<IReadOnlyList<MailItemFolder>> SearchableFoldersAsync(IReadOnlyList<MailItemFolder> folders, CancellationToken cancellationToken)
    {
        var allowed = new HashSet<Guid>();
        foreach (var accountId in folders.Select(static folder => folder.MailAccountId).Distinct())
        {
            if (await intelligence.IsOnForAccountAsync(accountId, true, cancellationToken).ConfigureAwait(false))
                allowed.Add(accountId);
        }

        return folders
            .Where(folder => allowed.Contains(folder.MailAccountId) &&
                             folder.SpecialFolderType is not (SpecialFolderType.Draft or SpecialFolderType.Deleted or SpecialFolderType.Junk))
            .ToList();
    }

    private async Task<bool> IsMailMissingAsync(IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken)
    {
        if (backfill is null)
            return false;

        var statuses = await backfill.GetAccountStatusesAsync(cancellationToken).ConfigureAwait(false);
        return statuses.Any(status => accountIds.Contains(status.AccountId) &&
                                      status.State is AccountDownloadState.WaitingForSynchronization or AccountDownloadState.Downloading or AccountDownloadState.Paused);
    }

    private sealed record Candidate(AdvancedSearchHit Hit, SmartSearchMail Mail);

    private async Task<IReadOnlyList<Candidate>> ReadMailsAsync(IReadOnlyList<AdvancedSearchHit> hits, IReadOnlyList<string> words, CancellationToken cancellationToken)
    {
        var copies = (await mails.GetMailCopiesByUniqueIdsAsync(hits.Select(static hit => hit.UniqueIds[0]).ToList()).ConfigureAwait(false))
            .ToDictionary(static mail => mail.UniqueId);
        var read = new Candidate?[hits.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, hits.Count),
            new ParallelOptions { MaxDegreeOfParallelism = FileReaders, CancellationToken = cancellationToken },
            async (index, token) =>
            {
                var hit = hits[index];
                if (!copies.TryGetValue(hit.UniqueIds[0], out var copy) || copy.IsDraft)
                    return;

                try
                {
                    var file = await mimeFiles.GetMimeMessageInformationAsync(hit.FileId, hit.AccountId, token).ConfigureAwait(false);
                    if (file?.MimeMessage is { } message &&
                        SmartSearchText.Create(message, words, index < MailsWithTwoParts ? 2 : 1, copy.CreationDate) is { } mail)
                    {
                        read[index] = new Candidate(hit, mail);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The user may have deleted the downloaded file on the Storage page; the entry in the index stays.
                    Logger.Debug(ex, "Smart Search could not read a downloaded mail.");
                }
            }).ConfigureAwait(false);

        var result = new List<Candidate>(SmartSearchAnswerRequest.MaxMails);
        var characters = 0;
        foreach (var candidate in read)
        {
            if (candidate is null)
                continue;

            var mail = candidate.Mail;
            characters += mail.Subject.Length + mail.From.Length + mail.To.Length + (mail.Attachments?.Length ?? 0) + mail.Text.Length;
            if (result.Count == SmartSearchAnswerRequest.MaxMails || characters > SmartSearchAnswerRequest.MaxTotalCharacters)
                break;

            result.Add(candidate);
        }

        return result;
    }

    /// <summary>
    /// The languages the search words are wanted in: the app language and the languages that a sample of the accounts'
    /// newest mails declares. English is always one of them.
    /// </summary>
    private async Task<IReadOnlyList<string>> LanguagesAsync(IReadOnlyList<Guid> accountIds, CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var accountId in accountIds)
        {
            if (!_languages.TryGetValue(accountId, out var known))
            {
                known = await CountLanguagesAsync(accountId, cancellationToken).ConfigureAwait(false);
                if (known.Count > 0)
                    _languages[accountId] = known;
            }

            foreach (var (language, count) in known)
                counts[language] = counts.GetValueOrDefault(language) + count;
        }

        var appLanguage = translation.CurrentLanguageModel?.Code?.Split('_', '-')[0].ToLowerInvariant();
        return new[] { appLanguage, "en" }
            .Concat(counts.Where(static item => item.Value > 1).OrderByDescending(static item => item.Value).Select(static item => item.Key))
            .OfType<string>()
            .Where(static language => language.Length == 2)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxLanguages)
            .ToList();
    }

    private async Task<IReadOnlyDictionary<string, int>> CountLanguagesAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var counts = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        if (mainDatabase is null)
            return counts;

        var files = await Task.Run(() => mainDatabase.ListMailFiles().Where(file => file.AccountId == accountId).Select(static file => file.FileId).ToList(), cancellationToken).ConfigureAwait(false);
        var step = Math.Max(1, Math.Min(files.Count, 2_000) / LanguageSample);
        await Parallel.ForEachAsync(
            files.Where((_, index) => index % step == 0).Take(LanguageSample),
            new ParallelOptions { MaxDegreeOfParallelism = FileReaders, CancellationToken = cancellationToken },
            async (fileId, token) =>
            {
                try
                {
                    if (!await mimeFiles.IsMimeExistAsync(accountId, fileId).ConfigureAwait(false))
                        return;

                    var file = await mimeFiles.GetMimeMessageInformationAsync(fileId, accountId, token).ConfigureAwait(false);
                    if (file?.MimeMessage is { } message && SmartSearchText.DeclaredLanguage(message) is { } language)
                        counts.AddOrUpdate(language, 1, static (_, count) => count + 1);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Logger.Debug(ex, "Smart Search could not read the language of a downloaded mail.");
                }
            }).ConfigureAwait(false);
        return counts;
    }

    private static SmartSearchResult Failure(string? errorCode, bool isMailMissing, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return SmartSearchResult.Of(SmartSearchStatus.Failed, isMailMissing, errorCode);
    }

    private static DateOnly? Day(string? value)
        => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static string Cut(string text, int max)
        => text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];
}
