using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Editor;
using Wino.Mail.Rendering;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail.Compose;

/// <summary>
/// An editor with its HTML source in a monospaced pane beside it, or below it where there is no room for two columns
/// (Windows EngineMailEditorView.Source). The pane exists from the first time the user shows it. Main thread only.
/// </summary>
internal sealed class EditorSourceView : NSView
{
    private const double SideBySideWidth = 640;

    private readonly NSView _editor;
    private EngineMailEditorSession? _session;
    private NSScrollView? _scroll;
    private NSTextView? _text;
    private NSLayoutConstraint[] _constraints = [];
    private bool? _isSideBySide;

    public EditorSourceView(NSView editor)
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        _editor = editor;
        AddSubview(editor);
        Arrange();
    }

    /// <summary>The session raises nothing after it is disposed, so there is no detach.</summary>
    public void Attach(EngineMailEditorSession session)
    {
        _session = session;
        session.StateChanged += (_, state) => ShowSource(state.IsSourceVisible);
        session.SourceChanged += (_, _) =>
        {
            if (IsSourceVisible) _text!.Value = session.Source;
        };
    }

    private bool IsSourceVisible => _scroll is { Hidden: false };

    public override void SetFrameSize(CGSize newSize)
    {
        base.SetFrameSize(newSize);
        if (IsSourceVisible && _isSideBySide != newSize.Width >= SideBySideWidth) Arrange();
    }

    private void ShowSource(bool isVisible)
    {
        if (isVisible == IsSourceVisible || _session is not { } session) return;

        if (_scroll is null) Build(session);
        _scroll!.Hidden = !isVisible;
        Arrange();
        if (!isVisible) return;

        _text!.Value = session.Source;
        Window?.MakeFirstResponder(_text);
    }

    private void Build(EngineMailEditorSession session)
    {
        var text = _text = new NSTextView(new CGRect(0, 0, 200, 200))
        {
            RichText = false,
            AllowsUndo = true,
            Font = NSFont.MonospacedSystemFont(12, NSFontWeight.Regular),
            TextColor = NSColor.Label,
            BackgroundColor = NSColor.TextBackground,
            AutomaticQuoteSubstitutionEnabled = false,
            AutomaticDashSubstitutionEnabled = false,
            AutomaticTextReplacementEnabled = false,
            AutomaticSpellingCorrectionEnabled = false,
            ContinuousSpellCheckingEnabled = false,
            VerticallyResizable = true,
            HorizontallyResizable = false,
            AutoresizingMask = NSViewResizingMask.WidthSizable,
            MaxSize = new CGSize(float.MaxValue, float.MaxValue),
            TextContainerInset = new CGSize(6, 6)
        };
        text.TextContainer!.WidthTracksTextView = true;
        WinoAccessibility.Label(text, Translator.Composer_HtmlSource);
        text.TextDidChange += (_, _) => session.EditSource(text.Value ?? string.Empty);
        text.TextDidEndEditing += (_, _) => session.EndSourceEdit();

        _scroll = new NSScrollView
        {
            HasVerticalScroller = true,
            AutohidesScrollers = true,
            BorderType = NSBorderType.NoBorder,
            DocumentView = text,
            Hidden = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        AddSubview(_scroll);
    }

    private void Arrange()
    {
        NSLayoutConstraint.DeactivateConstraints(_constraints);
        _isSideBySide = Bounds.Width >= SideBySideWidth;
        if (_scroll is not { Hidden: false } scroll)
        {
            _constraints =
            [
                _editor.TopAnchor.ConstraintEqualTo(TopAnchor), _editor.LeadingAnchor.ConstraintEqualTo(LeadingAnchor),
                _editor.TrailingAnchor.ConstraintEqualTo(TrailingAnchor), _editor.BottomAnchor.ConstraintEqualTo(BottomAnchor)
            ];
        }
        else if (_isSideBySide == true)
        {
            _constraints =
            [
                _editor.TopAnchor.ConstraintEqualTo(TopAnchor), _editor.LeadingAnchor.ConstraintEqualTo(LeadingAnchor), _editor.BottomAnchor.ConstraintEqualTo(BottomAnchor),
                scroll.TopAnchor.ConstraintEqualTo(TopAnchor), scroll.LeadingAnchor.ConstraintEqualTo(_editor.TrailingAnchor, 8),
                scroll.TrailingAnchor.ConstraintEqualTo(TrailingAnchor), scroll.BottomAnchor.ConstraintEqualTo(BottomAnchor),
                scroll.WidthAnchor.ConstraintEqualTo(_editor.WidthAnchor)
            ];
        }
        else
        {
            _constraints =
            [
                _editor.TopAnchor.ConstraintEqualTo(TopAnchor), _editor.LeadingAnchor.ConstraintEqualTo(LeadingAnchor), _editor.TrailingAnchor.ConstraintEqualTo(TrailingAnchor),
                scroll.TopAnchor.ConstraintEqualTo(_editor.BottomAnchor, 8), scroll.LeadingAnchor.ConstraintEqualTo(LeadingAnchor),
                scroll.TrailingAnchor.ConstraintEqualTo(TrailingAnchor), scroll.BottomAnchor.ConstraintEqualTo(BottomAnchor),
                scroll.HeightAnchor.ConstraintEqualTo(_editor.HeightAnchor)
            ];
        }
        NSLayoutConstraint.ActivateConstraints(_constraints);
    }
}
