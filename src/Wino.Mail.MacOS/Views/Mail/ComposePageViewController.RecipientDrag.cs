using AppKit;
using Foundation;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// Dragging recipient tokens between To, Cc and Bcc (#1322). AppKit drags the tokens; the drop is taken over in
/// ShouldAddObjects and applied to the ViewModel collections (Option copies), which then rewrite both fields. Text
/// dropped or pasted from elsewhere becomes recipients the same way.
/// </summary>
public sealed partial class ComposePageViewController
{
    private const string RecipientDragType = "app.winomail.compose-recipients";
    private static readonly char[] RecipientTextSeparators = [',', ';', '\n', '\r'];
    private PendingRecipientDrop? _pendingRecipientDrop;

    private sealed record PendingRecipientDrop(NSTokenField Target, NSTokenField? Source, string[] Addresses, string? Text);

    private ComposerRecipientField FieldFor(NSTokenField field)
        => ReferenceEquals(field, _ccField) ? ComposerRecipientField.Cc : ReferenceEquals(field, _bccField) ? ComposerRecipientField.Bcc : ComposerRecipientField.To;

    private NSTokenField TokenFieldFor(ComposerRecipientField field)
        => field switch { ComposerRecipientField.Cc => _ccField, ComposerRecipientField.Bcc => _bccField, _ => _toField };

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
        return true;
    }

    /// <summary>
    /// Reads a drop or a paste. A token drag from these fields is remembered with its source; other text is parsed
    /// into addresses. Either is applied when the field asks to add the returned tokens.
    /// </summary>
    private NSObject[] ReadRecipientDrop(NSTokenField tokenField, NSPasteboard pboard)
    {
        _pendingRecipientDrop = null;
        var isDrag = string.Equals(pboard.Name, NSPasteboardName.Drag.GetConstant()?.ToString(), StringComparison.Ordinal);

        // A copied token keeps the private type on the general pasteboard; only a drag moves it.
        if (isDrag && pboard.GetStringForType(RecipientDragType)?.Split('\n') is [var sourceName, .. var dragged]
            && Enum.TryParse<ComposerRecipientField>(sourceName, out var source) && dragged.Length > 0)
        {
            _pendingRecipientDrop = new PendingRecipientDrop(tokenField, TokenFieldFor(source), dragged, null);
            return [.. dragged.Select(static address => (NSObject)new NSString(address))];
        }

        var text = pboard.GetStringForType(NSPasteboardType.String.GetConstant()!) ?? string.Empty;
        var addresses = new List<string>();
        foreach (var part in text.Split(RecipientTextSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = part.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? part[7..] : part;
            if (ComposeRecipientRules.TryParseTyped(candidate, out var address, out var name))
            {
                if (name is not null) _recipientNames[address] = name;
                addresses.Add(address);
            }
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

        var target = FieldFor(tokenField);
        var copy = NSEvent.CurrentModifierFlags.HasFlag(NSEventModifierMask.AlternateKeyMask);
        var targetIndex = (int)Math.Min(index, (nuint)int.MaxValue);

        // After the drag session ends: AppKit may still remove the dragged tokens from the source field, and the
        // rewrite below must come after it.
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            if (Bindings.IsDisposed) return;
            if (drop.Source is { } sourceField)
            {
                var sourceCollection = CollectionFor(sourceField);
                var recipients = drop.Addresses
                    .Select(address => sourceCollection.FirstOrDefault(contact => string.Equals(contact.Address?.Trim(), address, StringComparison.OrdinalIgnoreCase)))
                    .OfType<AccountContact>()
                    .ToList();
                ViewModel.DropRecipients(recipients, FieldFor(sourceField), target, targetIndex, copy);
                WriteTokens(sourceField, sourceCollection);
                WriteTokens(tokenField, CollectionFor(tokenField));
                ScheduleAutosave();
                return;
            }

            Observe(DropRecipientTextAsync(tokenField, drop.Text ?? string.Empty, targetIndex));
        });
        return true;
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
