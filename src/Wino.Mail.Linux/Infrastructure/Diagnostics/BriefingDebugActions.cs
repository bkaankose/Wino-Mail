#if DEBUG
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Entities.Intelligence;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Contracts.Flow;
using Wino.Services;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-briefing</c> (<c>as</c>): <c>['force-available', 'on'|'off']</c> shows the header button without an
/// entitlement; <c>['force-unseen', 'on'|'off']</c> shows the header's unseen dot; <c>['open']</c> / <c>['close']</c>
/// toggle the panel as the header button does; <c>['seed-demo']</c> writes invented open items (every category, typed
/// actions with verified links, an overdue item, a done one and a sign-in code) to the local briefing store and
/// <c>['clear-demo']</c> removes them; <c>['group', 'todo'|'waiting'|'goodtoknow'|'done']</c> picks a category;
/// <c>['row'|'done'|'action', i]</c> activate a card, press its Done circle or its action button; <c>['markall', i]</c>
/// presses a section's Mark all as done; <c>['older']</c>; <c>['undo']</c>; <c>['hold', 'on'|'off']</c> keeps the Undo
/// bar; <c>['state', path]</c>.
/// </summary>
internal static class BriefingDebugActions
{
    private const string DemoPrefix = "demo-";

    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-briefing", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) =>
        {
            var parts = args.Parameter?.GetStrv(out _) ?? [];
            Observe(RunAsync(services, parts));
        };
        application.AddAction(action);
    }

    private static async Task RunAsync(Func<IServiceProvider?> services, string[] parts)
    {
        var provider = services() ?? throw new InvalidOperationException("The app has not started.");
        var dispatcher = provider.GetRequiredService<IDispatcher>();
        var presenter = provider.GetRequiredService<DailyBriefingPresenter>();
        var op = parts.Length > 0 ? parts[0] : string.Empty;
        var value = parts.Length > 1 ? parts[1] : string.Empty;
        switch (op)
        {
            case "seed-demo":
                await SeedDemoAsync(provider).ConfigureAwait(false);
                break;
            case "clear-demo":
                await ClearDemoAsync(provider).ConfigureAwait(false);
                break;
            default:
                await dispatcher.ExecuteOnUIThread(() => RunOnUi(provider, presenter, op, value));
                break;
        }
        Serilog.Log.Information("Debug action: briefing {Operation} {Value} done.", op, value);
    }

    private static void RunOnUi(IServiceProvider provider, DailyBriefingPresenter presenter, string op, string value)
    {
        var shell = provider.GetRequiredService<GtkNavigationService>().Shell ?? throw new InvalidOperationException("No shell.");
        switch (op)
        {
            case "force-available": presenter.DebugSetForceAvailable(value == "on"); break;
            case "force-unseen": presenter.DebugSetForceUnseen(value == "on"); break;
            case "open":
                if (!shell.DebugBriefingShown) shell.ToggleBriefing();
                break;
            case "close":
                if (shell.DebugBriefingShown) shell.ToggleBriefing();
                break;
            case "group":
                Panel(presenter).DebugSelect(value switch
                {
                    "waiting" => BriefingLineGroup.Waiting,
                    "goodtoknow" => BriefingLineGroup.GoodToKnow,
                    "done" => BriefingLineGroup.Done,
                    _ => BriefingLineGroup.ToDo,
                });
                break;
            case "row": Panel(presenter).DebugActivateRow(Index(value)); break;
            case "done": Panel(presenter).DebugDone(Index(value)); break;
            case "action": Panel(presenter).DebugAction(Index(value)); break;
            case "markall": Panel(presenter).DebugMarkAll(Index(value)); break;
            case "older": Panel(presenter).DebugToggleOlder(); break;
            case "undo": Panel(presenter).DebugUndo(); break;
            case "hold": Panel(presenter).DebugHoldUndo(value == "on"); break;
            case "state":
                DebugActions.WriteText(value, $"available={presenter.IsAvailable} unseen={presenter.HasUnseenItems} shown={shell.DebugBriefingShown} overlay={shell.DebugBriefingOverlay}\n"
                    + (presenter.Panel?.Describe() ?? "no panel"));
                break;
            default: throw new ArgumentException($"Unknown debug-briefing operation '{op}'.");
        }
    }

    /// <summary>Invented items only; no mail is read or sent. The mails they name do not exist, so opening one does nothing.</summary>
    private static async Task SeedDemoAsync(IServiceProvider provider)
    {
        var store = provider.GetRequiredService<MailIntelligenceStore>();
        var account = new Guid("5d0c3f0e-8a4b-4c1e-9a77-0d3e5b1c2a01");
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var mails = new List<BriefingMailRow>();
        var lines = new List<BriefingLineRow>();

        BriefingMailRow Mail(int index, string name, string address, TimeSpan age, string actions = "")
        {
            var fileId = new Guid($"5d0c3f0e-0000-4000-8000-{index:D12}");
            var mail = new BriefingMailRow
            {
                Key = BriefingMailRow.BuildKey(account, fileId),
                LocalAccountId = account,
                MailUniqueId = fileId,
                FileId = fileId,
                ThreadId = $"{DemoPrefix}thread-{index}",
                FromName = name,
                FromAddress = address,
                TimeUtc = now - age,
                SenderVerified = true,
                ActionsJson = actions,
            };
            mails.Add(mail);
            return mail;
        }

        void Line(int index, MailFlowAction action, string text, BriefingMailRow mail, DateOnly? due, bool isNew,
            string url = "", string site = "", bool open = true)
        {
            lines.Add(new BriefingLineRow
            {
                Id = $"{DemoPrefix}{index}",
                ThreadKey = mail.ThreadId,
                IsOpen = open,
                ActionType = MailFlowActionTypeIds.Get(action.Type),
                ActionJson = JsonSerializer.Serialize(action, DemoJsonContext.Default.MailFlowAction),
                Text = text,
                Date = due?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
                OpenedUtc = mail.TimeUtc,
                OpenedByName = mail.FromName,
                OpenedByAddress = mail.FromAddress,
                OpeningMailKey = mail.Key,
                LastActivityUtc = mail.TimeUtc,
                ActionUrl = url,
                ActionSite = site,
                ActionMailKey = mail.Key,
                ClosedBy = open ? string.Empty : "me",
                ClosedUtc = open ? null : now - TimeSpan.FromHours(3),
                IsNew = isNew,
            });
        }

        var invoice = Mail(1, "Northwind Energy", "billing@northwind.example", TimeSpan.FromHours(5));
        Line(1, new MailFlowPaymentDue("a1", "Your December invoice is ready", 1, 84.20m, "EUR", today.AddDays(3), "Northwind Energy"),
            "Pay the December electricity invoice", invoice, today.AddDays(3), true, "https://pay.northwind.example/invoice/1204", "pay.northwind.example");
        var maria = Mail(2, "Maria Lopez", "maria@contoso.example", TimeSpan.FromHours(2));
        Line(2, new MailFlowReplyExpected("a2", "Can you send the slides before Friday?", 0, "Send Maria the workshop slides", today),
            "Send Maria the workshop slides", maria, today, true);
        var library = Mail(3, "City Library", "noreply@library.example", TimeSpan.FromDays(4));
        Line(3, new MailFlowTask("a3", "Please return the book", 0, "Return the borrowed book", today.AddDays(-2)),
            "Return \"The Pragmatic Gardener\" to the library", library, today.AddDays(-2), false);
        var team = Mail(4, "Design team", "design@fabrikam.example", TimeSpan.FromDays(1));
        Line(4, new MailFlowTask("a4", "Review the new logo", 0, "Review the new logo drafts", null),
            "Review the new logo drafts", team, null, false);

        var landlord = Mail(5, "Sam Carter", "sam@landlord.example", TimeSpan.FromDays(2));
        Line(5, new MailFlowWaitingForAnswer("a5", "Could you confirm the repair date?", 0, "Landlord confirms the repair date", today.AddDays(5)),
            "Landlord confirms the repair date", landlord, today.AddDays(5), true);
        var quote = Mail(6, "Green Garden Co.", "hello@garden.example", TimeSpan.FromDays(6));
        Line(6, new MailFlowWaitingForAnswer("a6", "Waiting for the quote", 0, "Garden service sends a quote", null),
            "Garden service sends a quote", quote, null, false);

        var parcel = Mail(7, "Parcel Express", "track@parcel.example", TimeSpan.FromHours(7));
        Line(7, new MailFlowShipment("a7", "Your parcel is on its way", 1, "Parcel Express", "PX123456789"),
            "Headphones arrive tomorrow", parcel, today.AddDays(1), true, "https://parcel.example/track/PX123456789", "parcel.example");
        var flight = Mail(8, "Blue Sky Air", "trips@bluesky.example", TimeSpan.FromDays(1));
        Line(8, new MailFlowBooking("a8", "Check-in is open", 1, default, "K7Q2ZP", now.AddDays(1), null),
            "Flight to Lisbon, check-in open", flight, today.AddDays(1), false, "https://bluesky.example/checkin/K7Q2ZP", "bluesky.example");
        var shop = Mail(9, "Contoso Shop", "orders@contoso.example", TimeSpan.FromDays(12));
        Line(9, new MailFlowOrder("a9", "Thank you for your order", 0, "Contoso Shop", "CS-48213"),
            "Order of a desk lamp confirmed", shop, null, false);

        var gym = Mail(10, "Fit Club", "hello@fitclub.example", TimeSpan.FromDays(2));
        Line(10, new MailFlowPaymentDue("a10", "Membership renewal", 0, 29m, "EUR", today.AddDays(-1), "Fit Club"),
            "Renew the gym membership", gym, today.AddDays(-1), false, open: false);

        Mail(11, "Example Account", "security@account.example", TimeSpan.FromMinutes(2),
            JsonSerializer.Serialize(new List<MailFlowAction> { new MailFlowOneTimeCode("a11", "Your sign-in code", 0, "482913", 15) }, DemoJsonContext.Default.ListMailFlowAction));

        await store.WriteBriefingAsync(connection =>
        {
            connection.Execute("DELETE FROM BriefingLine WHERE Id LIKE ?", DemoPrefix + "%");
            connection.Execute("DELETE FROM BriefingMail WHERE ThreadId LIKE ?", DemoPrefix + "%");
            connection.Execute("DELETE FROM BriefingState WHERE Key LIKE ?", $"code:{account:N}|%");
            foreach (var mail in mails) connection.InsertOrReplace(mail, typeof(BriefingMailRow));
            foreach (var line in lines) connection.InsertOrReplace(line, typeof(BriefingLineRow));
        }).ConfigureAwait(false);
        provider.GetRequiredService<IMessenger>().Send(new IntelligenceMetadataChanged(null, new HashSet<string>(), IntelligenceMetadataChangeScope.MailboxReset));
    }

    private static async Task ClearDemoAsync(IServiceProvider provider)
    {
        await provider.GetRequiredService<MailIntelligenceStore>().WriteBriefingAsync(connection =>
        {
            connection.Execute("DELETE FROM BriefingLine WHERE Id LIKE ?", DemoPrefix + "%");
            connection.Execute("DELETE FROM BriefingMail WHERE ThreadId LIKE ?", DemoPrefix + "%");
        }).ConfigureAwait(false);
        provider.GetRequiredService<IMessenger>().Send(new IntelligenceMetadataChanged(null, new HashSet<string>(), IntelligenceMetadataChangeScope.MailboxReset));
    }

    private static int Index(string value) => int.Parse(value, CultureInfo.InvariantCulture);

    private static Views.Extras.BriefingOpenItemsPanel Panel(DailyBriefingPresenter presenter)
        => presenter.Panel ?? throw new InvalidOperationException("The briefing panel was not created.");

    private static async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-briefing failed."); }
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(MailFlowAction))]
[JsonSerializable(typeof(List<MailFlowAction>))]
internal sealed partial class DemoJsonContext : JsonSerializerContext;
#endif
