#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using EmailValidation;
using MimeKit;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Models.Contacts;

namespace Wino.Mail.ViewModels;

/// <summary>
/// The composer's recipient rules shared by the Mac, iPhone/iPad and Android recipient fields (Windows TokenItemAdding,
/// ResolveRecipientSuggestionsAsync and AddListMembers): what typed text counts as an address, when it is complete
/// enough to keep when the field loses focus, which suggestions to offer, and which addresses a picked suggestion adds.
/// </summary>
public static class ComposeRecipientRules
{
    /// <summary>Suggestions start at this many typed characters.</summary>
    public const int MinimumSuggestionQueryLength = 2;

    /// <summary>The pause after typing before suggestions are searched.</summary>
    public static TimeSpan SuggestionDelay { get; } = TimeSpan.FromMilliseconds(120);

    /// <summary>
    /// Parses typed text ("address" or "Name &lt;address&gt;") into an address with an optional display name. Text
    /// without an <c>@</c> is not an address.
    /// </summary>
    public static bool TryParseTyped(string? text, out string address, out string? name)
    {
        address = string.Empty;
        name = null;
        var typed = text?.Trim();
        if (string.IsNullOrEmpty(typed) || !MailboxAddress.TryParse(typed, out var mailbox) || mailbox.Address?.Contains('@') != true)
            return false;
        address = mailbox.Address;
        name = string.IsNullOrWhiteSpace(mailbox.Name) ? null : mailbox.Name;
        return true;
    }

    /// <summary>
    /// A complete address (an <c>@</c> and a dot): kept as a recipient when the field loses focus or before saving, and
    /// taken as typed even while suggestions show.
    /// </summary>
    public static bool IsCompleteAddress(string? text)
        => TryParseTyped(text, out var address, out _) && address.Contains('.');

    /// <summary>
    /// Splits typed or pasted recipient text into entries. Commas, semicolons, line breaks and tabs separate entries,
    /// so a column or a block of cells copied from a spreadsheet becomes one entry per cell; separators inside quotes
    /// or angle brackets ("Doe, Ann" &lt;ann@x.com&gt;) do not. A row of two cells where one is an address and the
    /// other has no <c>@</c> is read as a name and its address. Empty entries are dropped.
    /// </summary>
    public static List<RecipientEntry> ParseList(string? text)
    {
        var entries = new List<RecipientEntry>();
        if (string.IsNullOrWhiteSpace(text))
            return entries;

        foreach (var row in Split(text, static c => c is '\r' or '\n'))
        {
            var cells = Split(row, static c => c == '\t');
            if (cells.Count == 2 && TryPairNameAndAddress(cells[0], cells[1], out var paired))
            {
                entries.Add(paired);
                continue;
            }

            foreach (var cell in cells)
            {
                foreach (var part in Split(cell, static c => c is ',' or ';'))
                    entries.Add(ParseEntry(part));
            }
        }

        return entries;
    }

    /// <summary>True when <paramref name="text"/> holds more than one recipient entry, as a pasted list does.</summary>
    public static bool IsList(string? text)
        => !string.IsNullOrEmpty(text) && text.IndexOfAny(ListSeparators) >= 0 && ParseList(text).Count > 1;

    private static readonly char[] ListSeparators = [',', ';', '\r', '\n', '\t'];

    private static RecipientEntry ParseEntry(string text)
    {
        var candidate = text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? text[7..] : text;
        if (MailboxAddress.TryParse(candidate, out var mailbox) && !string.IsNullOrEmpty(mailbox.Address) && EmailValidator.Validate(mailbox.Address))
            return new RecipientEntry(text, true, mailbox.Address, string.IsNullOrWhiteSpace(mailbox.Name) ? null : mailbox.Name.Trim());

        return new RecipientEntry(text, false, string.Empty, null);
    }

    private static bool TryPairNameAndAddress(string first, string second, out RecipientEntry entry)
    {
        entry = default;
        var firstEntry = ParseEntry(first);
        var secondEntry = ParseEntry(second);

        if (firstEntry.IsValid == secondEntry.IsValid)
            return false;

        var (address, name) = firstEntry.IsValid ? (firstEntry, second) : (secondEntry, first);
        if (address.Name is not null || name.IndexOfAny(['@', ',', ';']) >= 0)
            return false;

        entry = address with { Text = $"{name} <{address.Address}>", Name = name.Trim('"', ' ') is { Length: > 0 } trimmed ? trimmed : null };
        return true;
    }

    // A quote or an angle bracket shields separators only when it closes on the same line; an unmatched one is text.
    private static List<string> Split(string text, Func<char, bool> isSeparator)
    {
        var parts = new List<string>();
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var c = text[index];
            if (c is '"' or '<')
            {
                var closing = FindClosing(text, index + 1, c == '"' ? '"' : '>');
                if (closing > index)
                {
                    index = closing;
                    continue;
                }
            }

            if (!isSeparator(c))
                continue;

            AddPart(parts, text, start, index);
            start = index + 1;
        }

        AddPart(parts, text, start, text.Length);
        return parts;
    }

    private static int FindClosing(string text, int from, char closing)
    {
        for (var index = from; index < text.Length; index++)
        {
            if (text[index] == closing)
                return index;
            if (text[index] is '\r' or '\n')
                return -1;
        }

        return -1;
    }

    private static void AddPart(List<string> parts, string text, int start, int end)
    {
        var part = text.AsSpan(start, end - start).Trim();
        if (!part.IsEmpty)
            parts.Add(part.ToString());
    }

    /// <summary>True when <paramref name="query"/> is long enough to search for suggestions.</summary>
    public static bool ShouldSuggest(string? query) => (query?.Trim().Length ?? 0) >= MinimumSuggestionQueryLength;

    /// <summary>Contacts, remembered correspondents and lists; someone already in the field is not suggested again.</summary>
    public static List<RecipientSuggestion> ExcludeExisting(IEnumerable<RecipientSuggestion>? suggestions, IEnumerable<AccountContact> recipients)
    {
        if (suggestions is null) return [];
        var existing = recipients as ICollection<AccountContact> ?? recipients.ToList();
        return suggestions.Where(suggestion => suggestion is not null
            && (suggestion.IsList || !ComposePageViewModel.ContainsAddress(existing, suggestion.Address))).ToList();
    }

    /// <summary>
    /// The addresses (with display names) a picked suggestion adds to a field: every list member with an address that
    /// is not already there, or the suggestion's own address. Empty when everything is already in the field.
    /// </summary>
    public static List<(string Address, string? Name)> AddressesFor(RecipientSuggestion suggestion, IEnumerable<AccountContact> recipients)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        var existing = recipients as ICollection<AccountContact> ?? recipients.ToList();
        var result = new List<(string Address, string? Name)>();

        void Add(string? address, string? name)
        {
            if (string.IsNullOrWhiteSpace(address) || ComposePageViewModel.ContainsAddress(existing, address)
                || result.Any(item => string.Equals(item.Address, address, StringComparison.OrdinalIgnoreCase))) return;
            result.Add((address, string.IsNullOrWhiteSpace(name) ? null : name));
        }

        if (suggestion.IsList)
        {
            foreach (var member in suggestion.ListMembers ?? Array.Empty<AccountContact>())
                if (member is not null) Add(member.PrimaryEmailAddress, member.DisplayName);
        }
        else
        {
            Add(suggestion.Address, suggestion.DisplayName);
        }
        return result;
    }
}
