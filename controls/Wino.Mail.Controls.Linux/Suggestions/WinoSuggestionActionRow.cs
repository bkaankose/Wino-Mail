using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.Suggestions;

/// <summary>
/// The reader's row of actions for what the local model is sure it found in a message (Windows MailRenderingPage
/// <c>ReaderSuggestionsBar</c>): a sparkle, one button per action that wraps to the next line, and a close button. It
/// creates nothing; the page runs an action through <see cref="Invoked"/>. It never takes focus by itself.
/// </summary>
public sealed class WinoSuggestionActionRow : IDisposable
{
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
    private readonly Adw.WrapBox _actions = Adw.WrapBox.New();
    private readonly Gtk.Button _dismiss = Gtk.Button.New();
    private readonly List<IDisposable> _subscriptions = [];
    private readonly List<IDisposable> _actionSubscriptions = [];
    private readonly List<string> _labels = [];
    private bool _disposed;

    public WinoSuggestionActionRow()
    {
        WinoLiveObjects.Track(this);
        _root.AddCssClass(WinoCssClass.SuggestionReaderRow);
        _root.SetVisible(false);
        WinoA11y.Label(_root, Translator.ReaderSuggestion_Header);

        var sparkle = WinoIcons.Label(WinoIconGlyph.Sparkle, 14);
        sparkle.AddCssClass("dim-label");
        sparkle.SetValign(Gtk.Align.Start);
        sparkle.SetMarginTop(8);
        sparkle.SetCanTarget(false);

        _actions.SetChildSpacing(8);
        _actions.SetLineSpacing(8);
        _actions.SetHexpand(true);

        _dismiss.SetChild(WinoIcons.Label(WinoIconGlyph.Dismiss, 12));
        _dismiss.AddCssClass("flat");
        _dismiss.AddCssClass("circular");
        _dismiss.SetValign(Gtk.Align.Start);
        WinoA11y.LabelWithTooltip(_dismiss, Translator.ReaderSuggestion_Dismiss);

        _root.Append(sparkle);
        _root.Append(_actions);
        _root.Append(_dismiss);
        _subscriptions.Add(GtkSignals.OnClicked(_dismiss, () => Dismissed?.Invoke()));
    }

    public Gtk.Widget Root => _root;

    public IReadOnlyList<string> Labels => _labels;

    /// <summary>The index of the action the user invoked.</summary>
    public event Action<int>? Invoked;

    /// <summary>The close button: the page hides the row for this message.</summary>
    public event Action? Dismissed;

    /// <summary>Replaces the actions; an empty list hides the row.</summary>
    public void SetActions(IReadOnlyList<(WinoIconGlyph Glyph, string Label)> actions)
    {
        if (_disposed) return;
        foreach (var subscription in _actionSubscriptions) subscription.Dispose();
        _actionSubscriptions.Clear();
        _labels.Clear();
        while (_actions.GetFirstChild() is { } child) _actions.Remove(child);

        for (var index = 0; index < actions.Count; index++)
        {
            var (glyph, label) = actions[index];
            var icon = WinoIcons.Label(glyph, 14);
            icon.SetCanTarget(false);
            var text = Gtk.Label.New(label);
            text.SetEllipsize(Pango.EllipsizeMode.End);
            text.SetMaxWidthChars(40);
            var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
            content.Append(icon);
            content.Append(text);
            var button = Gtk.Button.New();
            button.SetChild(content);
            WinoA11y.Rename(button, label);
            button.SetTooltipText(label);
            var position = index;
            _actionSubscriptions.Add(GtkSignals.OnClicked(button, () => Invoked?.Invoke(position)));
            _actions.Append(button);
            _labels.Add(label);
        }

        _root.SetVisible(actions.Count > 0);
    }

#if DEBUG
    public void DebugInvoke(int index) => Invoked?.Invoke(index);
#endif

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var subscription in _actionSubscriptions) subscription.Dispose();
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _actionSubscriptions.Clear();
        _subscriptions.Clear();
        Invoked = null;
        Dismissed = null;
    }
}
