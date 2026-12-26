using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Editor;
using Wino.Mail.Rendering;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Mail.Compose;

/// <summary>
/// An editor with its HTML source in a monospaced field beside it, or below it where there is no room for two columns
/// (Windows EngineMailEditorView.Source). The field exists from the first time the user shows it.
/// </summary>
internal sealed class EditorSourceLayout : LinearLayout
{
    private const int SideBySideWidth = 640;

    private readonly View _editor;
    private EditText? _text;

    public EditorSourceLayout(Context context, View editor) : base(context)
    {
        _editor = editor;
        Orientation = Orientation.Vertical;
        AddView(editor, new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
    }

    /// <summary>The session raises nothing after it is disposed, so there is no detach.</summary>
    public void Attach(EngineMailEditorSession session, IDispatcher dispatcher)
    {
        session.StateChanged += (_, state) => dispatcher.ExecuteOnUIThread(() => ShowSource(session, state.IsSourceVisible));
        session.SourceChanged += (_, _) => dispatcher.ExecuteOnUIThread(() =>
        {
            if (IsSourceVisible) _text!.Text = session.Source;
        });
    }

    private bool IsSourceVisible => _text?.Visibility == ViewStates.Visible;

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        var density = Resources?.DisplayMetrics?.Density ?? 1;
        var orientation = w / density >= SideBySideWidth ? Orientation.Horizontal : Orientation.Vertical;
        if (orientation != Orientation) Post(() => Arrange(orientation));
    }

    private void Arrange(Orientation orientation)
    {
        Orientation = orientation;
        _editor.LayoutParameters = Half(orientation);
        if (_text is { } text) text.LayoutParameters = Half(orientation);
    }

    private static LayoutParams Half(Orientation orientation) => orientation == Orientation.Horizontal
        ? new LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1)
        : new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1);

    private void ShowSource(EngineMailEditorSession session, bool isVisible)
    {
        if (isVisible == IsSourceVisible) return;

        if (_text is null)
        {
            var text = _text = new EditText(Context)
            {
                InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagNoSuggestions,
                ImeOptions = (ImeAction)ImeFlags.NoFullscreen,
                Gravity = GravityFlags.Top | GravityFlags.Start,
                Typeface = Typeface.Monospace,
                Background = null,
                ContentDescription = Translator.Composer_HtmlSource,
                Visibility = ViewStates.Gone
            };
            text.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13);
            text.SetTextColor(WinoColors.PrimaryText(text.Context!));
            text.AfterTextChanged += (_, _) => session.EditSource(text.Text ?? string.Empty);
            text.FocusChange += (_, args) =>
            {
                if (!args.HasFocus) session.EndSourceEdit();
            };
            AddView(text, Half(Orientation));
        }

        if (isVisible) _text.Text = session.Source;
        _text.Visibility = isVisible ? ViewStates.Visible : ViewStates.Gone;
        if (isVisible) _text.RequestFocus();
    }
}
