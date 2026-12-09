using Wino.Mail.Controls.Core;

namespace Wino.Mail.Controls.MailListView;

/// <param name="Replacement">The mail selected in place of the removed selection, or null when nothing was selected.</param>
/// <param name="Neighbor">The mail that now sits where the removed selection was.</param>
public sealed class MailListSelectionRemovedEventArgs(IMailListSourceItem? replacement, IMailListSourceItem neighbor) : EventArgs
{
    public IMailListSourceItem? Replacement { get; } = replacement;

    public IMailListSourceItem Neighbor { get; } = neighbor;
}
