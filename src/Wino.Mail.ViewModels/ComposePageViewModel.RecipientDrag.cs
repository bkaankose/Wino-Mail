#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Contacts;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Dragging recipients between To, Cc and Bcc. The heads only report the drop; the collections here stay the single
/// source of truth, so a move is a remove from one field and an insert into another.
/// </summary>
public partial class ComposePageViewModel
{
    private static readonly char[] DroppedTextSeparators = [';', ',', '\n', '\r'];

    public ObservableCollection<AccountContact> GetRecipients(ComposerRecipientField field) => field switch
    {
        ComposerRecipientField.Cc => CCItems,
        ComposerRecipientField.Bcc => BCCItems,
        _ => ToItems,
    };

    /// <summary>
    /// Moves <paramref name="recipient"/> from <paramref name="source"/> to <paramref name="target"/> before
    /// <paramref name="targetIndex"/> (an index in the target as it is before the drop; out of range means the end),
    /// or copies it when <paramref name="copy"/> is set. A field that already has the address is not given it twice:
    /// a move then only removes it from the source. Inside one field a move reorders and a copy does nothing.
    /// Returns false when nothing changed.
    /// </summary>
    public bool DropRecipient(AccountContact? recipient, ComposerRecipientField source, ComposerRecipientField target, int targetIndex, bool copy)
    {
        if (recipient is null || string.IsNullOrWhiteSpace(recipient.Address))
            return false;

        var from = GetRecipients(source);
        var to = GetRecipients(target);
        var sourceIndex = IndexOfReference(from, recipient);
        if (sourceIndex < 0)
            return false;

        if (targetIndex < 0 || targetIndex > to.Count)
            targetIndex = to.Count;

        if (source == target)
        {
            if (copy)
                return false;

            if (targetIndex > sourceIndex)
                targetIndex--;

            if (targetIndex == sourceIndex)
                return false;

            // Remove and insert instead of Move: the toolkit's token box collection does not handle Move.
            from.RemoveAt(sourceIndex);
            from.Insert(targetIndex, recipient);
            return true;
        }

        var alreadyInTarget = ContainsAddress(to, recipient.Address);
        if (alreadyInTarget && copy)
            return false;

        if (!copy)
            from.RemoveAt(sourceIndex);

        if (!alreadyInTarget)
            to.Insert(Math.Min(targetIndex, to.Count), recipient);

        if (target != ComposerRecipientField.To)
            IsCCBCCVisible = true;

        return true;
    }

    /// <summary>
    /// <see cref="DropRecipient"/> for several recipients dragged together; they land side by side in their order.
    /// Returns true when anything changed.
    /// </summary>
    public bool DropRecipients(IEnumerable<AccountContact> recipients, ComposerRecipientField source, ComposerRecipientField target, int targetIndex, bool copy)
    {
        var to = GetRecipients(target);
        var changed = false;
        foreach (var recipient in recipients)
        {
            changed |= DropRecipient(recipient, source, target, targetIndex, copy);

            var placed = IndexOfReference(to, recipient);
            if (placed >= 0)
                targetIndex = placed + 1;
        }

        return changed;
    }

    /// <summary>
    /// Adds the addresses in text dropped from outside the composer ("address", "Name &lt;address&gt;", separated by
    /// semicolons, commas or lines) to <paramref name="target"/> before <paramref name="targetIndex"/>. Addresses the
    /// field already has are skipped. Returns how many were added.
    /// </summary>
    public async Task<int> DropRecipientTextAsync(string? text, ComposerRecipientField target, int targetIndex)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;

        var collection = GetRecipients(target);
        var parsed = new List<(string Address, string? Name)>();
        foreach (var part in text.Split(DroppedTextSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = part.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? part[7..] : part;
            if (ComposeRecipientRules.TryParseTyped(candidate, out var address, out var name)
                && !parsed.Exists(item => string.Equals(item.Address, address, StringComparison.OrdinalIgnoreCase)))
                parsed.Add((address, name));
        }

        var resolved = new List<AccountContact>();
        foreach (var (address, name) in parsed)
        {
            if (await GetAddressInformationAsync(address, collection).ConfigureAwait(false) is not { } recipient)
                continue;

            if (name != null && recipient is not RecipientSuggestion)
                recipient.Name = name;

            resolved.Add(recipient);
        }

        var added = 0;
        await ExecuteUIThread(() =>
        {
            var index = targetIndex < 0 || targetIndex > collection.Count ? collection.Count : targetIndex;
            foreach (var recipient in resolved)
            {
                if (ContainsAddress(collection, recipient.Address))
                    continue;

                collection.Insert(index++, recipient);
                added++;
            }

            if (added > 0 && target != ComposerRecipientField.To)
                IsCCBCCVisible = true;
        });

        return added;
    }

    private static int IndexOfReference(IList<AccountContact> collection, AccountContact recipient)
    {
        for (var index = 0; index < collection.Count; index++)
        {
            if (ReferenceEquals(collection[index], recipient))
                return index;
        }

        return -1;
    }
}
