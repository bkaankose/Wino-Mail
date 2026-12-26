using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;

namespace Wino.Mail.Controls.Core;

/// <summary>
/// Projects a flat source into contiguous single/thread row blocks and groups.
/// It is UI-framework independent and preserves expanded thread identity.
/// </summary>
public sealed partial class MailListProjection : IDisposable
{
    private readonly ObservableCollection<MailListGroup> _groups = [];
    private readonly Dictionary<Guid, MailListRow> _rowsByItemId = [];
    private readonly Dictionary<string, MailListThread> _threadsByKey = new(StringComparer.Ordinal);
    private readonly HashSet<string> _expandedThreadKeys = new(StringComparer.Ordinal);
    private readonly HashSet<IMailListSourceItem> _subscribedItems =
        new(ReferenceEqualityComparer.Instance);
    private IMailListCollection _source;
    private MailListProjectionOptions _options;
    private bool _isDisposed;
    private bool _isRebuildPending;
    private bool _isHardResetPending;
    private DateTime _referenceDay;

    public MailListProjection(
        IMailListCollection source,
        MailListProjectionOptions? options = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _options = options ?? new MailListProjectionOptions();
        Attach();
        Rebuild();
    }

    public event EventHandler? ProjectionChanging;

    public event EventHandler? ProjectionChanged;

    public event EventHandler<ThreadExpansionChangedEventArgs>? ThreadExpansionChanged;

    /// <summary>
    /// Raised immediately before every group is replaced wholesale. A host that binds the
    /// groups can detach here so the swap costs one items refresh instead of one per group.
    /// </summary>
    public event EventHandler? GroupsResetting;

    /// <summary>Raised after a wholesale group replacement completes.</summary>
    public event EventHandler? GroupsReset;

    public ObservableCollection<MailListGroup> Groups => _groups;

    public IReadOnlyCollection<string> ExpandedThreadKeys => _expandedThreadKeys;

    public IEnumerable<MailListRow> Rows => _groups.SelectMany(static group => group);

    /// <summary>
    /// Number of projected rows. Maintained as rows are published so callers on hot paths
    /// (container realization, phasing) never enumerate every group to count.
    /// </summary>
    public int RowCount { get; private set; }

    public IEnumerable<IMailListSourceItem> Items => _source;

    public IEnumerable<MailListThread> Threads => _threadsByKey.Values;

    public void SetOptions(MailListProjectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (_options == options)
        {
            return;
        }

        _options = options;
        Rebuild();
    }

    public bool IsThreadExpanded(string threadKey) => _expandedThreadKeys.Contains(threadKey);

    public MailListRow? FindRow(Guid stableId) =>
        _rowsByItemId.TryGetValue(stableId, out var row) ? row : null;

    public IMailListSourceItem? FindItem(Guid stableId) =>
        _source.TryGetItem(stableId, out var item) ? item : null;

    public MailListThread? FindThread(string threadKey) =>
        _threadsByKey.TryGetValue(threadKey, out var thread) ? thread : null;

    public MailListThread? GetThreadForItem(Guid stableId)
    {
        var item = FindItem(stableId);
        return item?.ThreadKey is { Length: > 0 } key ? FindThread(key) : null;
    }

    /// <summary>
    /// The head row of a thread. <see cref="FindRow"/> cannot give it for an expanded thread,
    /// because the representative mail then maps to its child row.
    /// </summary>
    public MailListRow? FindThreadHead(string threadKey) =>
        Rows.FirstOrDefault(row => row.IsThreadHead && string.Equals(row.ThreadKey, threadKey, StringComparison.Ordinal));

    public int GetVisibleRowIndex(MailListRow row)
    {
        var index = 0;
        foreach (var group in _groups)
        {
            var localIndex = group.IndexOf(row);
            if (localIndex >= 0)
            {
                return index + localIndex;
            }

            index += group.Count;
        }

        return -1;
    }

    /// <summary>
    /// Returns the row at a position in visible order, counting across groups, or
    /// <see langword="null"/> when the index is outside the projected rows.
    /// </summary>
    public MailListRow? GetRowAtVisibleIndex(int index)
    {
        if (index < 0)
        {
            return null;
        }

        foreach (var group in _groups)
        {
            if (index < group.Count)
            {
                return group[index];
            }

            index -= group.Count;
        }

        return null;
    }

    public IMailListSourceItem? GetAdjacentVisibleItem(Guid stableId, int offset = 1)
    {
        if (offset == 0)
        {
            return FindItem(stableId);
        }

        if (FindRow(stableId) is not { } row)
        {
            return null;
        }

        var index = GetVisibleRowIndex(row);
        return index < 0 ? null : GetRowAtVisibleIndex(index + offset)?.SourceItem;
    }

    public void ExpandThread(string threadKey, bool collapseOtherThreads = true)
    {
        if (!_threadsByKey.TryGetValue(threadKey, out var thread) ||
            thread.Count < 2 ||
            !_expandedThreadKeys.Add(threadKey))
        {
            return;
        }

        var collapsed = collapseOtherThreads
            ? _expandedThreadKeys
                .Where(key => !string.Equals(key, threadKey, StringComparison.Ordinal))
                .ToArray()
            : [];
        foreach (var key in collapsed)
        {
            _expandedThreadKeys.Remove(key);
        }

        ProjectionChanging?.Invoke(this, EventArgs.Empty);
        foreach (var key in collapsed)
        {
            SetThreadExpansion(_threadsByKey[key], false);
        }

        SetThreadExpansion(thread, true);
        ProjectionChanged?.Invoke(this, EventArgs.Empty);

        foreach (var key in collapsed)
        {
            ThreadExpansionChanged?.Invoke(this, new(key, false));
        }

        ThreadExpansionChanged?.Invoke(this, new(threadKey, true));
    }

    public void CollapseThread(string threadKey)
    {
        if (!_threadsByKey.TryGetValue(threadKey, out var thread) ||
            !_expandedThreadKeys.Remove(threadKey))
        {
            return;
        }

        ProjectionChanging?.Invoke(this, EventArgs.Empty);
        SetThreadExpansion(thread, false);
        ProjectionChanged?.Invoke(this, EventArgs.Empty);
        ThreadExpansionChanged?.Invoke(this, new(threadKey, false));
    }

    private void SetThreadExpansion(MailListThread thread, bool isExpanded)
    {
        foreach (var group in _groups)
        {
            var headIndex = -1;
            for (var index = 0; index < group.Count; index++)
            {
                if (group[index].IsThreadHead &&
                    ReferenceEquals(group[index].Thread, thread))
                {
                    headIndex = index;
                    break;
                }
            }

            if (headIndex < 0)
            {
                continue;
            }

            thread.IsExpanded = isExpanded;
            group[headIndex].NotifyExpansionChanged();
            if (isExpanded)
            {
                var insertIndex = headIndex + 1;
                foreach (var item in thread.Items)
                {
                    var child = MailListRow.ThreadChild(thread, item);
                    group.Insert(insertIndex++, child);
                    _rowsByItemId[item.StableId] = child;
                }
            }
            else
            {
                while (headIndex + 1 < group.Count &&
                       group[headIndex + 1] is
                       {
                           IsThreadChild: true,
                           Thread: { } childThread,
                       } &&
                       ReferenceEquals(childThread, thread))
                {
                    var child = group[headIndex + 1];
                    group.RemoveAt(headIndex + 1);
                    _rowsByItemId.Remove(child.SourceItem.StableId);
                }

                _rowsByItemId[thread.RepresentativeItem.StableId] = group[headIndex];
            }

            RefreshRowCount();
            return;
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        Detach();
    }

    private void Attach()
    {
        _source.CollectionChanged += SourceCollectionChanged;
        _source.BatchUpdateCompleted += SourceBatchUpdateCompleted;
        foreach (var item in _source)
        {
            Subscribe(item);
        }
    }

    private void Detach()
    {
        _source.CollectionChanged -= SourceCollectionChanged;
        _source.BatchUpdateCompleted -= SourceBatchUpdateCompleted;
        foreach (var item in _subscribedItems.ToArray())
        {
            Unsubscribe(item);
        }
    }

    private void SourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isDisposed)
        {
            return;
        }

        if (e.OldItems is not null)
        {
            foreach (IMailListSourceItem item in e.OldItems)
            {
                Unsubscribe(item);
            }
        }

        if (e.NewItems is not null)
        {
            foreach (IMailListSourceItem item in e.NewItems)
            {
                Subscribe(item);
            }
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var item in _subscribedItems.ToArray())
            {
                Unsubscribe(item);
            }

            foreach (var item in _source)
            {
                Subscribe(item);
            }

            // A reset replaces the identity set outright, so no existing row survives.
            // The next rebuild can publish new groups wholesale instead of reconciling.
            _isHardResetPending = true;
        }

        RequestRebuild();
    }

    private void ItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName is nameof(IMailListSourceItem.ThreadKey)
                or nameof(IMailListSourceItem.DateSortKey)
                or nameof(IMailListSourceItem.NameSortKey)
                or nameof(IMailListSourceItem.IsPinned)
                or nameof(IMailListSourceItem.IsBackFromSnooze)
            || (_options.IsFlaggedFirst && e.PropertyName == nameof(IMailListSourceItem.IsFlagged)))
        {
            RequestRebuild();
        }
    }

    private void SourceBatchUpdateCompleted(object? sender, EventArgs e)
    {
        if (_isDisposed || !_isRebuildPending)
        {
            return;
        }

        _isRebuildPending = false;
        Rebuild();
    }

    private void RequestRebuild()
    {
        if (_source.IsBatchUpdating)
        {
            _isRebuildPending = true;
            return;
        }

        _isRebuildPending = false;
        Rebuild();
    }

    private void Rebuild()
    {
        MailListLoadTrace.MarkCurrent(MailListLoadStage.ProjectionRebuildStarted);
        ProjectionChanging?.Invoke(this, EventArgs.Empty);
        RebuildCore();
        ProjectionChanged?.Invoke(this, EventArgs.Empty);

        if (MailListLoadTrace.Current is { } trace)
        {
            trace.RowCount = RowCount;
            trace.Mark(MailListLoadStage.ProjectionRebuildCompleted);
        }
    }

    private void RebuildCore()
    {
        var isHardReset = _isHardResetPending;
        _isHardResetPending = false;
        _referenceDay = (_options.ReferenceDate ?? DateTime.Today).Date;

        var sourceItems = _source.ToArray();
        var existingRows = isHardReset
            ? new Dictionary<RowIdentity, MailListRow>()
            : Rows
                .GroupBy(GetRowIdentity)
                .ToDictionary(
                    static group => group.Key,
                    static group => group.First());
        var existingThreads = new Dictionary<string, MailListThread>(
            _threadsByKey,
            StringComparer.Ordinal);
        var rebuiltThreads = new Dictionary<string, MailListThread>(
            StringComparer.Ordinal);
        var blocks = CreateBlocks(
                sourceItems,
                existingRows,
                existingThreads,
                rebuiltThreads)
            .OrderBy(
                static block => block,
                Comparer<RowBlock>.Create(CompareBlocks))
            .ToList();

        _threadsByKey.Clear();
        foreach (var (key, thread) in rebuiltThreads)
        {
            _threadsByKey.Add(key, thread);
        }

        _expandedThreadKeys.RemoveWhere(key => !_threadsByKey.ContainsKey(key));
        var desiredGroups = blocks
            .GroupBy(GetGroupKey)
            .Select(group => new DesiredGroup(
                group.Key,
                group.SelectMany(static block => block.Rows).ToArray()))
            .ToArray();

        foreach (var group in desiredGroups)
        {
            var namesDay = group.Key is MailListProjectionGroupKey { NamesDay: true };
            foreach (var row in group.Rows)
            {
                row.SetDayInGroupHeader(namesDay);
            }
        }

        if (isHardReset)
        {
            ResetGroups(desiredGroups);
        }
        else
        {
            ReconcileGroups(desiredGroups);
        }

        _rowsByItemId.Clear();
        foreach (var row in Rows)
        {
            _rowsByItemId[row.SourceItem.StableId] = row;
        }

        RefreshRowCount();
    }

    /// <summary>
    /// Publishes an entirely new set of groups in one swap. Used when no existing row can be
    /// reused, where reconciling would emit one collection change per row for no benefit.
    /// </summary>
    private void ResetGroups(IReadOnlyList<DesiredGroup> desiredGroups)
    {
        GroupsResetting?.Invoke(this, EventArgs.Empty);

        _groups.Clear();
        foreach (var desiredGroup in desiredGroups)
        {
            _groups.Add(new MailListGroup(desiredGroup.Key, desiredGroup.Rows));
        }

        GroupsReset?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshRowCount()
    {
        var count = 0;
        foreach (var group in _groups)
        {
            count += group.Count;
        }

        RowCount = count;
    }

    private IEnumerable<RowBlock> CreateBlocks(
        IReadOnlyList<IMailListSourceItem> items,
        IReadOnlyDictionary<RowIdentity, MailListRow> existingRows,
        IReadOnlyDictionary<string, MailListThread> existingThreads,
        IDictionary<string, MailListThread> rebuiltThreads)
    {
        var consumed = new HashSet<Guid>();
        var threadItemsByKey = items
            .Where(item => !string.IsNullOrWhiteSpace(item.ThreadKey))
            .GroupBy(item => item.ThreadKey!, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(item => item.DateSortKey).ToArray(),
                StringComparer.Ordinal);

        foreach (var item in items)
        {
            if (!consumed.Add(item.StableId))
            {
                continue;
            }

            if (!_options.IsThreadingEnabled || string.IsNullOrWhiteSpace(item.ThreadKey))
            {
                yield return RowBlock.ForSingle(
                    item,
                    GetOrCreateRow(
                        existingRows,
                        new(MailListRowKind.Single, item.StableId),
                        item,
                        null));
                continue;
            }

            var threadItems = threadItemsByKey[item.ThreadKey!];
            foreach (var threadItem in threadItems)
            {
                consumed.Add(threadItem.StableId);
            }

            if (threadItems.Length == 1)
            {
                yield return RowBlock.ForSingle(
                    threadItems[0],
                    GetOrCreateRow(
                        existingRows,
                        new(MailListRowKind.Single, threadItems[0].StableId),
                        threadItems[0],
                        null));
                continue;
            }

            if (_options.ThreadMessageOrder == ThreadMessageOrder.NewestFirst)
            {
                Array.Reverse(threadItems);
            }

            var threadKey = item.ThreadKey!;
            MailListThread thread;
            var leavesChanged = false;
            if (existingThreads.TryGetValue(threadKey, out var existingThread))
            {
                // Keep the thread instance so surviving rows keep their identity. Only the
                // rows whose source item changed (a removed leaf, a new representative) are
                // replaced below.
                thread = existingThread;
                if (!existingThread.Items.SequenceEqual(threadItems))
                {
                    existingThread.ReplaceItems(threadItems);
                    leavesChanged = true;
                }
            }
            else
            {
                thread = new MailListThread(threadKey, threadItems);
            }

            thread.IsExpanded = _expandedThreadKeys.Contains(threadKey);
            rebuiltThreads.Add(thread.Key, thread);

            var headIdentity = new RowIdentity(MailListRowKind.ThreadHead, thread.RepresentativeItem.StableId);
            var head = GetOrCreateRow(existingRows, headIdentity, thread.RepresentativeItem, thread);
            if (leavesChanged && existingRows.TryGetValue(headIdentity, out var existingHead) && ReferenceEquals(existingHead, head))
            {
                head.NotifyThreadChanged();
            }

            var rows = new List<MailListRow> { head };
            if (thread.IsExpanded)
            {
                foreach (var threadItem in thread.Items)
                {
                    var childIdentity = new RowIdentity(MailListRowKind.ThreadChild, threadItem.StableId);
                    var child = GetOrCreateRow(existingRows, childIdentity, threadItem, thread);

                    // A child row shows its date against the thread's newest mail, which a new leaf can change.
                    if (leavesChanged && existingRows.TryGetValue(childIdentity, out var existingChild) && ReferenceEquals(existingChild, child))
                    {
                        child.NotifyThreadChanged();
                    }

                    rows.Add(child);
                }
            }

            yield return new RowBlock(
                thread.RepresentativeItem,
                rows,
                threadItems.Max(static threadItem => threadItem.DateSortKey),
                threadItems.Any(static threadItem => threadItem.IsPinned),
                threadItems.Any(static threadItem => threadItem.IsBackFromSnooze),
                threadItems.Any(static threadItem => threadItem.IsFlagged));
        }
    }

    private int CompareBlocks(RowBlock left, RowBlock right)
    {
        var backFromSnooze = right.IsBackFromSnooze.CompareTo(left.IsBackFromSnooze);
        if (backFromSnooze != 0)
        {
            return backFromSnooze;
        }

        if (_options.IsPinnedFirst)
        {
            var pinned = right.IsPinned.CompareTo(left.IsPinned);
            if (pinned != 0)
            {
                return pinned;
            }
        }

        if (_options.IsFlaggedFirst)
        {
            var flagged = right.IsFlagged.CompareTo(left.IsFlagged);
            if (flagged != 0)
            {
                return flagged;
            }
        }

        return _options.SortMode switch
        {
            MailListSortMode.Name => StringComparer.CurrentCultureIgnoreCase.Compare(
                left.Representative.NameSortKey,
                right.Representative.NameSortKey),
            MailListSortMode.None => 0,
            _ => right.DateSortKey.CompareTo(left.DateSortKey),
        };
    }

    private object GetGroupKey(RowBlock block)
    {
        if (_options.GroupMode == MailListGroupMode.None)
        {
            return string.Empty;
        }

        if (block.IsBackFromSnooze)
        {
            return new MailListProjectionGroupKey(false, null, IsBackFromSnooze: true);
        }

        if (_options.IsPinnedFirst && block.IsPinned)
        {
            return new MailListProjectionGroupKey(true, null);
        }

        if (_options.IsFlaggedFirst && block.IsFlagged)
        {
            return new MailListProjectionGroupKey(false, null, IsFlagged: true);
        }

        object value = _options.GroupMode switch
        {
            MailListGroupMode.Name =>
                string.IsNullOrWhiteSpace(block.Representative.NameSortKey)
                    ? "#"
                    : block.Representative.NameSortKey[..1].ToUpper(CultureInfo.CurrentCulture),
            MailListGroupMode.DayGroups => MailListDateBuckets.For(block.DateSortKey.LocalDateTime.Date, _referenceDay),
            _ => block.DateSortKey.LocalDateTime.Date,
        };
        return new MailListProjectionGroupKey(false, value);
    }

    private void ReconcileGroups(IReadOnlyList<DesiredGroup> desiredGroups)
    {
        var existingGroupsByKey = new Dictionary<object, MailListGroup>(_groups.Count);
        foreach (var group in _groups)
        {
            existingGroupsByKey.TryAdd(group.Key, group);
        }

        var targetGroups = new List<MailListGroup>(desiredGroups.Count);
        var targetGroupSet = new HashSet<MailListGroup>();
        foreach (var desiredGroup in desiredGroups)
        {
            var targetGroup = existingGroupsByKey.TryGetValue(desiredGroup.Key, out var existingGroup)
                ? existingGroup
                : new MailListGroup(desiredGroup.Key, []);
            targetGroups.Add(targetGroup);
            targetGroupSet.Add(targetGroup);
        }

        for (var index = _groups.Count - 1; index >= 0; index--)
        {
            if (!targetGroupSet.Contains(_groups[index]))
            {
                _groups.RemoveAt(index);
            }
        }

        for (var index = 0; index < targetGroups.Count; index++)
        {
            var target = targetGroups[index];
            var currentIndex = _groups.IndexOf(target);
            if (currentIndex < 0)
            {
                _groups.Insert(index, target);
            }
            else if (currentIndex != index)
            {
                _groups.Move(currentIndex, index);
            }
        }

        var targetGroupByRow = desiredGroups
            .SelectMany((desiredGroup, index) =>
                desiredGroup.Rows.Select(row => (Row: row, Group: targetGroups[index])))
            .ToDictionary(static pair => pair.Row, static pair => pair.Group);
        foreach (var group in targetGroups)
        {
            for (var index = group.Count - 1; index >= 0; index--)
            {
                if (!targetGroupByRow.TryGetValue(group[index], out var targetGroup) ||
                    !ReferenceEquals(group, targetGroup))
                {
                    group.RemoveAt(index);
                }
            }
        }

        for (var index = 0; index < desiredGroups.Count; index++)
        {
            ReconcileRows(targetGroups[index], desiredGroups[index].Rows);
        }
    }

    private static void ReconcileRows(
        MailListGroup group,
        IReadOnlyList<MailListRow> desiredRows)
    {
        // Rows that are already in position take the reference check and cost nothing.
        // A full rebuild, where nothing matches, goes through ResetGroups instead of here.
        for (var index = 0; index < desiredRows.Count; index++)
        {
            var desiredRow = desiredRows[index];
            if (index < group.Count && ReferenceEquals(group[index], desiredRow))
            {
                continue;
            }

            var currentIndex = group.IndexOf(desiredRow);
            if (currentIndex < 0)
            {
                group.Insert(index, desiredRow);
            }
            else
            {
                group.Move(currentIndex, index);
            }
        }

        while (group.Count > desiredRows.Count)
        {
            group.RemoveAt(group.Count - 1);
        }
    }

    private static MailListRow GetOrCreateRow(
        IReadOnlyDictionary<RowIdentity, MailListRow> existingRows,
        RowIdentity identity,
        IMailListSourceItem item,
        MailListThread? thread)
    {
        if (existingRows.TryGetValue(identity, out var existingRow) &&
            ReferenceEquals(existingRow.SourceItem, item) &&
            ReferenceEquals(existingRow.Thread, thread))
        {
            return existingRow;
        }

        return identity.Kind switch
        {
            MailListRowKind.ThreadHead => MailListRow.ThreadHead(thread!),
            MailListRowKind.ThreadChild => MailListRow.ThreadChild(thread!, item),
            _ => MailListRow.Single(item),
        };
    }

    private static RowIdentity GetRowIdentity(MailListRow row) =>
        new(row.Kind, row.SourceItem.StableId);

    private sealed record RowBlock(
        IMailListSourceItem Representative,
        IReadOnlyList<MailListRow> Rows,
        DateTimeOffset DateSortKey,
        bool IsPinned,
        bool IsBackFromSnooze,
        bool IsFlagged)
    {
        public static RowBlock ForSingle(IMailListSourceItem item, MailListRow row) =>
            new(item, (MailListRow[])[row], item.DateSortKey, item.IsPinned, item.IsBackFromSnooze, item.IsFlagged);
    }

    private sealed record DesiredGroup(object Key, IReadOnlyList<MailListRow> Rows);

    private readonly record struct RowIdentity(MailListRowKind Kind, Guid StableId);

    private void Subscribe(IMailListSourceItem item)
    {
        if (_subscribedItems.Add(item))
        {
            item.PropertyChanged += ItemPropertyChanged;
        }
    }

    private void Unsubscribe(IMailListSourceItem item)
    {
        if (_subscribedItems.Remove(item))
        {
            item.PropertyChanged -= ItemPropertyChanged;
        }
    }
}
