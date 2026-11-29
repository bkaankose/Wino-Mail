using Android.Content;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using AndroidX.Activity;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;
using Wino.Presentation.Android.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Mail;

/// <summary>
/// Find in message (Windows reader find box) over the shared find state of <see cref="MailRenderingPageViewModel"/>:
/// the bar under the top of the zone with the query, "N of M" or "Not found", previous, next and close. It opens from
/// the Find reader command, and with a hardware keyboard from Ctrl+F; Enter steps to the next match (Shift+Enter to the
/// previous one), and Back or Escape closes it.
/// </summary>
public sealed partial class MailReaderFragment : IKeyShortcutHandler
{
    private const int FindMatchMarginDp = 56;

    private View? _findBar;
    private EditText? _findQuery;

    private void BuildFind(View view, Context context, MailRenderingPageViewModel viewModel, IDispatcher dispatcher)
    {
        _findBar = view.FindViewById(Resource.Id.reader_find_bar);
        _findQuery = view.FindViewById<EditText>(Resource.Id.reader_find_query);
        if (_findBar is null || _findQuery is not { } query
            || view.FindViewById<TextView>(Resource.Id.reader_find_status) is not { } status
            || view.FindViewById<ImageButton>(Resource.Id.reader_find_previous) is not { } previous
            || view.FindViewById<ImageButton>(Resource.Id.reader_find_next) is not { } next
            || view.FindViewById<ImageButton>(Resource.Id.reader_find_close) is not { } close) return;

        var binder = new ViewBinder(Bindings, dispatcher, ReportError);
        if (view.FindViewById<WinoIconView>(Resource.Id.reader_find_glyph) is { } glyph)
        {
            glyph.Icon = WinoIconGlyph.Find;
            glyph.GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_m3_glyph);
        }
        _findBar.ContentDescription = Translator.Composer_FindBarLabel;
        query.Hint = Translator.Composer_FindBarLabel;
        query.ContentDescription = Translator.Composer_FindBarLabel;
        SetFindButton(context, previous, WinoIconGlyph.ChevronUp, Translator.Composer_FindPrevious);
        SetFindButton(context, next, WinoIconGlyph.ChevronDown, Translator.Composer_FindNext);
        SetFindButton(context, close, WinoIconGlyph.Dismiss, Translator.Buttons_Close);

        binder.TwoWayText(query, viewModel, nameof(MailRenderingPageViewModel.FindQuery), static vm => vm.FindQuery, static (vm, text) => vm.FindQuery = text);
        binder.Text(status, viewModel, nameof(MailRenderingPageViewModel.FindStatusText), static vm => vm.FindStatusText);
        Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.HasNoFindMatches), static vm => vm.HasNoFindMatches,
            none => status.SetTextColor(none ? WinoColors.Critical(context) : WinoColors.SecondaryText(context)));
        binder.Command(previous, viewModel.FindPreviousCommand);
        binder.Command(next, viewModel.FindNextCommand);
        Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.FindMatchCount), static vm => vm.FindMatchCount > 0, canMove =>
        {
            previous.Alpha = canMove ? 1f : 0.38f;
            next.Alpha = canMove ? 1f : 0.38f;
        });
        binder.Click(close, CloseFind);

        EventHandler<TextView.EditorActionEventArgs> editorAction = (_, args) =>
        {
            bool enter = args.Event is { KeyCode: Keycode.Enter or Keycode.NumpadEnter };
            if (args.ActionId != ImeAction.Search && !enter)
            {
                args.Handled = false;
                return;
            }
            args.Handled = true;
            if (enter && args.Event?.Action != KeyEventActions.Down) return;
            if (args.Event?.IsShiftPressed == true) viewModel.FindPreviousCommand.Execute(null);
            else viewModel.FindNextCommand.Execute(null);
        };
        query.EditorAction += editorAction;
        Bindings.Own(new ActionDisposable(() => query.EditorAction -= editorAction));

        EventHandler<View.KeyEventArgs> keyPress = (_, args) =>
        {
            args.Handled = args.KeyCode == Keycode.Escape;
            if (args.Handled && args.Event?.Action == KeyEventActions.Up) CloseFind();
        };
        query.KeyPress += keyPress;
        Bindings.Own(new ActionDisposable(() => query.KeyPress -= keyPress));

        var back = new FindBackCallback(CloseFind);
        RequireActivity().OnBackPressedDispatcher.AddCallback(ViewLifecycleOwner, back);
        Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.IsFindVisible), static vm => vm.IsFindVisible, visible =>
        {
            back.Enabled = visible;
            if (_findBar is not null) _findBar.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;
        });

        EventHandler focusRequested = (_, _) => _ = dispatcher.ExecuteOnUIThread(FocusFindQuery);
        viewModel.FocusFindRequested += focusRequested;
        Bindings.Own(new ActionDisposable(() => viewModel.FocusFindRequested -= focusRequested));
    }

    private static void SetFindButton(Context context, ImageButton button, WinoIconGlyph glyph, string label)
    {
        button.SetImageDrawable(WinoIcons.Drawable(context, glyph, WinoTokens.Dp(context, Resource.Dimension.wino_m3_glyph_small), WinoColors.PrimaryText(context)));
        button.ContentDescription = label;
        AndroidX.AppCompat.Widget.TooltipCompat.SetTooltipText(button, label);
    }

    private void FocusFindQuery()
    {
        if (_findQuery is not { } query || Bindings.IsDisposed) return;
        // The bar becomes visible in the same pass; focus and the keyboard wait for its layout.
        query.Post(() =>
        {
            if (Bindings.IsDisposed || !query.IsShown) return;
            query.RequestFocus();
            query.SelectAll();
            (query.Context?.GetSystemService(Context.InputMethodService) as InputMethodManager)?.ShowSoftInput(query, ShowFlags.Implicit);
        });
    }

    private void CloseFind()
    {
        if (_findQuery is { } query)
        {
            (query.Context?.GetSystemService(Context.InputMethodService) as InputMethodManager)?.HideSoftInputFromWindow(query.WindowToken, HideSoftInputFlags.None);
            query.ClearFocus();
        }
        ViewModel?.CloseFindCommand.Execute(null);
    }

    bool IKeyShortcutHandler.OnKeyShortcut(Keycode keyCode, KeyEvent keyEvent)
    {
        if (keyCode != Keycode.F || !keyEvent.IsCtrlPressed || keyEvent.IsShiftPressed || keyEvent.IsAltPressed
            || ViewModel is not { } viewModel || viewModel.IsFindShortcutTakenByUser() || !viewModel.CanOpenFind) return false;
        viewModel.OpenFind();
        return true;
    }

    internal MailFindResult Find(string query, MailFindDirection direction)
    {
        if (_messageReader is not { } reader || _disposed) return new MailFindResult(-1, 0);
        var result = reader.Find(query, direction);
        if (result.Count > 0) RevealCurrentMatch();
        return result;
    }

    internal void ClearFind(bool keepSelection)
    {
        if (!_disposed) _messageReader?.ClearFind(keepSelection);
    }

    /// <summary>
    /// The body is as tall as its mail and the page scrolls it, so the renderer's own reveal of the current match moves
    /// nothing on screen: the page scrolls the match into view itself.
    /// </summary>
    private void RevealCurrentMatch()
    {
        if (_mailView is not { Reader: { Finder: { CurrentIndex: >= 0 } finder } reader } mailView) return;
        var bounds = finder.GetMatchBounds(finder.CurrentIndex);
        if (bounds.IsEmpty) return;
        float pageZoom = reader.PageZoom > 0 ? reader.PageZoom : 1;
        float visualZoom = mailView.ZoomFactor / pageZoom;
        float density = mailView.Resources?.DisplayMetrics?.Density ?? 1;
        float scale = reader.ContentScale * visualZoom * density;
        float originY = reader.ContentOrigin.Y * visualZoom * density;
        int margin = (int)(FindMatchMarginDp * density);
        int bottomClearance = _content?.PaddingBottom ?? 0;
        int top = (int)((bounds.Y * scale) + originY);
        int bottom = (int)((bounds.Bottom * scale) + originY);
        mailView.RequestRectangleOnScreen(new global::Android.Graphics.Rect(0, top - margin, mailView.Width, bottom + margin + bottomClearance), true);
    }

    private sealed class FindBackCallback(Action close) : OnBackPressedCallback(false)
    {
        public override void HandleOnBackPressed() => close();
    }
}
