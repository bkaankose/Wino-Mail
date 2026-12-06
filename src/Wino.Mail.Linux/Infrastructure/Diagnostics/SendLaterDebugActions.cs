#if DEBUG
using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.Linux.Views.Mail;
using Wino.Platform.Linux.Notifications;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-send-later</c> <c>as</c>. On the active composer: <c>['send-later']</c> runs Send later as the menu item does
/// (the dialog opens; drive it with <c>debug-snooze</c> <c>dialog-*</c>), <c>['cancel']</c> runs Cancel on the scheduled bar,
/// <c>['remind', days]</c> picks a Remind me choice. On the selected mails of the list: <c>['follow-up']</c> or
/// <c>['follow-up', 'custom']</c> opens Remind me if no reply, <c>['follow-up-in', seconds]</c> sets a reminder that many
/// seconds from now, <c>['cancel-follow-up']</c>. <c>['notify']</c> shows the notification of every due follow-up;
/// <c>['state', path]</c> writes the composer, the follow-up rows and the No reply yet notifications sent.
/// </summary>
internal static class SendLaterDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-send-later", GLib.VariantType.New("as"));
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
                case "send-later":
                    _ = Composer().SendLaterAsync().ContinueWith(static task => Serilog.Log.Error(task.Exception, "Debug action send-later failed."),
                        TaskContinuationOptions.OnlyOnFaulted);
                    result = "started";
                    break;
                case "cancel":
                    await Composer().ViewModel.CancelScheduledSendCommand.ExecuteAsync(null);
                    result = "cancelled";
                    break;
                case "remind":
                    var days = int.Parse(Argument(arguments, 1), CultureInfo.InvariantCulture);
                    Composer().ViewModel.SetFollowUpDaysCommand.Execute(days);
                    result = Composer().DebugFollowUp();
                    break;
                case "follow-up":
                    result = Start(Request(MailOperation.FollowUp) with { StartSnoozeAtCustomTime = Argument(arguments, 1, "presets") == "custom" });
                    break;
                case "follow-up-in":
                    var seconds = int.Parse(Argument(arguments, 1), CultureInfo.InvariantCulture);
                    result = Start(Request(MailOperation.FollowUp) with { SnoozeUntilUtc = DateTime.UtcNow.AddSeconds(Math.Max(1, seconds)) });
                    break;
                case "cancel-follow-up":
                    result = Start(Request(MailOperation.CancelFollowUp));
                    break;
                case "notify":
                    var snoozes = provider.GetRequiredService<IMailSnoozeService>();
                    var due = (await snoozes.GetAllAsync()).Where(static row => row.Kind == MailSnoozeKind.FollowUp && row.IsDue(DateTime.UtcNow)).ToList();
                    await provider.GetRequiredService<LinuxMailSnoozeNotifier>().NotifyAsync(due);
                    result = $"due={due.Count}";
                    break;
                case "state":
                    result = await StateAsync(provider);
                    DebugActions.WriteText(Argument(arguments, 1), result);
                    break;
                default:
                    throw new ArgumentException("Verbs: send-later, cancel, remind, follow-up, follow-up-in, cancel-follow-up, notify, state.");
            }
            Serilog.Log.Information("Debug action: send-later {Verb}: {Result}", verb, result);
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-send-later {Verb} failed.", verb); }
    }

    private static Views.Mail.Compose.ComposeView Composer()
        => ComposeDebugActions.Current ?? throw new InvalidOperationException("No composer is shown.");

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
            static task => Serilog.Log.Error(task.Exception, "Debug action debug-send-later request failed."), TaskContinuationOptions.OnlyOnFaulted);
        return $"{request.Action} mails={request.MailItems.Count()} at={request.SnoozeUntilUtc?.ToString("O", CultureInfo.InvariantCulture) ?? "ask"}";
    }

    private static async Task<string> StateAsync(IServiceProvider provider)
    {
        var text = new StringBuilder();
        text.Append("composer ").AppendLine(ComposeDebugActions.Current is { } view ? $"{view.DebugSendLater()} {view.DebugFollowUp()}" : "none");

        var now = DateTime.UtcNow;
        foreach (var row in (await provider.GetRequiredService<IMailSnoozeService>().GetAllAsync()).Where(static row => row.Kind == MailSnoozeKind.FollowUp))
            text.Append("follow-up ").Append(row.ThreadId ?? row.MailCopyId).Append(" due=").Append(row.SnoozedUntilUtc.ToString("O", CultureInfo.InvariantCulture))
                .Append(" fired=").Append(row.IsDue(now)).AppendLine();

        if (provider.GetService<INotificationBuilder>() is LinuxNotificationBuilder builder)
        {
            foreach (var sent in builder.Sent.Where(static sent => sent.Title == Translator.MailFollowUp_NoReplyYet))
                text.Append("notification ").Append(sent.Id).Append(" | ").Append(sent.Body).AppendLine();
        }
        return text.ToString();
    }

    private static string Argument(string[] arguments, int index, string? fallback = null)
        => index < arguments.Length ? arguments[index] : fallback ?? throw new ArgumentException($"Argument {index} is missing.");
}
#endif
