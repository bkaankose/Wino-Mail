using Wino.Core.Domain.Models.Contacts;
using Wino.Mail.Controls.Linux.Compose;
using Wino.Mail.Linux.Rendering;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail.Compose;

/// <summary>
/// "@" mentions in the body (macOS <c>ComposePageViewController.Mentions</c>). The engine finds the query and writes the
/// person, and the ViewModel searches people, follows the arrow keys and decides what the list holds; this part only shows
/// that list under the "@" in a recipient suggestion popup that never takes the keyboard from the editor.
/// </summary>
internal sealed partial class ComposeView
{
    private WinoRecipientSuggestionPopup? _mentionPopup;
    private IDisposable? _mentionFocusWatch;

    internal WinoRecipientSuggestionPopup? MentionPopup => _mentionPopup;

    partial void InitializeMentions()
    {
        if (Editor is not { } editor) return;
        var popup = _mentionPopup = new WinoRecipientSuggestionPopup { PictureFor = address => _pictures.Get(address) };
        popup.Chosen += item =>
        {
            if (item.Tag is RecipientSuggestion suggestion) Observe(ViewModel.AcceptMentionAsync(suggestion));
        };
        popup.RemoveRequested += item =>
        {
            if (item.Tag is RecipientSuggestion suggestion) SuppressMentionSuggestion(suggestion);
        };
        ViewModel.Mentions = editor.Engine;
        Bind.Bind(nameof(ComposePageViewModel.ActiveMentionQuery), static vm => vm.ActiveMentionQuery, _ => ShowMentionList());
        Bind.Bind(nameof(ComposePageViewModel.SelectedMentionIndex), static vm => vm.SelectedMentionIndex, index => _mentionPopup?.Select(index));
    }

    partial void DeactivateMentions()
    {
        ViewModel.Mentions = null;
        HideMentionList();
        _mentionPopup?.Dispose();
        _mentionPopup = null;
    }

    private void ShowMentionList()
    {
        if (_mentionPopup is not { } popup || IsReleased) return;
        if (ViewModel.ActiveMentionQuery is not { } query)
        {
            HideMentionList();
            return;
        }

        if (_editorDisposed || Editor is not { } editor || Root.GetRoot() is not Gtk.Window window || !window.IsActive
            || window.GetFocus() is not { } focus || !IsInEditor(editor, focus))
        {
            ViewModel.CloseMentionList();
            return;
        }

        var items = ViewModel.MentionSuggestions
            .Select(suggestion => new RecipientSuggestionItem(suggestion.Address, suggestion.DisplayName,
                suggestion.IsList ? suggestion.SecondaryText : suggestion.SourceCaption, query.Text, suggestion.IsList, suggestion.CanSuppress, suggestion))
            .ToArray();
        if (items.Length == 0)
        {
            HideMentionList();
            return;
        }

        // The engine reports the "@" in the focus widget's coordinates.
        popup.Show(editor.FocusWidget, items, new Gdk.Rectangle
        {
            X = (int)Math.Floor(query.AnchorX),
            Y = (int)Math.Floor(query.AnchorY),
            Width = Math.Max(1, (int)Math.Ceiling(query.AnchorWidth)),
            Height = Math.Max(1, (int)Math.Ceiling(query.AnchorHeight)),
        });
        popup.Select(ViewModel.SelectedMentionIndex);
        WatchEditorFocus(window, editor);
    }

    /// <summary>The list closes as soon as anything else in the window takes the keyboard from the editor, or the window goes inactive.</summary>
    private void WatchEditorFocus(Gtk.Window window, LinuxEngineEditor editor)
    {
        if (_mentionFocusWatch is not null) return;
        var focus = GtkSignals.OnNotify(window, "focus-widget", () =>
        {
            if (window.GetFocus() is not { } widget || !IsInEditor(editor, widget)) ViewModel.CloseMentionList();
        });
        var active = GtkSignals.OnNotify(window, "is-active", () =>
        {
            if (!window.IsActive) ViewModel.CloseMentionList();
        });
        _mentionFocusWatch = new ActionDisposable(() =>
        {
            focus.Dispose();
            active.Dispose();
        });
    }

    private static bool IsInEditor(LinuxEngineEditor editor, Gtk.Widget focus)
        => ReferenceEquals(focus, editor.FocusWidget) || focus.IsAncestor(editor.Widget);

    private void HideMentionList()
    {
        _mentionFocusWatch?.Dispose();
        _mentionFocusWatch = null;
        _mentionPopup?.Close();
    }

    private void SuppressMentionSuggestion(RecipientSuggestion suggestion)
    {
        ViewModel.RemoveMentionSuggestion(suggestion);
        if (ViewModel.IsMentionListOpen) ShowMentionList();
        Observe(ViewModel.SuppressSuggestionAsync(suggestion));
    }
}
