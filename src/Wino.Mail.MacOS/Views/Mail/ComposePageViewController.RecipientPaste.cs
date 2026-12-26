using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Mail.ViewModels;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// A list pasted into To, Cc or Bcc, such as a column of addresses copied from a spreadsheet (#1330), becomes one
/// recipient per address through <see cref="ComposeRecipientRules.ParseList"/>. Entries that are not addresses stay
/// in the field to fix. Each field shows about four rows and scrolls inside after that.
/// </summary>
public sealed partial class ComposePageViewController
{
    private const int RecipientFieldMaximumRows = 4;
    private const int RecipientPasteChunkSize = 25;
    private readonly HashSet<NSTokenField> _batchingRecipientFields = [];
    private PendingRecipientPaste? _pendingRecipientPaste;

    private NSScrollView RecipientScroller(NSTokenField field)
    {
        var document = new FlippedRecipientView { TranslatesAutoresizingMaskIntoConstraints = false };
        document.AddSubview(field);
        WinoLayout.Fill(field, document);
        // The field keeps the height of all its rows; the scroll view, not the field, stops at the cap.
        field.SetContentCompressionResistancePriority(1000, NSLayoutConstraintOrientation.Vertical);
        field.SetContentHuggingPriorityForOrientation(1000, NSLayoutConstraintOrientation.Vertical);

        var scroller = new NSScrollView
        {
            HasVerticalScroller = true,
            HasHorizontalScroller = false,
            AutohidesScrollers = true,
            DrawsBackground = false,
            BorderType = NSBorderType.NoBorder,
            TranslatesAutoresizingMaskIntoConstraints = false,
            DocumentView = document
        };
        var clip = scroller.ContentView;
        clip.DrawsBackground = false;
        document.LeadingAnchor.ConstraintEqualTo(clip.LeadingAnchor).Active = true;
        document.TopAnchor.ConstraintEqualTo(clip.TopAnchor).Active = true;
        document.WidthAnchor.ConstraintEqualTo(clip.WidthAnchor).Active = true;

        var fit = scroller.HeightAnchor.ConstraintEqualTo(document.HeightAnchor);
        fit.Priority = 999;
        fit.Active = true;
        // An empty field is one row of tokens high.
        var rowHeight = Math.Ceiling((double)field.IntrinsicContentSize.Height);
        scroller.HeightAnchor.ConstraintLessThanOrEqualTo((nfloat)(RecipientFieldMaximumRows * rowHeight)).Active = true;
        return scroller;
    }

    private static void ScrollToTypingPosition(NSTokenField field)
    {
        if (field.EnclosingScrollView is not { } scroller) return;
        field.Superview?.LayoutSubtreeIfNeeded();
        var clip = scroller.ContentView;
        var bottom = Math.Max(0, (scroller.DocumentView?.Frame.Height ?? 0) - clip.Bounds.Height);
        clip.ScrollToPoint(new CGPoint(0, bottom));
        scroller.ReflectScrolledClipView(clip);
    }

    private sealed record PendingRecipientPaste(NSTokenField Target, string Text);

    /// <summary>
    /// True when the field is about to add a list just read from the pasteboard; the field then adds nothing, and the
    /// list is added here in chunks instead of AppKit adding one token at a time and the field being rewritten for each.
    /// </summary>
    private bool TakeRecipientPaste(NSTokenField field)
    {
        if (_pendingRecipientPaste is not { } paste) return false;
        _pendingRecipientPaste = null;
        if (!ReferenceEquals(paste.Target, field)) return false;
        PasteRecipientList(field, paste.Text);
        return true;
    }

    private void PasteRecipientList(NSTokenField field, string text)
    {
        CloseSuggestions();
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            if (Bindings.IsDisposed) return;
            Observe(AddPastedRecipientsAsync(field, text));
        });
    }

    private async Task AddPastedRecipientsAsync(NSTokenField field, string text)
    {
#if DEBUG
        StartPasteProbe();
#endif
        var collection = CollectionFor(field);
        var entries = ComposeRecipientRules.ParseList(text);
        var typed = field.CurrentEditor is NSTextView editor ? string.Join(", ", UntokenizedParts(editor)) : string.Empty;

        // Tokens committed just before the paste may not be in the ViewModel yet; every later write replaces the tokens.
        await SyncRecipientsAsync(field, ReadTokens(field, includeTyped: false));
        var recipients = await ViewModel.ResolveTypedRecipientsAsync(entries, collection.ToList());

        var added = 0;
        AccountContact? lastAdded = null;
        _batchingRecipientFields.Add(field);
        try
        {
            for (var start = 0; start < recipients.Count; start += RecipientPasteChunkSize)
            {
                // Each chunk is laid out and drawn before the next one, so a long list never holds the main thread.
                if (start > 0) await Task.Delay(1);
                var chunk = recipients.Skip(start).Take(RecipientPasteChunkSize).ToList();
                await Dispatcher.ExecuteOnUIThread(() =>
                {
                    if (Bindings.IsDisposed) return;
                    foreach (var recipient in chunk)
                    {
                        if (!ViewModel.TryAddRecipient(collection, recipient)) continue;
                        if (!string.IsNullOrWhiteSpace(recipient.Name)) _recipientNames[recipient.Address.Trim()] = recipient.Name;
                        lastAdded = recipient;
                        added++;
                    }
                    WriteTokens(field, collection);
                    ScrollToTypingPosition(field);
                });
                if (Bindings.IsDisposed) return;
            }
        }
        finally { _batchingRecipientFields.Remove(field); }

        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (Bindings.IsDisposed) return;
            WriteTokens(field, collection);

            var invalid = entries.Where(entry => !entry.IsValid).Select(entry => entry.Text).ToList();
            if (invalid.Count == 1) ViewModel.NotifyInvalidEmail(invalid[0]);
            else if (invalid.Count > 1) ViewModel.NotifyInvalidPastedEmails(invalid.Count);
            else if (added < entries.Count) ViewModel.NotifyAddressExists();

            if (added == 1 && lastAdded is not null) Announce(string.Format(Translator.Composer_RecipientAddedAnnouncement, DisplayString(lastAdded.Address.Trim())));
            else if (added > 1) Announce(string.Format(Translator.Composer_RecipientsAddedAnnouncement, added));

            ShowTypingText(field, string.Join(", ", new[] { typed }.Concat(invalid).Where(part => part.Length > 0)));
            if (added > 0) ScheduleAutosave();
        });
#if DEBUG
        StopPasteProbe(added, entries.Count);
#endif
    }

    /// <summary>Puts the caret after the last token with <paramref name="text"/> typed there, without turning it into tokens.</summary>
    private void ShowTypingText(NSTokenField field, string text)
    {
        // Making the field first responder again would end its editing, and ending it turns the leftovers into tokens.
        if (field.CurrentEditor is not { } current || !ReferenceEquals(Window()?.FirstResponder, current)) Window()?.MakeFirstResponder(field);
        if (field.CurrentEditor is NSTextView editor)
        {
            var end = new NSRange((nint)(editor.Value?.Length ?? 0), 0);
            if (text.Length > 0)
            {
                // The field turns typed text into tokens at a comma or semicolon; the leftovers are not addresses yet.
                var separators = field.CharacterSet;
                field.CharacterSet = NSCharacterSet.FromString(string.Empty);
                try { editor.InsertText(new NSString(text), end); }
                finally { field.CharacterSet = separators; }
                end = new NSRange((nint)(editor.Value?.Length ?? 0), 0);
            }
            editor.SelectedRange = end;
        }
        ScrollToTypingPosition(field);
    }

    private sealed class FlippedRecipientView : NSView
    {
        public override bool IsFlipped => true;
    }

    /// <summary>
    /// A token field whose height is that of its wrapped rows: AppKit reports one line for a wrapping token field,
    /// and its cell does not see the tokens while the field is edited.
    /// </summary>
    private sealed class RecipientTokenField : NSTokenField
    {
        private nfloat _measuredWidth;

        public override CGSize IntrinsicContentSize
        {
            get
            {
                var size = base.IntrinsicContentSize;
                var width = Frame.Width;
                if (width <= 0) return size;

                nfloat height;
                if (CurrentEditor is NSTextView { LayoutManager: { } layout, TextContainer: { } container } editor)
                {
                    layout.EnsureLayoutForTextContainer(container);
                    height = layout.GetUsedRect(container).Height + editor.TextContainerInset.Height * 2;
                }
                else height = Cell.CellSizeForBounds(new CGRect(0, 0, width, nfloat.MaxValue)).Height;
                return new CGSize(NSView.NoIntrinsicMetric, (nfloat)Math.Ceiling(Math.Max((double)size.Height, (double)height)));
            }
        }

        public override void Layout()
        {
            base.Layout();
            if (Frame.Width == _measuredWidth) return;
            _measuredWidth = Frame.Width;
            InvalidateIntrinsicContentSize();
        }
    }
}
