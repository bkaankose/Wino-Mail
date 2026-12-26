using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Wino.Mail.Controls.Core;

public sealed record MailListProjectionGroupKey(bool IsPinned, object? Value, bool IsBackFromSnooze = false, bool IsFlagged = false)
{
    /// <summary>True when the header names one day: a date, "Today" or "Yesterday".</summary>
    public bool NamesDay => Value is DateTime or MailListDateBucket.Today or MailListDateBucket.Yesterday;
}

public sealed class MailListThread
{
    private IReadOnlyList<IMailListSourceItem> _items;

    internal MailListThread(string key, IReadOnlyList<IMailListSourceItem> items)
    {
        Key = key;
        _items = items;
    }

    public string Key { get; }

    public IReadOnlyList<IMailListSourceItem> Items => _items;

    public IMailListSourceItem RepresentativeItem => _items[0];

    public int Count => _items.Count;

    public bool IsExpanded { get; internal set; }

    /// <summary>
    /// Updates the ordered leaves in place so rows that reference this thread keep their
    /// identity when a leaf is added or removed. The list host anchors the viewport and the
    /// native selection on row instances, so replacing the thread would replace every row.
    /// </summary>
    internal void ReplaceItems(IReadOnlyList<IMailListSourceItem> items) => _items = items;
}

public sealed partial class MailListRow : INotifyPropertyChanged
{
    private MailListRow(
        MailListRowKind kind,
        IMailListSourceItem sourceItem,
        MailListThread? thread)
    {
        Kind = kind;
        SourceItem = sourceItem;
        Thread = thread;
    }

    public MailListRowKind Kind { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IMailListSourceItem SourceItem { get; }

    public MailListThread? Thread { get; }

    public string ThreadKey => Thread?.Key ?? SourceItem.ThreadKey ?? SourceItem.StableId.ToString("N");

    public bool IsThreadHead => Kind == MailListRowKind.ThreadHead;

    public bool IsThreadChild => Kind == MailListRowKind.ThreadChild;

    public bool IsExpanded => Thread?.IsExpanded == true;

    /// <summary>
    /// True while the row is under a group header that names one day, so the row's time alone says when the
    /// mail arrived. False without group headers and under headers such as "Pinned", "Last week" or a letter.
    /// </summary>
    public bool IsDayInGroupHeader { get; private set; }

    public IReadOnlyList<IMailListSourceItem> LeafItems =>
        IsThreadHead && Thread is not null
            ? Thread.Items
            : (IMailListSourceItem[])[SourceItem];

    public static MailListRow Single(IMailListSourceItem item) =>
        new(MailListRowKind.Single, item, null);

    public static MailListRow ThreadHead(MailListThread thread) =>
        new(MailListRowKind.ThreadHead, thread.RepresentativeItem, thread);

    public static MailListRow ThreadChild(MailListThread thread, IMailListSourceItem item) =>
        new(MailListRowKind.ThreadChild, item, thread);

    internal void SetDayInGroupHeader(bool value)
    {
        if (IsDayInGroupHeader == value) return;

        IsDayInGroupHeader = value;
        PropertyChanged?.Invoke(this, new(nameof(IsDayInGroupHeader)));
    }

    internal void NotifyExpansionChanged() =>
        PropertyChanged?.Invoke(this, new(nameof(IsExpanded)));

    /// <summary>
    /// Raised on the rows of a thread that kept its identity but changed its leaves, so
    /// bindings such as a message count or a child's date refresh without the row being replaced.
    /// </summary>
    internal void NotifyThreadChanged()
    {
        PropertyChanged?.Invoke(this, new(nameof(Thread)));
        PropertyChanged?.Invoke(this, new(nameof(LeafItems)));
    }
}

public sealed partial class MailListGroup : ObservableCollection<MailListRow>
{
    internal MailListGroup(object key, IEnumerable<MailListRow> rows)
        : base(rows)
    {
        Key = key;
    }

    public object Key { get; }
}

public sealed record MailListSelectionSnapshot(
    IReadOnlyList<IMailListSourceItem> SelectedItems,
    IReadOnlySet<string> FullySelectedThreadKeys,
    IMailListSourceItem? ActiveItem)
{
    public static MailListSelectionSnapshot Empty { get; } =
        new([], new HashSet<string>(StringComparer.Ordinal), null);
}

public sealed class ThreadExpansionChangedEventArgs(string threadKey, bool isExpanded) : EventArgs
{
    public string ThreadKey { get; } = threadKey;

    public bool IsExpanded { get; } = isExpanded;
}
