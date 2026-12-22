using UIKit;
using Wino.Core.Domain;
using Wino.Mail.Rendering;
using Wino.Presentation.UIKit;
using EngineMailView = Wino.Tuval.UIKit.MailView;

namespace Wino.Mail.UIKit.Views.Mail.Compose;

/// <summary>
/// An editor with its HTML source in a monospaced pane beside it, or below it where there is no room for two columns
/// (Windows EngineMailEditorView.Source). The pane exists from the first time the user shows it. Main thread only.
/// </summary>
internal sealed class EditorSourceView : UIStackView
{
    private const double SideBySideWidth = 640;

    private readonly EngineMailView _editor;
    private UITextView? _text;

    public EditorSourceView(EngineMailView editor)
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        Distribution = UIStackViewDistribution.FillEqually;
        Alignment = UIStackViewAlignment.Fill;
        Spacing = 8;
        _editor = editor;
        AddArrangedSubview(editor);
    }

    /// <summary>The session raises nothing after it is disposed, so there is no detach.</summary>
    public void Attach(EngineMailEditorSession session)
    {
        session.StateChanged += (_, state) => ShowSource(session, state.IsSourceVisible);
        session.SourceChanged += (_, _) =>
        {
            if (IsSourceVisible) _text!.Text = session.Source;
        };
    }

    private bool IsSourceVisible => _text is { Hidden: false };

    public override void LayoutSubviews()
    {
        var axis = Bounds.Width >= SideBySideWidth ? UILayoutConstraintAxis.Horizontal : UILayoutConstraintAxis.Vertical;
        if (Axis != axis) Axis = axis;
        base.LayoutSubviews();
    }

    private void ShowSource(EngineMailEditorSession session, bool isVisible)
    {
        if (isVisible == IsSourceVisible) return;

        if (_text is null)
        {
            var text = _text = new UITextView
            {
                Font = UIFont.GetMonospacedSystemFont(13, UIFontWeight.Regular),
                TextColor = WinoStyle.PrimaryText,
                BackgroundColor = UIColor.SecondarySystemBackground,
                AutocapitalizationType = UITextAutocapitalizationType.None,
                AutocorrectionType = UITextAutocorrectionType.No,
                SpellCheckingType = UITextSpellCheckingType.No,
                SmartQuotesType = UITextSmartQuotesType.No,
                SmartDashesType = UITextSmartDashesType.No,
                SmartInsertDeleteType = UITextSmartInsertDeleteType.No,
                Hidden = true
            };
            text.Layer.CornerRadius = (nfloat)WinoStyle.ControlRadius;
            WinoAccessibility.Label(text, Translator.Composer_HtmlSource);
            text.Changed += (_, _) => session.EditSource(text.Text ?? string.Empty);
            text.Ended += (_, _) => session.EndSourceEdit();
            AddArrangedSubview(text);
        }

        _text.Hidden = !isVisible;
        if (!isVisible) return;

        // The format bar stays above the keyboard, so the source can be closed again.
        _text.InputAccessoryView = _editor.InputAccessory;
        _text.Text = session.Source;
        _text.BecomeFirstResponder();
    }
}
