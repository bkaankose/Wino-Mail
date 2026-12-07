using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Android.Views;
using AndroidX.RecyclerView.Widget;

namespace Wino.Mail.Android.Views.PersonHub;

/// <summary>
/// A RecyclerView adapter over one of the person hub's collections. The ViewModel reconciles its collections in place,
/// so each change event becomes the matching notify call and rows are rebound, never rebuilt as a whole. Rows that
/// raise PropertyChanged (read state, busy state) are rebound in place.
/// </summary>
internal sealed class PersonHubListAdapter<T> : RecyclerView.Adapter where T : class
{
    private readonly ObservableCollection<T> _items;
    private readonly int _layout;
    private readonly Action<View, T, int> _bind;
    private readonly Action<View, Func<T?>>? _created;
    private readonly bool _rebindNeighbours;
    private readonly HashSet<INotifyPropertyChanged> _observed = new(ReferenceEqualityComparer.Instance);
    private bool _attached;

    /// <param name="rebindNeighbours">Rebinds every row after a change, for rows that depend on their neighbour (group headers).</param>
    public PersonHubListAdapter(ObservableCollection<T> items, int layout, Action<View, T, int> bind, Action<View, Func<T?>>? created = null, bool rebindNeighbours = false)
    {
        _items = items;
        _layout = layout;
        _bind = bind;
        _created = created;
        _rebindNeighbours = rebindNeighbours;
        HasStableIds = false;
    }

    public IReadOnlyList<T> Items => _items;

    public override int ItemCount => _attached ? _items.Count : 0;

    /// <summary>Starts following the collection. Main thread.</summary>
    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        _items.CollectionChanged += ItemsChanged;
        foreach (var item in _items) Observe(item);
        NotifyDataSetChanged();
    }

    /// <summary>Stops following the collection and its rows.</summary>
    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _items.CollectionChanged -= ItemsChanged;
        foreach (var observed in _observed) observed.PropertyChanged -= RowChanged;
        _observed.Clear();
        NotifyDataSetChanged();
    }

    /// <summary>Rebinds every visible row (a setting that changes how all rows look, such as account names).</summary>
    public void RebindAll()
    {
        if (_attached && _items.Count > 0) NotifyItemRangeChanged(0, _items.Count);
    }

    public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
    {
        var view = LayoutInflater.From(parent.Context)?.Inflate(_layout, parent, false)
            ?? throw new InvalidOperationException("A person hub row did not inflate.");
        var holder = new Holder(view);
        _created?.Invoke(view, () =>
        {
            int position = holder.BindingAdapterPosition;
            return position >= 0 && position < _items.Count ? _items[position] : null;
        });
        return holder;
    }

    public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
    {
        if (position < 0 || position >= _items.Count) return;
        _bind(holder.ItemView, _items[position], position);
    }

    private void ItemsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (!_attached) return;
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Add when args.NewItems is { } added:
                foreach (var item in added.OfType<T>()) Observe(item);
                NotifyItemRangeInserted(args.NewStartingIndex, added.Count);
                break;
            case NotifyCollectionChangedAction.Remove when args.OldItems is { } removed:
                foreach (var item in removed.OfType<T>()) Forget(item);
                NotifyItemRangeRemoved(args.OldStartingIndex, removed.Count);
                break;
            case NotifyCollectionChangedAction.Move:
                NotifyItemMoved(args.OldStartingIndex, args.NewStartingIndex);
                break;
            case NotifyCollectionChangedAction.Replace when args.OldItems is { } previous && args.NewItems is { } next:
                foreach (var item in previous.OfType<T>()) Forget(item);
                foreach (var item in next.OfType<T>()) Observe(item);
                NotifyItemRangeChanged(args.NewStartingIndex, next.Count);
                break;
            default:
                foreach (var observed in _observed) observed.PropertyChanged -= RowChanged;
                _observed.Clear();
                foreach (var item in _items) Observe(item);
                NotifyDataSetChanged();
                return;
        }
        if (_rebindNeighbours) RebindAll();
    }

    private void Observe(T item)
    {
        if (item is INotifyPropertyChanged observable && _observed.Add(observable)) observable.PropertyChanged += RowChanged;
    }

    private void Forget(T item)
    {
        if (item is INotifyPropertyChanged observable && _observed.Remove(observable)) observable.PropertyChanged -= RowChanged;
    }

    private void RowChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is not T item) return;
        if (global::Android.OS.Looper.MyLooper() != global::Android.OS.Looper.MainLooper)
        {
            MainHandler.Post(() => RowChanged(sender, args));
            return;
        }
        if (!_attached) return;
        int index = _items.IndexOf(item);
        if (index >= 0) NotifyItemChanged(index);
    }

    private static readonly global::Android.OS.Handler MainHandler = new(global::Android.OS.Looper.MainLooper!);

    private sealed class Holder(View view) : RecyclerView.ViewHolder(view);
}
