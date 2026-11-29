#if DEBUG
using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Mail.Linux.Views.Mail;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Platform.Linux.Notifications;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-snooze</c> <c>as</c> on the selected mails of <see cref="MailListView.DebugCurrent"/>, through the same
/// request the context menu sends: <c>['dialog']</c> or <c>['dialog', 'custom']</c> opens Snooze until;
/// <c>['dialog-state', path]</c>, <c>['dialog-preset', 'LaterToday'|'TomorrowMorning'|'ThisWeekend'|'NextWeek']</c>,
/// <c>['dialog-set', 'yyyy-MM-ddTHH:mm']</c>, <c>['dialog-confirm']</c> and <c>['dialog-cancel']</c> drive the open dialog;
/// <c>['in', seconds]</c> snoozes until that many seconds from now; <c>['unsnooze']</c>; <c>['hide']</c> clicks Hide on the
/// Back from snooze header (falls back to the command when no header is shown); <c>['notify']</c> shows the wake
/// notification of every due snooze; <c>['state', path]</c> writes the snooze rows, the Snoozed sidebar entry, the
/// list's groups and the rows that show a snooze or ignored indicator.
/// </summary>
internal static class SnoozeDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-snooze", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) => _ = RunAsync(services, args.Parameter?.GetStrv(out var _) ?? []);
        application.AddAction(action);
    }

    private static async Task RunAsync(Func<IServiceProvider?> services, string[] arguments)
    {
        var verb = arguments.Length > 0 ? arguments[0] : string.Empty;
        try
        {
            var provider = services() ?? throw new InvalidOperationException("No services.");
            string result;
            switch (verb)
            {
                case "dialog":
                    result = Start(Request(MailOperation.Snooze) with { StartSnoozeAtCustomTime = Argument(arguments, 1, "presets") == "custom" });
                    break;
                case "dialog-state":
                    result = SnoozeMailDialog.Debug?.Describe() ?? "no dialog";
                    DebugActions.WriteText(Argument(arguments, 1), result + "\n");
                    break;
                case "dialog-preset":
                    (SnoozeMailDialog.Debug ?? throw new InvalidOperationException("No Snooze dialog is open.")).PickPreset(Argument(arguments, 1));
                    result = "preset clicked";
                    break;
                case "dialog-set":
                    if (!DateTime.TryParse(Argument(arguments, 1), CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
                        throw new ArgumentException("Expected yyyy-MM-ddTHH:mm.");
                    (SnoozeMailDialog.Debug ?? throw new InvalidOperationException("No Snooze dialog is open.")).SetCustom(local);
                    result = SnoozeMailDialog.Debug?.Describe() ?? string.Empty;
                    break;
                case "dialog-confirm":
                    (SnoozeMailDialog.Debug ?? throw new InvalidOperationException("No Snooze dialog is open.")).Form.DebugConfirm();
                    result = "confirm pressed";
                    break;
                case "dialog-cancel":
                    (SnoozeMailDialog.Debug ?? throw new InvalidOperationException("No Snooze dialog is open.")).Form.Close(false);
                    result = "cancelled";
                    break;
                case "in":
                    var seconds = int.Parse(Argument(arguments, 1), CultureInfo.InvariantCulture);
                    result = Start(Request(MailOperation.Snooze) with { SnoozeUntilUtc = DateTime.UtcNow.AddSeconds(Math.Max(1, seconds)) });
                    break;
                case "unsnooze":
                    result = Start(Request(MailOperation.Unsnooze));
                    break;
                case "hide":
                    var view = MailListView.DebugCurrent ?? throw new InvalidOperationException("No mail list is shown.");
                    if (view.DebugClickHide()) result = "hide clicked";
                    else
                    {
                        view.HideBackFromSnooze();
                        result = "no Hide button shown; ran the command";
                    }
                    break;
                case "notify":
                    var snoozes = provider.GetRequiredService<IMailSnoozeService>();
                    var due = (await snoozes.GetAllAsync()).Where(static row => row.IsDue(DateTime.UtcNow)).ToList();
                    await provider.GetRequiredService<LinuxMailSnoozeNotifier>().NotifyAsync(due);
                    result = $"due={due.Count}";
                    break;
                case "state":
                    result = await StateAsync(provider);
                    DebugActions.WriteText(Argument(arguments, 1), result);
                    break;
                default:
                    throw new ArgumentException("Verbs: dialog, dialog-state, dialog-preset, dialog-set, dialog-confirm, dialog-cancel, in, unsnooze, hide, notify, state.");
            }
            Serilog.Log.Information("Debug action: snooze {Verb}: {Result}", verb, result);
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-snooze {Verb} failed.", verb); }
    }

    private static MailOperationPreperationRequest Request(MailOperation operation)
    {
        var view = MailListView.DebugCurrent ?? throw new InvalidOperationException("No mail list is shown.");
        var mails = view.ViewModel.SelectedItems.Select(static item => item.MailCopy).ToList();
        if (mails.Count == 0) throw new InvalidOperationException("No mail is selected.");
        return new MailOperationPreperationRequest(operation, mails);
    }

    private static string Start(MailOperationPreperationRequest request)
    {
        var view = MailListView.DebugCurrent ?? throw new InvalidOperationException("No mail list is shown.");
        _ = view.ViewModel.ExecuteMailOperationAsync(request).ContinueWith(
            static task => Serilog.Log.Error(task.Exception, "Debug action debug-snooze request failed."), TaskContinuationOptions.OnlyOnFaulted);
        return $"{request.Action} mails={request.MailItems.Count()} until={request.SnoozeUntilUtc?.ToString("O", CultureInfo.InvariantCulture) ?? "ask"}";
    }

    private static async Task<string> StateAsync(IServiceProvider provider)
    {
        var text = new StringBuilder();
        var now = DateTime.UtcNow;
        var rows = await provider.GetRequiredService<IMailSnoozeService>().GetAllAsync();
        text.Append("snoozes=").Append(rows.Count).Append(" active=").Append(rows.Count(row => !row.IsDue(now))).Append(" due=").Append(rows.Count(row => row.IsDue(now))).AppendLine();
        foreach (var row in rows)
            text.Append("snooze ").Append(row.ThreadId ?? row.MailCopyId).Append(" until=").Append(row.SnoozedUntilUtc.ToString("O", CultureInfo.InvariantCulture)).AppendLine();

        var sidebar = provider.GetService<GtkNavigationService>()?.Shell?.Sidebar;
        var entry = sidebar?.Rows.OfType<ISnoozedMenuItem>().FirstOrDefault();
        text.Append("sidebar_entry=").Append(entry is not null);
        if (entry is not null && sidebar is not null)
            text.Append(" type=").Append(entry.GetType().Name).Append(" title=").Append(sidebar.Describe(entry).Content?.Title).Append(" count=").Append(entry.SnoozedCount)
                .Append(" selected=").Append(entry.IsSelected);
        text.AppendLine();

        if (MailListView.DebugCurrent is { } view)
        {
            text.Append("list snoozed_view=").Append(view.ViewModel.IsSnoozedView).Append(' ').Append(view.DebugSnoozeGroups()).AppendLine();
            foreach (var item in (IEnumerable<MailItemViewModel>)view.ViewModel.MailCollection.Items)
            {
                if (!item.IsSnoozed && !item.IsIgnoredThread) continue;
                text.Append("row ").Append(item.Subject).Append(" | ").Append(item.SnoozeIndicatorText)
                    .Append(item.IsIgnoredThread ? " | " + Translator.MailIgnore_RowTooltip : string.Empty).AppendLine();
            }
        }
        else text.AppendLine("list none");

        if (provider.GetService<INotificationBuilder>() is LinuxNotificationBuilder builder)
        {
            foreach (var sent in builder.Sent.Where(static sent => sent.Body.StartsWith(Translator.MailListGroup_BackFromSnooze, StringComparison.Ordinal)))
                text.Append("notification ").Append(sent.Id).Append(" | ").Append(sent.Title).AppendLine();
        }
        return text.ToString();
    }

    private static string Argument(string[] arguments, int index, string? fallback = null)
        => index < arguments.Length ? arguments[index] : fallback ?? throw new ArgumentException($"Argument {index} is missing.");
}
#endif
