using Wino.Core.Domain;
using Wino.Editor;
using Wino.Mail.Rendering;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Rendering;

/// <summary>
/// An editor with its HTML source in a monospace pane beside it, or below it where there is no room for two columns
/// (Windows <c>EngineMailEditorView.Source</c>). The pane exists from the first time the user shows it. Main thread.
/// </summary>
internal sealed class EditorSourcePane : IDisposable
{
    private const int SideBySideWidth = 640;

    private readonly EngineMailEditorSession _session;
    private readonly Adw.BreakpointBin _root = Adw.BreakpointBin.New();
    private readonly Gtk.Box _layout = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
    private readonly List<IDisposable> _subscriptions = [];
    private Gtk.ScrolledWindow? _scroller;
    private Gtk.TextView? _text;

    public EditorSourcePane(Gtk.Widget editor, EngineMailEditorSession session)
    {
        _session = session;
        _layout.SetHomogeneous(true);
        _layout.Append(editor);
        _root.SetSizeRequest(1, 1);
        _root.SetHexpand(true);
        _root.SetVexpand(true);
        _root.SetChild(_layout);

        var narrow = Adw.Breakpoint.New(Adw.BreakpointCondition.NewLength(Adw.BreakpointConditionLengthType.MaxWidth, SideBySideWidth - 1, Adw.LengthUnit.Px));
        _subscriptions.Add(GtkSignals.Connect<Adw.Breakpoint>(h => narrow.OnApply += h, h => narrow.OnApply -= h, (_, _) => _layout.SetOrientation(Gtk.Orientation.Vertical)));
        _subscriptions.Add(GtkSignals.Connect<Adw.Breakpoint>(h => narrow.OnUnapply += h, h => narrow.OnUnapply -= h, (_, _) => _layout.SetOrientation(Gtk.Orientation.Horizontal)));
        _root.AddBreakpoint(narrow);

        session.StateChanged += Session_StateChanged;
        session.SourceChanged += Session_SourceChanged;
    }

    public Gtk.Widget Root => _root;

    /// <summary>The text field of the pane; null until the user shows it.</summary>
    public Gtk.TextView? TextView => _text;

    private void Session_StateChanged(object? sender, EditorState state)
    {
        if (state.IsSourceVisible == (_scroller?.GetVisible() ?? false)) return;

        if (_scroller is null) Build();
        _scroller!.SetVisible(state.IsSourceVisible);
        if (!state.IsSourceVisible) return;

        ShowSource();
        _text!.GrabFocus();
    }

    private void Session_SourceChanged(object? sender, EventArgs e)
    {
        if (_scroller?.GetVisible() == true) ShowSource();
    }

    private void ShowSource() => _text!.GetBuffer().SetText(_session.Source, -1);

    private void Build()
    {
        var text = _text = Gtk.TextView.New();
        text.SetMonospace(true);
        text.SetWrapMode(Gtk.WrapMode.WordChar);
        text.SetTopMargin(6);
        text.SetBottomMargin(6);
        text.SetLeftMargin(8);
        text.SetRightMargin(8);
        WinoA11y.Label(text, Translator.Composer_HtmlSource);

        var buffer = text.GetBuffer();
        _subscriptions.Add(GtkSignals.Connect<Gtk.TextBuffer>(h => buffer.OnChanged += h, h => buffer.OnChanged -= h, (_, _) =>
        {
            buffer.GetBounds(out var start, out var end);
            _session.EditSource(buffer.GetText(start, end, false));
        }));
        var focus = Gtk.EventControllerFocus.New();
        _subscriptions.Add(GtkSignals.Connect<Gtk.EventControllerFocus>(h => focus.OnLeave += h, h => focus.OnLeave -= h, (_, _) => _session.EndSourceEdit()));
        text.AddController(focus);

        _scroller = Gtk.ScrolledWindow.New();
        _scroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        _scroller.SetVisible(false);
        _scroller.SetChild(text);
        _layout.Append(_scroller);
    }

    public void Dispose()
    {
        _session.StateChanged -= Session_StateChanged;
        _session.SourceChanged -= Session_SourceChanged;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
    }
}
