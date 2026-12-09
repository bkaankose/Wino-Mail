using Wino.Mail.Controls.Core;

namespace Wino.Mail.Controls.MailListView;

public sealed class MailListItemActivatedEventArgs(IMailListSourceItem item) : EventArgs
{
    public IMailListSourceItem Item { get; } = item;
}
