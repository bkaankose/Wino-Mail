using Wino.Mail.Controls.Core;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.Linux.Views.PersonHub;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// "Show person" of the row context menu: the person hub for the row's sender, pointing at the row. A head-side
/// item (no shared MailOperation); the hub's ViewModel comes from the page's scope at the first use.
/// </summary>
internal sealed partial class MailListView
{
    private PersonHubPopover? _personHub;

    private Func<Task>? ShowPersonCommand(MailListRow row)
    {
        if (row.SourceItem is not MailItemViewModel { MailCopy: { } mail } || string.IsNullOrWhiteSpace(mail.FromAddress)) return null;
        var address = mail.FromAddress;
        var name = mail.FromName;
        var accountId = mail.AssignedAccount?.Id;
        return () =>
        {
            ShowPersonHub(row, name, address, accountId);
            return Task.CompletedTask;
        };
    }

    private void ShowPersonHub(MailListRow row, string? name, string address, Guid? accountId)
    {
        if (IsReleased || List.GetRoot() is null) return;
        _personHub ??= Bindings.Own(new PersonHubPopover(() => IsReleased ? null : PageScopes.ServicesOf(this), ReportError));
        (double X, double Y) point = _byRow.TryGetValue(row, out var entry) && Cells.CellOf(entry) is { } cell
            ? PointInList(cell.Root, 24, cell.Root.GetHeight())
            : (List.GetWidth() / 2.0, List.GetHeight() / 2.0);
        _personHub.Show(List, name, address, accountId: accountId, pointingTo: point);
    }
}
