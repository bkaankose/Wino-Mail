#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Settings;

namespace Wino.Mail.ViewModels.CommandPalette;

public sealed partial class CommandPaletteService
{
    private const int EmptyQueryRowLimit = 20;
    private const int MaximumRecent = 3;
    private const int MaximumSuggestedFolders = 3;
    private const int PinnedBonus = 80;

    // The suggestions shown with no text, best first, before any usage is recorded.
    private static readonly string[] DefaultSuggestions =
    [
        "mode:" + WinoApplicationMode.Calendar,
        "action:" + ThemeToggleKey,
        "create:mail",
        "action:" + SyncAllKey,
        "mode:" + WinoApplicationMode.Tasks,
        SettingsSearchIds.Setting(nameof(Core.Domain.Interfaces.IPreferencesService.MailItemDisplayMode)),
        SettingsSearchIds.Page(WinoPage.PersonalizationPage),
        "action:" + NotificationsPauseKey,
        "action:" + CalendarTodayKey,
        SettingsSearchIds.Page(WinoPage.ManageAccountsPage),
        "create:event",
        SettingsSearchIds.Page(WinoPage.KeyboardShortcutsPage),
        SettingsSearchIds.Setting(nameof(Core.Domain.Interfaces.IPreferencesService.IsThreadingEnabled)),
        "action:" + AppLockKey,
        SettingsSearchIds.Page(WinoPage.NotificationSettingsPage),
        "mode:" + WinoApplicationMode.Contacts,
        "create:task"
    ];

    private sealed record Scored(CommandPaletteEntry Entry, double Score);

    private sealed class RowGroup(string title, CommandPaletteAccount? account = null, bool isMixed = false)
    {
        public string Title { get; } = title;
        public CommandPaletteAccount? Account { get; } = account;
        public bool IsMixed { get; } = isMixed;
        public bool StartsSuggested { get; set; }
        public List<CommandPaletteEntry> Entries { get; } = [];
    }

    public Task<List<CommandPaletteRowViewModel>> QueryAsync(string text, CancellationToken cancellationToken = default)
    {
        var index = _index;
        var usage = _usage;
        var (scope, query) = SplitScope(text ?? string.Empty);
        var hasText = !string.IsNullOrWhiteSpace(query);

        var groups = hasText
            ? BuildSearchGroups(index, usage, scope, query, cancellationToken)
            : BuildEmptyGroups(index, usage, scope);

        return Task.FromResult(ToRows(groups, usage, hasText));
    }

    /// <summary>Splits a leading &gt;, @ or # from the text.</summary>
    internal static (char? Scope, string Query) SplitScope(string text)
    {
        if (text.Length > 0 && text[0] is '>' or '@' or '#')
            return (text[0], text[1..].TrimStart());

        return (null, text);
    }

    private static bool InScope(CommandPaletteEntry entry, char? scope) => scope switch
    {
        '>' => entry.Kind is CommandPaletteItemKind.Action or CommandPaletteItemKind.Create or CommandPaletteItemKind.Mode or CommandPaletteItemKind.Setting,
        '@' => entry.Kind == CommandPaletteItemKind.Folder,
        '#' => entry.IsSettingsEntry,
        _ => true
    };

    private List<RowGroup> BuildEmptyGroups(CommandPaletteIndex index, Dictionary<string, CommandPaletteUsage> usage, char? scope)
    {
        var groups = new List<RowGroup>();

        if (scope is not null)
        {
            var limit = scope == '@' ? 60 : 40;
            var pool = index.Entries.Where(entry => InScope(entry, scope)).Take(limit).Select(entry => new Scored(entry, 0));
            groups.AddRange(GroupInOrder(pool));
            return groups;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);

        var pinned = usage.Values
            .Where(item => item.IsPinned)
            .OrderBy(item => item.PinOrder)
            .Select(item => index.ById.GetValueOrDefault(item.CommandId))
            .OfType<CommandPaletteEntry>()
            .Take(Core.Domain.Interfaces.ICommandPaletteUsageService.MaximumPins)
            .ToList();

        if (pinned.Count > 0)
        {
            var group = new RowGroup(Translator.CommandPalette_GroupPinned, isMixed: true);
            group.Entries.AddRange(pinned);
            groups.Add(group);
            seen.UnionWith(pinned.Select(entry => entry.Id));
        }

        var recent = usage.Values
            .Where(item => item.LastUsedUtc is not null && !seen.Contains(item.CommandId) && index.ById.ContainsKey(item.CommandId))
            .OrderByDescending(item => item.LastUsedUtc)
            .Take(MaximumRecent)
            .Select(item => index.ById[item.CommandId])
            .ToList();

        if (recent.Count > 0)
        {
            var group = new RowGroup(Translator.CommandPalette_GroupRecent, isMixed: true);
            group.Entries.AddRange(recent);
            groups.Add(group);
            seen.UnionWith(recent.Select(entry => entry.Id));
        }

        var room = EmptyQueryRowLimit - pinned.Count - recent.Count;
        var suggested = new List<RowGroup>();

        foreach (var account in index.Accounts)
        {
            if (room <= 0)
                break;

            var folders = account.Folders
                .Where(folder => !seen.Contains(folder.Id))
                .Select(folder => new Scored(folder, UsageBoost(usage, folder.Id)
                    + (folder.SpecialFolderType == SpecialFolderType.Inbox ? 60 : 0)
                    + (folder.IsSticky ? 25 : 0)
                    + (folder.UnreadCount > 0 ? 10 : 0)))
                .Where(item => item.Score > 0)
                .OrderByDescending(item => item.Score)
                .ThenBy(item => item.Entry.FolderOrder)
                .Take(Math.Min(MaximumSuggestedFolders, room))
                .OrderBy(item => item.Entry.FolderOrder)
                .ToList();

            if (folders.Count == 0)
                continue;

            room -= folders.Count;
            var group = new RowGroup(account.Name, account);
            group.Entries.AddRange(folders.Select(item => item.Entry));
            suggested.Add(group);
        }

        var rest = index.Entries
            .Where(entry => entry.Kind != CommandPaletteItemKind.Folder && !seen.Contains(entry.Id))
            .Select(entry =>
            {
                var position = Array.IndexOf(DefaultSuggestions, entry.Id);
                return new Scored(entry, UsageBoost(usage, entry.Id) + (position >= 0 ? 40 - position : 0));
            })
            .Where(item => item.Score > 0)
            .OrderByDescending(item => item.Score)
            .Take(Math.Max(0, room))
            .Select(item => item.Entry)
            .ToList();

        foreach (var kind in new[] { CommandPaletteGroup.GoTo, CommandPaletteGroup.QuickActions, CommandPaletteGroup.Create, CommandPaletteGroup.Settings })
        {
            var group = new RowGroup(GroupTitle(kind));
            group.Entries.AddRange(rest.Where(entry => entry.Group == kind));
            if (group.Entries.Count > 0)
                suggested.Add(group);
        }

        if (suggested.Count > 0)
        {
            suggested[0].StartsSuggested = true;
            groups.AddRange(suggested);
        }

        return groups;
    }

    private List<RowGroup> BuildSearchGroups(CommandPaletteIndex index, Dictionary<string, CommandPaletteUsage> usage, char? scope, string query, CancellationToken cancellationToken)
    {
        var normalizedQuery = Normalize(query).Trim();
        var terms = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var scored = new List<Scored>();

        foreach (var entry in index.Entries)
        {
            if (!InScope(entry, scope))
                continue;

            if (Score(entry, normalizedQuery, terms) is not { } score)
                continue;

            var pinned = usage.TryGetValue(entry.Id, out var row) && row.IsPinned;
            scored.Add(new Scored(entry, score + UsageBoost(usage, entry.Id) + (pinned ? PinnedBonus : 0)));
        }

        cancellationToken.ThrowIfCancellationRequested();

        if ((scope is null || scope == '>') && CommandPaletteDateParser.Parse(normalizedQuery, DateTime.Today) is { } date)
        {
            scored.Add(new Scored(new CommandPaletteEntry
            {
                Id = "date:" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Kind = CommandPaletteItemKind.Date,
                Group = CommandPaletteGroup.Calendar,
                Title = string.Format(Translator.CommandPalette_OpenDate, date.ToString("D", CultureInfo.CurrentCulture)),
                Subtitle = Translator.CommandPalette_GroupCalendar,
                Glyph = WinoIconGlyph.Calendar,
                Date = date
            }, 900));
        }

        var groups = GroupInOrder(scored.OrderByDescending(item => item.Score));

        var trimmed = query.Trim();
        if (scope is null && trimmed.Length >= 3 && index.IsAssistantUsable)
        {
            var assistant = new RowGroup(Translator.CommandPalette_GroupAssistant);
            assistant.Entries.Add(new CommandPaletteEntry
            {
                Id = "assistant",
                Kind = CommandPaletteItemKind.Assistant,
                Group = CommandPaletteGroup.Assistant,
                Title = string.Format(Translator.CommandPalette_AskAssistant, trimmed),
                Glyph = WinoIconGlyph.Sparkle,
                AssistantText = trimmed
            });
            groups.Add(assistant);
        }

        return groups;
    }

    /// <summary>Groups in the order their best entry appears; folders keep their account's group, sorted by score then pane order.</summary>
    private static List<RowGroup> GroupInOrder(IEnumerable<Scored> ordered)
    {
        var groups = new List<RowGroup>();
        var byKey = new Dictionary<string, (RowGroup Group, List<Scored> Items)>(StringComparer.Ordinal);

        foreach (var item in ordered)
        {
            var account = item.Entry.Kind == CommandPaletteItemKind.Folder ? item.Entry.Account : null;
            var key = account is not null ? "account:" + account.Id : "group:" + item.Entry.Group;

            if (!byKey.TryGetValue(key, out var bucket))
            {
                bucket = (account is not null ? new RowGroup(account.Name, account) : new RowGroup(GroupTitle(item.Entry.Group)), []);
                byKey[key] = bucket;
                groups.Add(bucket.Group);
            }

            bucket.Items.Add(item);
        }

        foreach (var (group, items) in byKey.Values)
        {
            var sorted = group.Account is not null
                ? items.OrderByDescending(item => item.Score).ThenBy(item => item.Entry.FolderOrder)
                : (IEnumerable<Scored>)items;
            group.Entries.AddRange(sorted.Select(item => item.Entry));
        }

        return groups;
    }

    private static string GroupTitle(CommandPaletteGroup group) => group switch
    {
        CommandPaletteGroup.GoTo => Translator.CommandPalette_GroupGoTo,
        CommandPaletteGroup.QuickActions => Translator.CommandPalette_GroupQuickActions,
        CommandPaletteGroup.Create => Translator.CommandPalette_GroupCreate,
        CommandPaletteGroup.Settings => Translator.CommandPalette_GroupSettings,
        CommandPaletteGroup.Calendar => Translator.CommandPalette_GroupCalendar,
        CommandPaletteGroup.Assistant => Translator.CommandPalette_GroupAssistant,
        _ => string.Empty
    };

    private List<CommandPaletteRowViewModel> ToRows(List<RowGroup> groups, Dictionary<string, CommandPaletteUsage> usage, bool hasText)
    {
        var rows = new List<CommandPaletteRowViewModel>();

        foreach (var group in groups)
        {
            if (group.Entries.Count == 0)
                continue;

            if (group.StartsSuggested)
                rows.Add(CommandPaletteRowViewModel.Section(Translator.CommandPalette_SectionSuggested));

            rows.Add(CommandPaletteRowViewModel.Header(group.Title, group.Account?.Icon, group.Account?.Address ?? string.Empty));

            foreach (var entry in group.Entries)
            {
                var isFolder = entry.Kind == CommandPaletteItemKind.Folder;
                var subtitle = isFolder
                    ? (group.IsMixed ? entry.Account?.Name ?? string.Empty : string.Empty)
                    : (entry.ShowsSubtitleOnlyWhenSearching && !hasText ? string.Empty : entry.Subtitle);

                var row = new CommandPaletteRowViewModel(
                    entry,
                    subtitle,
                    isFolder && group.IsMixed ? entry.Account?.Icon : null,
                    usage.TryGetValue(entry.Id, out var item) && item.IsPinned);

                ApplyCurrentState(row);
                rows.Add(row);
            }
        }

        return rows;
    }

    private static double UsageBoost(Dictionary<string, CommandPaletteUsage> usage, string id)
    {
        if (!usage.TryGetValue(id, out var item) || item.UseCount <= 0 || item.LastUsedUtc is not { } lastUsed)
            return 0;

        var ageDays = (DateTime.UtcNow - lastUsed).TotalDays;
        var factor = ageDays < 3 ? 1 : ageDays < 14 ? 0.7 : 0.4;
        return Math.Min(140, 40 * Math.Log2(1 + item.UseCount)) * factor;
    }

    private static double? Score(CommandPaletteEntry entry, string query, string[] terms)
    {
        if (entry.Kind == CommandPaletteItemKind.Folder && entry.Account is { } account)
        {
            var accountWords = Normalize(account.Name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Append(Normalize(account.Address)).ToArray();
            var accountTerms = terms.Where(term => accountWords.Any(word => word.StartsWith(term, StringComparison.Ordinal))).ToList();
            var rest = terms.Where(term => !accountTerms.Contains(term)).ToList();

            if (accountTerms.Count > 0 && rest.Count == 0)
            {
                // The account's special and pinned folders first, each block in pane order.
                var rank = (entry.SpecialFolderType != SpecialFolderType.Other || entry.IsSticky ? 0 : 1000) + entry.FolderOrder;
                return 600 - rank * 0.5;
            }

            if (rest.Count == 0)
                return null;

            return Fuzzy(entry.Title, string.Join(' ', rest)) is { } folderScore
                ? folderScore + (accountTerms.Count > 0 ? 300 : 0)
                : null;
        }

        if (Fuzzy(entry.Title, query) is { } titleScore)
            return titleScore;

        return Words(string.Join(' ', entry.Title, entry.Subtitle, entry.Keywords), terms);
    }

    /// <summary>A substring of the title scores by where it starts; otherwise, from three letters, the letters in order with gaps.</summary>
    internal static double? Fuzzy(string text, string query)
    {
        var t = Normalize(text);
        var q = Normalize(query);
        if (q.Length == 0)
            return 0;

        var at = t.IndexOf(q, StringComparison.Ordinal);
        if (at >= 0)
            return (at == 0 ? 520 : t[at - 1] == ' ' ? 440 : 360) - Math.Min(60, t.Length - q.Length);

        if (q.Length < 3)
            return null;

        int matched = 0, gaps = 0, last = -1;
        for (var k = 0; k < t.Length && matched < q.Length; k++)
        {
            if (t[k] != q[matched])
                continue;

            if (last >= 0 && k - last > 1)
                gaps++;

            last = k;
            matched++;
        }

        if (matched < q.Length)
            return null;

        return Math.Max(60, 260 - gaps * 40 - (t.Length - q.Length));
    }

    private static double? Words(string text, string[] terms)
    {
        if (terms.Length == 0)
            return null;

        var t = Normalize(text);
        double score = 0;
        foreach (var term in terms)
        {
            var at = t.IndexOf(term, StringComparison.Ordinal);
            if (at < 0)
                return null;

            score += at == 0 || t[at - 1] == ' ' ? 90 : 50;
        }

        return score;
    }

    /// <summary>Lower case without accents; separators become spaces so keyword lists match word by word.</summary>
    internal static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var decomposed = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category == UnicodeCategory.NonSpacingMark)
                continue;

            builder.Append(character is ';' or ',' or '›' or '\t' or '\n' ? ' ' : character);
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
