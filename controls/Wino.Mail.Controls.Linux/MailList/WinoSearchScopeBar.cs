using Wino.Core.Domain.Enums;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.MailList;

/// <summary>A tag of the scope bar: one filter or one word the search understood. <see cref="RemoveLabel"/> names its remove button.</summary>
public readonly record struct WinoSearchTag(int Tag, string Text, string RemoveLabel);

/// <summary>
/// The bar above a searched mail list: the result status, the scope and Done on line 1; the filters in use as quiet tags
/// and Clear all on line 2. Where the search looks (Local, Online, Smart) is chosen in the search field. Both lines wrap, so
/// the bar never widens the narrowest mail list pane. Setters raise no events; the page is the source of truth and
/// re-applies state after each search.
/// </summary>
public sealed class WinoSearchScopeBar : IDisposable
{
    private readonly Gtk.Box _root;
    private readonly Gtk.DropDown _scope;
    private readonly Gtk.Label _status;
    private readonly Adw.WrapBox _tags;
    private readonly Gtk.Button _clearAll;
    private readonly List<TagSlot> _slots = [];
    private readonly List<IDisposable> _subscriptions = [];
    private string[] _scopeTitles = [];
    private bool _updating;
    private bool _disposed;

    public WinoSearchScopeBar(string scopeLabel, string doneTitle)
    {
        WinoLiveObjects.Track(this);
        _root = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        _root.AddCssClass(WinoCssClass.SearchScopeBar);

        _status = Gtk.Label.New(string.Empty);
        _status.AddCssClass("caption");
        _status.AddCssClass("dim-label");
        _status.SetValign(Gtk.Align.Center);
        _status.SetVisible(false);

        _scope = Gtk.DropDown.New(Gtk.StringList.New([]), null);
        _scope.AddCssClass("flat");
        _scope.SetValign(Gtk.Align.Center);
        _scope.SetHexpand(false);
        WinoA11y.Label(_scope, scopeLabel);

        var done = Gtk.Button.NewWithLabel(doneTitle);
        done.AddCssClass("flat");
        done.SetValign(Gtk.Align.Center);

        var line1 = Adw.WrapBox.New();
        line1.SetChildSpacing(8);
        line1.SetLineSpacing(4);
        line1.Append(_status);
        line1.Append(_scope);
        line1.Append(done);

        _clearAll = Gtk.Button.NewWithLabel(string.Empty);
        _clearAll.AddCssClass("flat");
        _clearAll.AddCssClass(WinoCssClass.SearchTagsClear);

        _tags = Adw.WrapBox.New();
        _tags.SetChildSpacing(4);
        _tags.SetLineSpacing(4);
        _tags.Append(_clearAll);
        _tags.SetVisible(false);

        _root.Append(line1);
        _root.Append(_tags);

        _subscriptions.Add(GtkSignals.OnNotify(_scope, "selected", () =>
        {
            if (!_updating) ScopeChanged?.Invoke((int)_scope.GetSelected());
        }));
        _subscriptions.Add(GtkSignals.OnClicked(done, () => DoneClicked?.Invoke()));
        _subscriptions.Add(GtkSignals.OnClicked(_clearAll, () => ClearAllClicked?.Invoke()));
    }

    /// <summary>Hidden by the owner while no search is active.</summary>
    public Gtk.Widget Root => _root;

    /// <summary>Off where a search covers one fixed set of folders: a virtual folder, and a question (Smart), which covers the whole mailbox.</summary>
    public void SetScopeVisible(bool visible) => _scope.SetVisible(visible);

    public bool IsScopeVisible => _scope.GetVisible();

    /// <summary>An index into the titles of <see cref="SetScopes"/>.</summary>
    public event Action<int>? ScopeChanged;

    public event Action? DoneClicked;

    public event Action<WinoSearchTag>? TagRemoved;

    /// <summary>The page also clears the filters its tags do not show, so it hears of every click.</summary>
    public event Action? ClearAllClicked;

    public int SelectedScope => (int)_scope.GetSelected();

    public string StatusText => _status.GetText();

    /// <summary>The shown tags, in order.</summary>
    public WinoSearchTag[] Tags => [.. _slots.Where(static slot => slot.Root.GetVisible()).Select(static slot => slot.Tag)];

    public bool IsClearAllVisible => _tags.GetVisible() && _clearAll.GetVisible();

    public void SetScopes(string[] titles, int selectedIndex)
    {
        _updating = true;
        try
        {
            if (!titles.SequenceEqual(_scopeTitles, StringComparer.Ordinal))
            {
                _scopeTitles = titles;
                _scope.SetModel(Gtk.StringList.New(titles));
            }
            if (selectedIndex >= 0 && selectedIndex < titles.Length && _scope.GetSelected() != (uint)selectedIndex) _scope.SetSelected((uint)selectedIndex);
        }
        finally { _updating = false; }
    }

    /// <summary>An empty text hides the label.</summary>
    public void SetStatus(string text)
    {
        if (!string.Equals(_status.GetText(), text, StringComparison.Ordinal)) _status.SetText(text);
        _status.SetVisible(text.Length > 0);
    }

    /// <summary>Without a tag the line is hidden; <paramref name="canClearAll"/> is off when no tag is a filter.</summary>
    public void SetTags(WinoSearchTag[] tags, string clearAllTitle, bool canClearAll)
    {
        if (_slots.Count < tags.Length)
        {
            _tags.Remove(_clearAll);
            while (_slots.Count < tags.Length)
            {
                var slot = new TagSlot(this, tags[_slots.Count].RemoveLabel);
                _slots.Add(slot);
                _tags.Append(slot.Root);
            }
            _tags.Append(_clearAll);
        }
        for (var index = 0; index < _slots.Count; index++)
        {
            if (index < tags.Length) _slots[index].Apply(tags[index]);
            else _slots[index].Root.SetVisible(false);
        }
        if (!string.Equals(_clearAll.GetLabel(), clearAllTitle, StringComparison.Ordinal)) _clearAll.SetLabel(clearAllTitle);
        _clearAll.SetVisible(canClearAll);
        _tags.SetVisible(tags.Length > 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        foreach (var slot in _slots) slot.Dispose();
        _slots.Clear();
        ScopeChanged = null;
        DoneClicked = null;
        TagRemoved = null;
        ClearAllClicked = null;
    }

    private sealed class TagSlot : IDisposable
    {
        private readonly Gtk.Label _text = Gtk.Label.New(string.Empty);
        private readonly Gtk.Button _remove;
        private readonly IDisposable _clicked;

        public TagSlot(WinoSearchScopeBar owner, string removeLabel)
        {
            Root = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
            Root.AddCssClass(WinoCssClass.SearchTag);
            _text.SetEllipsize(Pango.EllipsizeMode.End);
            _text.SetMaxWidthChars(32);
            _remove = WinoIcons.Button(WinoIconGlyph.Dismiss, removeLabel, 9);
            Root.Append(_text);
            Root.Append(_remove);
            _clicked = GtkSignals.OnClicked(_remove, () => owner.TagRemoved?.Invoke(Tag));
        }

        public Gtk.Box Root { get; }

        public WinoSearchTag Tag { get; private set; }

        public void Apply(WinoSearchTag tag)
        {
            Root.SetVisible(true);
            if (tag == Tag) return;
            Tag = tag;
            if (!string.Equals(_text.GetText(), tag.Text, StringComparison.Ordinal)) _text.SetText(tag.Text);
            _text.SetTooltipText(tag.Text);
            WinoA11y.LabelWithTooltip(_remove, tag.RemoveLabel);
        }

        public void Dispose() => _clicked.Dispose();
    }
}
