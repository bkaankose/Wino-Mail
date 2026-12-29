#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wino.Agent.Runtime.Brain;
using Wino.Agent.Runtime.Plan;
using Wino.Agent.Runtime.Resolve;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.SmartSearch;
using Wino.Mail.Api.Contracts.Ai;

namespace Wino.Services.SmartSearch;

/// <summary>
/// Whom a question means ("What did Anna tell me?", "What did my dad write?"): what the user said before, from the memory
/// shared with Wino Assistant, and else the senders with that name in the searched mail. All of it stays on the device.
/// </summary>
public sealed partial class SmartSearchService
{
    private const int MaxPeople = 6;

    private volatile PlannedQuestion? _lastPlan;

    private sealed record PlannedQuestion(string Question, string Today, SmartSearchPlanDto Plan);

    /// <param name="People">Set when the name can mean several people.</param>
    private sealed record QuestionSender(IReadOnlyList<string> Addresses, SmartSearchPeople? People);

    public async Task RememberPersonAsync(string name, SmartSearchPerson person, CancellationToken cancellationToken = default)
    {
        var key = TextMatch.Key(name);
        if (memory is null || key.Length == 0 || person.Addresses.Count == 0)
            return;

        try
        {
            await memory.EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            var subject = BrainSubject.Words(key, ItemKind.Contact);
            subject.Name = person.Name;
            var value = ItemRef.Contact(person.Addresses[0]).Key;
            var subjectKey = subject.Key;
            await memory.Brain
                .ForgetWhereAsync(entry => entry.Kind == BrainEntryKind.Pick && entry.Subject.Key == subjectKey && !string.Equals(entry.Value, value, StringComparison.OrdinalIgnoreCase), cancellationToken)
                .ConfigureAwait(false);
            await memory.Brain.RememberAsync(BrainEntryKind.Pick, subject, value, BrainSource.Pick, name, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.Warning(ex, "Could not remember the picked person.");
        }
    }

    /// <summary>Null when the question names no person, or nobody the device knows: the name is then a search word like the others.</summary>
    private async Task<QuestionSender?> FindSenderAsync(
        SmartSearchPlanDto plan,
        IReadOnlyList<Guid> folderIds,
        DateOnly? after,
        DateOnly? before,
        SmartSearchPeopleChoice? choice,
        CancellationToken cancellationToken)
    {
        var name = plan.From?.Trim() ?? string.Empty;
        if (!plan.FromPerson || name.Length == 0)
            return null;

        var known = choice is null ? await RecallAsync(name, plan.FromRelation, cancellationToken).ConfigureAwait(false) : choice.Person;
        if (!string.IsNullOrWhiteSpace(plan.FromRelation) && choice is null)
            return known is null ? null : new QuestionSender(known.Addresses, null);

        var people = await PeopleNamedAsync(name, folderIds, after, before, cancellationToken).ConfigureAwait(false);
        if (known is not null)
        {
            var listed = people.FirstOrDefault(person => person.Addresses.Any(address => known.Addresses.Contains(address, StringComparer.OrdinalIgnoreCase)));
            var person = listed ?? known;
            var options = listed is null ? [person, .. people.Take(MaxPeople - 1)] : people;
            return new QuestionSender(person.Addresses, options.Count > 1 ? new SmartSearchPeople(name, options, new SmartSearchPeopleChoice(person)) : null);
        }

        if (people.Count == 0)
            return null;

        return new QuestionSender(
            people.SelectMany(static person => person.Addresses).ToList(),
            people.Count > 1 ? new SmartSearchPeople(name, people, choice) : null);
    }

    private async Task<IReadOnlyList<SmartSearchPerson>> PeopleNamedAsync(string name, IReadOnlyList<Guid> folderIds, DateOnly? after, DateOnly? before, CancellationToken cancellationToken)
    {
        var senders = await search!.FindSendersAsync(new AdvancedSearchSendersRequest(name, folderIds, after, before), cancellationToken).ConfigureAwait(false);
        if (senders.Count == 0 && (after ?? before) is not null)
            senders = await search.FindSendersAsync(new AdvancedSearchSendersRequest(name, folderIds), cancellationToken).ConfigureAwait(false);

        var own = accounts is null
            ? []
            : (await accounts.GetAccountsAsync().ConfigureAwait(false)).Select(static account => account.Address).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

        // One person can write from several addresses under one full name; a first name alone does not tell people apart.
        return senders
            .Where(sender => sender.Address.Length > 0 && !own.Contains(sender.Address))
            .GroupBy(static sender => TextMatch.Words(sender.Name) is { Length: > 1 } words ? string.Join(' ', words.Order(StringComparer.Ordinal)) : sender.Address, StringComparer.Ordinal)
            .OrderByDescending(static group => group.Sum(static sender => sender.MailCount))
            .Take(MaxPeople)
            .Select(static group =>
            {
                var addresses = group.OrderByDescending(static sender => sender.MailCount).ToList();
                return new SmartSearchPerson(addresses[0].Name.Length > 0 ? addresses[0].Name : addresses[0].Address, addresses.Select(static sender => sender.Address).ToList());
            })
            .ToList();
    }

    /// <summary>What the user said before about the name or the relation, or null.</summary>
    private async Task<SmartSearchPerson?> RecallAsync(string name, string? relation, CancellationToken cancellationToken)
    {
        if (memory is null)
            return null;

        try
        {
            await memory.EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.Warning(ex, "Smart Search could not read what Wino remembers.");
            return null;
        }

        var brain = memory.Brain;
        var key = TextMatch.Key(name);
        bool Names(BrainEntry entry, string? concept)
            => TextMatch.Same(concept, relation) || TextMatch.Key(concept) == key || entry.SaidAs.Any(said => TextMatch.Key(said) == key);

        if (!string.IsNullOrWhiteSpace(relation) &&
            brain.Find(BrainEntryKind.Group).FirstOrDefault(entry => Names(entry, entry.Subject.Text)) is { } group)
        {
            var members = group.Members.Select(ItemRef.Parse).OfType<ItemRef>().Select(static member => member.Id).ToList();
            if (members.Count > 0)
                return new SmartSearchPerson(name, members);
        }

        var stated = brain.Find(BrainEntryKind.PersonRelation).Concat(brain.Find(BrainEntryKind.PersonAlias))
            .Where(entry => entry.Subject.Address is not null && Names(entry, entry.Value))
            .Select(static entry => entry.Subject)
            .ToList();
        if (stated.Count > 0)
            return new SmartSearchPerson(stated[0].Name ?? stated[0].Address!, stated.Select(static subject => subject.Address!).Distinct(StringComparer.OrdinalIgnoreCase).ToList());

        return brain.FindPick(key, ItemKind.Contact) is { } pick && ItemRef.Parse(pick.Value) is { Kind: ItemKind.Contact } picked
            ? new SmartSearchPerson(pick.Subject.Name ?? picked.Id, [picked.Id])
            : null;
    }

    private static List<string> WithoutName(IReadOnlyList<string> words, string? name)
    {
        var nameWords = TextMatch.Words(name).ToHashSet(StringComparer.Ordinal);
        return words.Where(word => !nameWords.Contains(TextMatch.Fold(word))).ToList();
    }
}
