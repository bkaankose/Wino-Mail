using AppKit;
using Foundation;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// Dragging recipient tokens between To, Cc and Bcc (#1322). AppKit drags the tokens; the drop is taken over in
/// ShouldAddObjects and applied to the ViewModel collections (Option copies), which then rewrite the fields. Text
/// dropped or pasted from elsewhere, and tokens dragged from another composer, become recipients the same way.
/// </summary>
public sealed partial class ComposePageViewController
{
    private const string RecipientDragType = "app.winomail.compose-recipients";
    private static readonly TimeSpan RecipientDragSettleDelay = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan RecipientDragPollDelay = TimeSpan.FromMilliseconds(500);
    private PendingRecipientDrop? _pendingRecipientDrop;
    private RecipientDragSession? _recipientDrag;

    private sealed record PendingRecipientDrop(NSTokenField Target, NSTokenField? Source, string[] Addresses, string? Text);

    /// <summary>A token drag that started in this composer. While it lasts the token fields are not read back into the ViewModel.</summary>
    private sealed class RecipientDragSession(NSTokenField source, string[] addresses)
    {
        public NSTokenField Source { get; } = source;
        public string[] Addresses { get; } = addresses;
        public bool Dropped { get; set; }
    }

    private ComposerRecipientField FieldFor(NSTokenField field)
        => ReferenceEquals(field, _ccField) ? ComposerRecipientField.Cc : ReferenceEquals(field, _bccField) ? ComposerRecipientField.Bcc : ComposerRecipientField.To;

    private NSTokenField TokenFieldFor(ComposerRecipientField field)
        => field switch { ComposerRecipientField.Cc => _ccField, ComposerRecipientField.Bcc => _bccField, _ => _toField };

    private static bool IsDragPasteboard(NSPasteboard pboard)
        => string.Equals(pboard.Name, NSPasteboardName.Drag.GetConstant()?.ToString(), StringComparison.Ordinal);

    private bool WriteRecipientDrag(NSTokenField tokenField, NSArray objects, NSPasteboard pboard)
    {
        var addresses = new List<string>();
        for (nuint index = 0; index < objects.Count; index++)
        {
            if (objects.GetItem<NSObject>(index)?.ToString() is { Length: > 0 } address) addresses.Add(address.Trim());
        }
        if (addresses.Count == 0) return false;

        var text = string.Join(", ", addresses.Select(address => _recipientNames.TryGetValue(address, out var name) && !string.IsNullOrWhiteSpace(name) ? $"{name} <{address}>" : address));
        var stringType = NSPasteboardType.String.GetConstant()!;
        pboard.DeclareTypes([RecipientDragType, stringType], null);
        pboard.SetStringForType(FieldFor(tokenField) + "\n" + string.Join("\n", addresses), RecipientDragType);
        pboard.SetStringForType(text, stringType);

        if (IsDragPasteboard(pboard))
        {
            _recipientDrag = new RecipientDragSession(tokenField, [.. addresses]);
            WatchRecipientDrag(_recipientDrag);
        }
        return true;
    }

    /// <summary>Ends a drag that was dropped outside these fields or cancelled, so the fields are read back again.</summary>
    private void WatchRecipientDrag(RecipientDragSession drag)
    {
        Observe(WatchAsync());

        async Task WatchAsync()
        {
            while (true)
            {
                await Task.Delay(RecipientDragPollDelay);
                var ended = false;
                await Dispatcher.ExecuteOnUIThread(() =>
                {
                    if (Bindings.IsDisposed || !ReferenceEquals(_recipientDrag, drag)) { ended = true; return; }
                    if (drag.Dropped || NSEvent.CurrentPressedMouseButtons != 0) return;
                    _recipientDrag = null;
                    ended = true;
                    ScheduleRecipientSync(drag.Source);
                });
                if (ended) return;
            }
        }
    }

    /// <summary>
    /// Reads a drop or a paste. A token drag that started in this composer is remembered with its source; other text,
    /// including tokens dragged from another composer, is parsed into addresses. Either is applied when the field asks
    /// to add the returned tokens.
    /// </summary>
    private NSObject[] ReadRecipientDrop(NSTokenField tokenField, NSPasteboard pboard)
    {
        _pendingRecipientDrop = null;
        _pendingRecipientPaste = null;

        // A copied token keeps the private type on the general pasteboard; only a drag moves it.
        if (IsDragPasteboard(pboard) && _recipientDrag is { Dropped: false } drag
            && pboard.GetStringForType(RecipientDragType)?.Split('\n') is [_, .. var dragged]
            && dragged.SequenceEqual(drag.Addresses, StringComparer.OrdinalIgnoreCase))
        {
            _pendingRecipientDrop = new PendingRecipientDrop(tokenField, drag.Source, dragged, null);
            return [.. dragged.Select(static address => (NSObject)new NSString(address))];
        }

        var text = pboard.GetStringForType(NSPasteboardType.String.GetConstant()!) ?? string.Empty;
        if (!IsDragPasteboard(pboard) && ComposeRecipientRules.IsList(text))
        {
            _pendingRecipientPaste = new PendingRecipientPaste(tokenField, text);
            return [new NSString(text)];
        }

        var addresses = new List<string>();
        foreach (var entry in ComposeRecipientRules.ParseList(text))
        {
            if (!entry.IsValid || addresses.Contains(entry.Address, StringComparer.OrdinalIgnoreCase)) continue;
            if (entry.Name is not null) _recipientNames[entry.Address] = entry.Name;
            addresses.Add(entry.Address);
        }

        if (addresses.Count == 0) return [new NSString(text.Trim())];
        _pendingRecipientDrop = new PendingRecipientDrop(tokenField, null, [.. addresses], text);
        return [.. addresses.Select(static address => (NSObject)new NSString(address))];
    }

    /// <summary>True when <paramref name="tokens"/> are the drop or paste just read; the ViewModel then adds them and the field adds nothing.</summary>
    private bool TakeRecipientDrop(NSTokenField tokenField, NSArray tokens, nuint index)
    {
        if (_pendingRecipientDrop is not { } drop) return false;
        _pendingRecipientDrop = null;

        var adding = new List<string>();
        for (nuint item = 0; item < tokens.Count; item++)
        {
            if (tokens.GetItem<NSObject>(item)?.ToString() is { } token) adding.Add(token);
        }
        if (!ReferenceEquals(drop.Target, tokenField) || !adding.SequenceEqual(drop.Addresses, StringComparer.OrdinalIgnoreCase)) return false;

        var copy = IsRecipientCopyDrop();
        var dragged = new HashSet<string>(drop.Addresses, StringComparer.OrdinalIgnoreCase);

        // AppKit may or may not have removed the dragged tokens from the field yet, so the drop position is counted in
        // the tokens that stay where they are.
        var fieldTokens = ReadTokens(tokenField);
        var staying = fieldTokens.Take((int)Math.Min(index, (nuint)fieldTokens.Count)).Count(token => !dragged.Contains(token));

        if (drop.Source is not { } sourceField)
        {
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (Bindings.IsDisposed) return;
                Observe(DropRecipientTextAsync(tokenField, drop.Text ?? string.Empty, CollectionIndex(CollectionFor(tokenField), dragged, staying)));
            });
            return true;
        }

        if (_recipientDrag is { } session) session.Dropped = true;
        Observe(ApplyRecipientDragAsync(sourceField, tokenField, drop.Addresses, dragged, staying, copy));
        return true;
    }

    /// <summary>
    /// Applies a token drag once its session is over. AppKit removes moved tokens from the source field when the drag
    /// ends, by their old character range; rewriting the fields before that would let it remove other tokens.
    /// </summary>
    private async Task ApplyRecipientDragAsync(NSTokenField sourceField, NSTokenField targetField, string[] addresses, HashSet<string> dragged, int staying, bool copy)
    {
        await Task.Delay(RecipientDragSettleDelay);
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            _recipientDrag = null;
            if (Bindings.IsDisposed) return;

            var sourceCollection = CollectionFor(sourceField);
            var targetCollection = CollectionFor(targetField);
            var recipients = addresses
                .Select(address => sourceCollection.FirstOrDefault(contact => string.Equals(contact.Address?.Trim(), address, StringComparison.OrdinalIgnoreCase)))
                .OfType<AccountContact>()
                .ToList();
            var unsynced = addresses.Where(address => !recipients.Any(contact => string.Equals(contact.Address?.Trim(), address, StringComparison.OrdinalIgnoreCase))).ToArray();
            var targetIndex = CollectionIndex(targetCollection, dragged, staying);

            ViewModel.DropRecipients(recipients, FieldFor(sourceField), FieldFor(targetField), targetIndex, copy);
            WriteTokens(sourceField, sourceCollection);
            if (!ReferenceEquals(sourceField, targetField)) WriteTokens(targetField, targetCollection);
            ScheduleAutosave();

            // Tokens typed but not yet read into the ViewModel have no recipient to move; they are added as text.
            if (unsynced.Length == 0) return;
            var text = string.Join(", ", unsynced);
            Observe(DropRecipientTextAsync(targetField, text, CollectionIndex(targetCollection, dragged, staying)));
            if (copy && !ReferenceEquals(sourceField, targetField)) Observe(DropRecipientTextAsync(sourceField, text, -1));
        });
    }

    private static int CollectionIndex(IList<AccountContact> collection, ISet<string> dragged, int staying)
    {
        var seen = 0;
        for (var index = 0; index < collection.Count; index++)
        {
            if (dragged.Contains(collection[index].Address?.Trim() ?? string.Empty)) continue;
            if (seen == staying) return index;
            seen++;
        }
        return collection.Count;
    }

    private bool IsRecipientCopyDrop()
    {
#if DEBUG
        if (IsDebugRecipientCopy()) return true;
#endif
        return NSEvent.CurrentModifierFlags.HasFlag(NSEventModifierMask.AlternateKeyMask);
    }

    private async Task DropRecipientTextAsync(NSTokenField field, string text, int index)
    {
        await ViewModel.DropRecipientTextAsync(text, FieldFor(field), index);
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (Bindings.IsDisposed) return;
            WriteTokens(field, CollectionFor(field));
            ScheduleAutosave();
        });
    }
}
