#if DEBUG
using Android.App;
using Android.OS;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Mail.Android.Infrastructure;

namespace Wino.Mail.Android.Views.Debug;

/// <summary>
/// Debug-only commands for emulator checks, where no real account can be added (the iOS debug bridge twin):
/// <c>adb shell am start -n com.winomail.android/com.winomail.android.DebugCommand --es command seedmail</c> creates the
/// shared demo account (<see cref="Wino.Mail.ViewModels.Diagnostics.MailDebugSeed"/>: a local IMAP account on a closed
/// loopback port with placeholder test credentials, folders and mails; nothing leaves the device) and opens Mail.
/// <c>--es command seedcalendar</c> adds the shared demo calendars and events
/// (<see cref="Wino.Mail.ViewModels.Diagnostics.CalendarDebugSeed"/>; <c>--es kind ADDRESS</c> picks the account) and opens
/// Calendar. <c>--es command mail</c> only opens Mail; <c>gc</c> collects and logs the live Java peers by type (leak checks); <c>welcome</c> shows the welcome page; <c>scheduledmail</c> marks the newest demo inbox mail as scheduled on the server; <c>conversationmail</c> adds demo conversation mails in Sent and Archive (<see cref="DebugConversationMail"/>); <c>sharedmailbox</c> adds a demo Outlook account with a shared mailbox (<see cref="DebugSharedMailbox"/>); <c>seedrecipients</c> adds remembered correspondents for compose suggestions; <c>seedcontacts</c> and <c>seedtasks</c> fill a local address book and two task lists (shared <see cref="Wino.Mail.ViewModels.Diagnostics.ModeDebugSeed"/>) and open the mode. The activity finishes at once; results go to the log
/// (<c>adb logcat -s DOTNET</c>).
/// </summary>
[Activity(Name = "com.winomail.android.DebugCommand", Exported = true, NoHistory = true, Theme = "@android:style/Theme.Translucent.NoTitleBar")]
public sealed class DebugCommandActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var command = Intent?.GetStringExtra("command") ?? string.Empty;
        var kind = Intent?.GetStringExtra("kind") ?? string.Empty;
        var seconds = Intent?.GetIntExtra("seconds", 0) ?? 0;
        var minutes = Intent?.GetIntExtra("minutes", 0) ?? 0;
        _ = RunAsync(command, kind, seconds, minutes);
        Finish();
    }

    private static async Task RunAsync(string command, string kind, int seconds, int minutes)
    {
        try
        {
            if (MainApplication.Services is not { } services) return;
            var navigation = services.GetRequiredService<AndroidNavigationService>();
            switch (command)
            {
                case "seedmail":
                    var result = await Wino.Mail.ViewModels.Diagnostics.MailDebugSeed.SeedAsync(services);
                    Serilog.Log.Information("Debug command seedmail: {Result}", result);
                    await navigation.EnsureShellAsync(WinoApplicationMode.Mail);
                    break;
                case "producthunt":
                    // The launch dialog itself, without its date window and without marking it shown.
                    _ = services.GetRequiredService<Wino.Core.Domain.Interfaces.IMailDialogService>().ShowProductHuntLaunchAsync();
                    break;
                case "attachmentmail":
                    Serilog.Log.Information("Debug command attachmentmail: {Result}", await DebugAttachmentMail.SeedAsync(services));
                    break;
                case "scheduledmail":
                    // Marks the newest demo inbox mail as held by the server until tomorrow (an Outlook Send later), so the
                    // row's [Scheduled] tag and the reader's Cancel sending bar show without an Outlook account.
                    var demoAccounts = await services.GetRequiredService<Wino.Core.Domain.Interfaces.IAccountService>().GetAccountsAsync();
                    var demo = demoAccounts.FirstOrDefault(static account => account.Address == "alex@example.com") ?? demoAccounts.FirstOrDefault();
                    if (demo is null) break;
                    var inbox = await services.GetRequiredService<Wino.Core.Domain.Interfaces.IFolderService>().GetSpecialFolderByAccountIdAsync(demo.Id, SpecialFolderType.Inbox);
                    if (inbox is null) break;
                    var mailService = services.GetRequiredService<Wino.Services.Interfaces.IMailService>();
                    var newest = (await mailService.GetMailsByFolderIdAsync(inbox.Id)).OrderByDescending(static mail => mail.CreationDate).FirstOrDefault();
                    if (newest is null) break;
                    await mailService.ApplyMailStateUpdatesAsync([new Wino.Core.Domain.Models.MailItem.MailCopyStateUpdate(newest.Id, ServerScheduledSendUtc: DateTime.UtcNow.Date.AddDays(1).AddHours(8))]);
                    Serilog.Log.Information("Debug command scheduledmail: {Subject} scheduled on the server.", newest.Subject);
                    break;
                case "conversationmail":
                    Serilog.Log.Information("Debug command conversationmail: {Result}", await DebugConversationMail.SeedAsync(services));
                    break;
                case "sharedmailbox":
                    Serilog.Log.Information("Debug command sharedmailbox: {Result}", await DebugSharedMailbox.SeedAsync(services));
                    await navigation.EnsureShellAsync(WinoApplicationMode.Mail);
                    break;
                case "seedrecipients":
                    // Remembered correspondents for the composer's suggestions (the demo seed has mail but no history).
                    var accounts = await services.GetRequiredService<Wino.Core.Domain.Interfaces.IAccountService>().GetAccountsAsync();
                    var history = services.GetRequiredService<Wino.Core.Domain.Interfaces.IRecipientHistoryService>();
                    foreach (var account in accounts)
                        foreach (var (address, name) in new[] { ("ada@example.com", "Ada Lovelace"), ("grace@example.com", "Grace Hopper"), ("alan@example.com", "Alan Turing") })
                            await history.RecordReceivedAsync(account.Id, address, name, DateTime.UtcNow);
                    Serilog.Log.Information("Debug command seedrecipients: {Count} accounts.", accounts.Count);
                    break;
                case "seedcalendar":
                    // Demo calendars and events (shared CalendarDebugSeed; --es arg ADDRESS picks the account), then Calendar.
                    Serilog.Log.Information("Debug command seedcalendar: {Result}",
                        await Wino.Mail.ViewModels.Diagnostics.CalendarDebugSeed.SeedAsync(services, string.IsNullOrEmpty(kind) ? null : kind));
                    await navigation.EnsureShellAsync(WinoApplicationMode.Calendar);
                    navigation.ChangeApplicationMode(WinoApplicationMode.Calendar);
                    break;
                case "seedcontacts":
                    // Contacts and To Do demo data through the shared seed; the mode reopens so its page reloads.
                    Serilog.Log.Information("Debug command seedcontacts: {Result}", await Wino.Mail.ViewModels.Diagnostics.ModeDebugSeed.SeedContactsAsync(services));
                    await ReopenAsync(navigation, WinoApplicationMode.Contacts);
                    break;
                case "seedtasks":
                    Serilog.Log.Information("Debug command seedtasks: {Result}", await Wino.Mail.ViewModels.Diagnostics.ModeDebugSeed.SeedTasksAsync(services));
                    await ReopenAsync(navigation, WinoApplicationMode.Tasks);
                    break;
                case "gc":
                    // Leak checks: full managed and Java collections, then the live peer counts by type (the top 25).
                    for (int pass = 0; pass < 3; pass++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        Java.Lang.JavaSystem.Gc();
                        await Task.Delay(300);
                    }
                    var peers = Java.Interop.JniRuntime.CurrentRuntime.ValueManager.GetSurfacedPeers();
                    var byType = peers.Select(peer => peer.SurfacedPeer.TryGetTarget(out var target) ? target.GetType().Name : null)
                        .Where(name => name is not null).GroupBy(name => name).OrderByDescending(group => group.Count()).Take(25);
                    Serilog.Log.Information("Debug command gc: managed {Managed} KB, {Peers} Java peers: {Types}", GC.GetTotalMemory(false) / 1024, peers.Count,
                        string.Join(", ", byType.Select(group => $"{group.Key}={group.Count()}")));
                    var fragments = peers.Select(peer => peer.SurfacedPeer.TryGetTarget(out var target) ? target : null).OfType<AndroidX.Fragment.App.Fragment>()
                        .GroupBy(fragment => $"{fragment.GetType().Name}(added={fragment.IsAdded},view={fragment.View is not null})");
                    Serilog.Log.Information("Debug command gc: fragments {Fragments}", string.Join(", ", fragments.Select(group => $"{group.Key}={group.Count()}")));
                    // Runnables posted with an Action: Mono.Android maps each Action to its Java runnable while the Action lives.
                    var implementor = typeof(Java.Lang.Thread).Assembly.GetTypes().FirstOrDefault(type => type.Name == "RunnableImplementor");
                    if (implementor?.GetField("instances", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.GetValue(null) is System.Collections.IEnumerable table)
                    {
                        var actions = new List<Delegate>();
                        foreach (var entry in table)
                            if (entry?.GetType().GetProperty("Key")?.GetValue(entry) is Delegate action) actions.Add(action);
                        var owners = actions.GroupBy(action => $"{action.Method.DeclaringType?.FullName}.{action.Method.Name}")
                            .OrderByDescending(group => group.Count()).Take(12);
                        Serilog.Log.Information("Debug command gc: {Count} live Action runnables: {Owners}", actions.Count,
                            string.Join(", ", owners.Select(group => $"{group.Key}={group.Count()}")));
                    }
                    break;
                case "mail":
                    await navigation.EnsureShellAsync(WinoApplicationMode.Mail);
                    break;
                case "welcome":
                    // The welcome page as onboarding shows it, without removing the accounts (layout checks); "mail" returns.
                    await navigation.NavigateAsync(WinoPage.WelcomePageV2);
                    break;
                case "graceperiod":
                    // --ei seconds N shortens the background grace period (0 restores 10 minutes); applies from the next background.
                    DebugSettings.GracePeriodOverride = seconds > 0 ? TimeSpan.FromSeconds(seconds) : null;
                    Serilog.Log.Information("Debug command graceperiod: {Seconds} s.", seconds);
                    break;
                case "testnotification":
                    Serilog.Log.Information("Debug command testnotification {Kind}: {Result}", kind, await DebugNotifications.PostTestAsync(services, kind));
                    break;
                case "seedreminder":
                    // --ei minutes N: an event that starts in N + 1 minutes with an N-minute reminder (due in about a minute).
                    Serilog.Log.Information("Debug command seedreminder: {Result}", await DebugNotifications.SeedReminderAsync(services, minutes > 0 ? minutes : 5));
                    break;
                case "briefing":
                    // The daily briefing without the entitlement: open the sheet, seed or clear invented items (DebugBriefing).
                    Serilog.Log.Information("Debug command briefing {Kind}: {Result}", kind, await DebugBriefing.RunAsync(services, kind));
                    break;
                case "intelcard":
                    // Invented Wino Intelligence state for the open reader's card: demo, empty or off (--es kind).
                    var reader = Views.Mail.MailReaderFragment.DebugCurrent;
                    string cardResult = "no reader";
                    if (reader is not null)
                        await services.GetRequiredService<Wino.Core.Domain.Interfaces.IDispatcher>().ExecuteOnUIThread(() => cardResult = kind == "state" ? reader.DumpCard() : reader.SetDemoCard(kind));
                    Serilog.Log.Information("Debug command intelcard {Kind}: {Result}", kind, cardResult);
                    break;
                case "eventcompose":
                    // The event editor for a new event tomorrow 10:00; --es kind people adds two invitees for Find a time.
                    await navigation.EnsureShellAsync(WinoApplicationMode.Calendar);
                    navigation.ChangeApplicationMode(WinoApplicationMode.Calendar);
                    await Task.Delay(600);
                    navigation.Navigate(WinoPage.CalendarEventComposePage, Views.Calendar.CalendarEventComposeFragment.DebugArgs(kind == "people"));
                    break;
                case "sched":
                    // The open event editor: --es kind "toggle|pick N|day N|next|prev|move F|step N|share N|scroll N|state".
                    var editor = Views.Calendar.CalendarEventComposeFragment.DebugCurrent;
                    string schedResult = "no editor";
                    if (editor is not null)
                    {
                        var uiDispatcher = services.GetRequiredService<Wino.Core.Domain.Interfaces.IDispatcher>();
                        await uiDispatcher.ExecuteOnUIThread(() => schedResult = editor.RunSchedulingCommand(kind));
                        await Task.Delay(500);
                        await uiDispatcher.ExecuteOnUIThread(() => schedResult = editor.RunSchedulingCommand("state"));
                    }
                    Serilog.Log.Information("Debug command sched {Kind}: {Result}", kind, schedResult);
                    break;
                case "briefingstate":
                    var presenter = services.GetRequiredService<Views.Extras.AndroidDailyBriefingPresenter>();
                    Serilog.Log.Information("Debug command briefingstate: available={Available} unseen={Unseen}", presenter.IsAvailable, presenter.HasUnseenItems);
                    break;
                case "backgroundstate":
                    Serilog.Log.Information("Debug command backgroundstate: {Result}", await DebugNotifications.DescribeAsync(services));
                    break;
                case "relaytest":
                    // The relay's test push to this device (Settings > Notifications > Send test, without the UI). A cold start
                    // has no runtime and no relay snapshot yet, so start the background runtime first, as a push does.
                    if (await Background.AndroidBackgroundRuntime.EnsureAsync(CancellationToken.None) is null)
                    {
                        Serilog.Log.Warning("Debug command relaytest: the runtime did not start.");
                        break;
                    }
                    var relay = services.GetRequiredService<Wino.Core.Domain.Interfaces.IPushRelayRegistrationService>();
                    Serilog.Log.Information("Debug command relaytest: availability={Availability} result={Result}",
                        relay.Snapshot.Availability, await relay.SendPushTestAsync());
                    break;
                default:
                    // Server and Exchange setup states (DebugOnboarding).
                    if (await DebugOnboarding.RunAsync(services, navigation, command, kind) is { } onboarding)
                    {
                        Serilog.Log.Information("Debug command {Command} {Kind}: {Result}", command, kind, onboarding);
                        break;
                    }
                    Serilog.Log.Warning("Unknown debug command {Command}.", command);
                    break;
            }
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug command {Command} failed.", command); }
    }

    private static async Task ReopenAsync(AndroidNavigationService navigation, WinoApplicationMode mode)
    {
        await navigation.EnsureShellAsync(WinoApplicationMode.Mail);
        navigation.ChangeApplicationMode(WinoApplicationMode.Mail);
        await Task.Delay(800);
        navigation.ChangeApplicationMode(mode);
    }
}
#endif
