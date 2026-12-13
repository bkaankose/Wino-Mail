using System.ComponentModel;

namespace Wino.Mail.Controls.Core;

/// <summary>
/// Supplies only the stable identity and ordering metadata required by a mail list.
/// Mail content and domain state belong to application-specific interfaces.
/// </summary>
public interface IMailListSourceItem : INotifyPropertyChanged
{
    Guid StableId { get; }

    string? ThreadKey { get; }

    DateTimeOffset DateSortKey { get; }

    string NameSortKey { get; }

    bool IsPinned { get; }

    /// <summary>The item is flagged; with <see cref="MailListProjectionOptions.IsFlaggedFirst"/> the list shows it in a group above the rest.</summary>
    bool IsFlagged => false;

    /// <summary>The item's snooze time came; the list shows it in a group above the pinned items.</summary>
    bool IsBackFromSnooze => false;

    /// <summary>The item offers no hover actions, such as a message the server holds until its send time.</summary>
    bool TakesNoActions => false;
}
