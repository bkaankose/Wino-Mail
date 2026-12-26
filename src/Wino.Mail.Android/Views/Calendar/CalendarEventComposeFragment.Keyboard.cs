using Android.Views;
using Android.Widget;
using AndroidX.Core.Widget;
using Wino.Mail.Android.Infrastructure;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Calendar;

/// <summary>
/// Keeps the focused field of the editor above the on-screen keyboard: the page is padded by the keyboard, and the
/// column scrolls the focused field (and, for a field with suggestions, room for their list) into view.
/// </summary>
public sealed partial class CalendarEventComposeFragment
{
    private const int SuggestionRowsShown = 3;

    private NestedScrollView? _scroll;

    private void AttachKeyboard(View view)
    {
        WinoInsets.ApplyWithKeyboard(view.FindViewById(Resource.Id.calendar_form_root) ?? view, top: true);
        _scroll = view.FindViewById<NestedScrollView>(Resource.Id.calendar_form_scroll);
        if (_scroll is not { } scroll) return;

        EventHandler<View.LayoutChangeEventArgs> resized = (_, args) =>
        {
            if (args.Bottom - args.Top == args.OldBottom - args.OldTop) return;
            scroll.Post(() => RevealFocused(keepPopups: true));
        };
        scroll.LayoutChange += resized;
        EventHandler<ViewTreeObserver.GlobalFocusChangeEventArgs> focused = (_, args) =>
        {
            if (args.NewFocus is EditText field && IsInColumn(field)) scroll.Post(() => Reveal(field, 0));
        };
        var observer = scroll.ViewTreeObserver;
        if (observer is not null) observer.GlobalFocusChange += focused;
        Bindings.Own(new ActionDisposable(() =>
        {
            scroll.LayoutChange -= resized;
            if (scroll.ViewTreeObserver is { IsAlive: true } current) current.GlobalFocusChange -= focused;
            _scroll = null;
        }));
    }

    private bool IsInColumn(View view)
    {
        for (var parent = view.Parent; parent is not null; parent = parent.Parent)
        {
            if (ReferenceEquals(parent, _column)) return true;
        }
        return false;
    }

    private void RevealFocused(bool keepPopups)
    {
        if (_scroll?.FindFocus() is not EditText field || !IsInColumn(field)) return;
        var popup = ReferenceEquals(_titlePopup?.AnchorView, field) ? _titlePopup : ReferenceEquals(_locationPopup?.AnchorView, field) ? _locationPopup : null;
        if (popup is { IsShowing: true })
        {
            Reveal(field, SuggestionRoom(field));
            if (keepPopups) popup.Show();
        }
        else
        {
            Reveal(field, 0);
        }
    }

    private static int SuggestionRoom(View field) => SuggestionRowsShown * WinoTokens.Px(field.Context!, Resource.Dimension.wino_size_touch) * 4 / 3;

    private void Reveal(View field, int below)
    {
        if (_scroll is not { } scroll || scroll.Height <= 0 || scroll.ChildCount == 0) return;
        var bounds = new global::Android.Graphics.Rect();
        field.GetDrawingRect(bounds);
        scroll.OffsetDescendantRectToMyCoords(field, bounds);
        int margin = WinoTokens.Px(field.Context!, Resource.Dimension.wino_space_l);
        int viewport = scroll.Height - scroll.PaddingTop - scroll.PaddingBottom;
        int top = bounds.Top - margin;
        int bottom = Math.Min(bounds.Bottom + below + margin, top + viewport);
        int current = scroll.ScrollY;
        int target = current;
        if (bottom > current + viewport) target = bottom - viewport;
        if (top < target) target = top;
        int max = Math.Max(0, scroll.GetChildAt(0)!.Height - viewport);
        target = Math.Clamp(target, 0, max);
        if (target != current) scroll.ScrollTo(scroll.ScrollX, target);
    }

    /// <summary>Shows a suggestion list with room under its field, so it opens below the field and above the keyboard.</summary>
    private void ShowSuggestions(ListPopupWindow popup, View field)
    {
        Reveal(field, SuggestionRoom(field));
        popup.Show();
    }
}
