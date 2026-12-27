using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    public Task<string?> ShowCreateOpenPgpKeyDialogAsync(IReadOnlyList<string> addresses)
        => PresentAsync(owner => CreateOpenPgpKeyDialog.PresentAsync(owner, addresses), null);
}
