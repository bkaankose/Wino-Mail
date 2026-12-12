using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;

namespace Wino.Mail.Linux.Views.Common;

/// <summary>
/// The pills of one <see cref="SuggestionPillSet"/> (Windows SuggestionPillBar) in a <see cref="WinoPillBar"/>. The set
/// updates its pills in place, so a pill that stays keeps its widget and only inserted pills pop in. Each pill's toggle
/// is two-way bound to <see cref="SuggestionPillViewModel.IsApplied"/>.
/// </summary>
internal sealed class SuggestionPillBar : IDisposable
{
    private readonly SuggestionPillSet _source;
    private readonly IDispatcher _dispatcher;
    private readonly Action<Exception> _error;
    private readonly WinoPillBar _bar = new();
    private readonly BindingScope _bindings = new();
    private readonly Dictionary<SuggestionPillViewModel, Entry> _pills = new(ReferenceEqualityComparer.Instance);
    private bool _disposed;

    public SuggestionPillBar(SuggestionPillSet source, IDispatcher dispatcher, Action<Exception> error)
    {
        WinoLiveObjects.Track(this);
        _source = source;
        _dispatcher = dispatcher;
        _error = error;
        var bind = new GtkBinder<SuggestionPillSet>(source, _bindings, dispatcher, error);
        bind.Bind(nameof(SuggestionPillSet.HasPills), static set => set.HasPills, visible => _bar.Visible = visible);
        bind.BindCollection(source.Pills, Sync);
    }

    public Gtk.Widget Root => _bar.Root;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _bindings.Dispose();
        _bar.SetPills(Array.Empty<WinoPill>());
        foreach (var entry in _pills.Values) entry.Dispose();
        _pills.Clear();
    }

#if DEBUG
    internal string Describe()
        => $"visible={_bar.Root.GetVisible()} hasPills={_source.HasPills} | " + string.Join(" | ", _source.Pills.Select(item =>
            $"'{item.Text}' applied={item.IsApplied} toggle={(_pills.TryGetValue(item, out var entry) && entry.Pill.Toggle.GetActive())} [{item.Description}]"));

    internal string Press(int index)
    {
        if (index < 0 || index >= _source.Pills.Count || !_pills.TryGetValue(_source.Pills[index], out var entry)) return "no pill " + index;
        entry.Pill.Toggle.Activate();
        return $"pressed '{entry.Pill.Toggle.GetTooltipText()}'";
    }
#endif

    private void Sync()
    {
        if (_disposed) return;
        var current = new HashSet<SuggestionPillViewModel>(ReferenceEqualityComparer.Instance);
        var ordered = new List<WinoPill>(_source.Pills.Count);
        foreach (var item in _source.Pills)
        {
            if (!current.Add(item)) continue;
            if (!_pills.TryGetValue(item, out var entry))
            {
                entry = new Entry(item, _dispatcher, _error);
                _pills[item] = entry;
            }
            ordered.Add(entry.Pill);
        }

        _bar.SetPills(ordered);

        foreach (var item in _pills.Keys.Where(item => !current.Contains(item)).ToList())
        {
            _pills[item].Dispose();
            _pills.Remove(item);
        }
    }

    private sealed class Entry : IDisposable
    {
        private readonly BindingScope _scope = new();

        public Entry(SuggestionPillViewModel item, IDispatcher dispatcher, Action<Exception> error)
        {
            Pill = new WinoPill(item.Text, item.Description);
            new GtkBinder<SuggestionPillViewModel>(item, _scope, dispatcher, error)
                .BindActive(Pill.Toggle, nameof(SuggestionPillViewModel.IsApplied), static pill => pill.IsApplied, static (pill, value) => pill.IsApplied = value);
        }

        public WinoPill Pill { get; }

        public void Dispose()
        {
            _scope.Dispose();
            Pill.Dispose();
        }
    }
}
