using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.Common;

/// <summary>
/// A wrapping row of <see cref="WinoPill"/>s (Windows SuggestionPillBar). The owner creates one pill per item and hands
/// the bar the full ordered list; pills already shown keep their widget and only new ones pop in, one stagger step
/// apart, unless the system turned animations off.
/// </summary>
public sealed class WinoPillBar
{
    private readonly Adw.WrapBox _root = Adw.WrapBox.New();
    private readonly List<WinoPill> _shown = [];

    public WinoPillBar()
    {
        _root.AddCssClass(WinoCssClass.SuggestionPillBar);
        _root.SetChildSpacing(6);
        _root.SetLineSpacing(6);
        _root.SetHalign(Gtk.Align.Fill);
        _root.SetVisible(false);
    }

    public Gtk.Widget Root => _root;

    /// <summary>Shows exactly <paramref name="pills"/> in this order; pills not listed are removed but not disposed.</summary>
    public void SetPills(IReadOnlyList<WinoPill> pills)
    {
        for (var i = _shown.Count - 1; i >= 0; i--)
        {
            if (Contains(pills, _shown[i])) continue;
            _root.Remove(_shown[i].Root);
            _shown.RemoveAt(i);
        }

        var animate = AnimationsEnabled(_root);
        var stagger = 0;
        Gtk.Widget? previous = null;
        foreach (var pill in pills)
        {
            if (_shown.Contains(pill))
            {
                _root.ReorderChildAfter(pill.Root, previous);
            }
            else
            {
                _root.InsertChildAfter(pill.Root, previous);
                _shown.Add(pill);
                if (animate) pill.PlayEntrance(stagger++);
            }
            previous = pill.Root;
        }
    }

    public bool Visible
    {
        set => _root.SetVisible(value);
    }

    private static bool AnimationsEnabled(Gtk.Widget widget)
        => (Gtk.Settings.GetForDisplay(widget.GetDisplay()) ?? Gtk.Settings.GetDefault())?.GtkEnableAnimations != false;

    private static bool Contains(IReadOnlyList<WinoPill> pills, WinoPill pill) => IndexOf(pills, pill) >= 0;

    private static int IndexOf(IReadOnlyList<WinoPill> pills, WinoPill pill)
    {
        for (var i = 0; i < pills.Count; i++)
            if (ReferenceEquals(pills[i], pill)) return i;
        return -1;
    }
}
