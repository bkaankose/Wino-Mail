using Wino.Core.Domain.Interfaces;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux.Lists;

namespace Wino.Mail.Linux.Views.PersonHub;

/// <summary>
/// A short list of the person hub (at most a few dozen rows) as a vertical box that follows its source collection:
/// <see cref="ObservableListModel{T}"/> coalesces the changes into splices and only the spliced rows are built or
/// dropped, so a gathering update never rebuilds the rows that stayed. Each row's bindings live in a scope of its own.
/// </summary>
internal sealed class PersonHubRowList<T> : IDisposable where T : class
{
    private readonly ObservableListModel<T> _model;
    private readonly Func<T, BindingScope, Gtk.Widget> _create;
    private readonly Gtk.Box _box;
    private readonly List<(Gtk.Widget Root, BindingScope Scope)> _rows = [];
    private bool _disposed;

    public PersonHubRowList(IReadOnlyList<T> source, Func<T, BindingScope, Gtk.Widget> create, IDispatcher dispatcher, Action<Exception> error, int spacing = 0)
    {
        _create = create;
        _box = Gtk.Box.New(Gtk.Orientation.Vertical, spacing);
        _model = new ObservableListModel<T>(dispatcher, error);
        _model.Changed += Apply;
        _model.Attach(source);
    }

    public Gtk.Box Root => _box;

    public int Count => _rows.Count;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _model.Changed -= Apply;
        _model.Dispose();
        foreach (var row in _rows) row.Scope.Dispose();
        _rows.Clear();
        while (_box.GetFirstChild() is { } child) _box.Remove(child);
    }

    private void Apply(ListChange change)
    {
        if (_disposed) return;
        for (var index = 0; index < change.Removed && change.Position < _rows.Count; index++)
        {
            var row = _rows[change.Position];
            _rows.RemoveAt(change.Position);
            row.Scope.Dispose();
            _box.Remove(row.Root);
        }
        var previous = change.Position == 0 ? null : _rows[change.Position - 1].Root;
        for (var offset = 0; offset < change.Added; offset++)
        {
            var scope = new BindingScope();
            var root = _create(_model[change.Position + offset], scope);
            _box.InsertChildAfter(root, previous);
            _rows.Insert(change.Position + offset, (root, scope));
            previous = root;
        }
    }
}
