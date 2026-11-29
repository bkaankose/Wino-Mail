#if DEBUG
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-agenda</c> (<c>as</c>), the Agenda pane:
/// <list type="bullet">
/// <item><c>['enable', 'on'|'off']</c>: the Calendar setting "Agenda in the title bar" (the header button follows it).</item>
/// <item><c>['toggle']</c>, <c>['open']</c>, <c>['close']</c>: the header button's path; open and close act only when needed.</item>
/// <item><c>['state', path]</c>: availability, shown state, the panel's state, days, events and the focused row, written to the file.</item>
/// <item><c>['activate', i]</c>: Enter or a click on the i-th event row (0-based, events only); <c>['focus', i]</c> moves the keyboard focus to it.</item>
/// <item><c>['join', i]</c>: the Join button of the i-th event row; <c>['new-event']</c>, <c>['open-calendar']</c>, <c>['retry']</c>, <c>['focus-first']</c>.</item>
/// </list>
/// </summary>
internal static class AgendaDebugActions
{
    private const string Name = "debug-agenda";

    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New(Name, GLib.VariantType.New("as"));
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
        var op = parts.Length > 0 ? parts[0] : string.Empty;
        var value = parts.Length > 1 ? parts[1] : string.Empty;
        await dispatcher.ExecuteOnUIThread(() =>
        {
            var shell = provider.GetRequiredService<GtkNavigationService>().Shell ?? throw new InvalidOperationException("No shell.");
            switch (op)
            {
                case "enable": provider.GetRequiredService<IPreferencesService>().IsAgendaPaneEnabled = value == "on"; break;
                case "toggle": shell.ToggleAgenda(); break;
                case "open":
                    if (!shell.DebugAgendaShown) shell.ToggleAgenda();
                    break;
                case "close":
                    if (shell.DebugAgendaShown) shell.ToggleAgenda();
                    break;
                case "activate":
                {
                    var panel = Panel(shell);
                    panel.Activate(EventPosition(panel, value));
                    break;
                }
                case "focus":
                {
                    var panel = Panel(shell);
                    panel.FocusRow(EventPosition(panel, value));
                    break;
                }
                case "join":
                {
                    var panel = Panel(shell);
                    var item = panel.EventAt(EventPosition(panel, value)) ?? throw new InvalidOperationException("No event at that row.");
                    if (!item.IsOnline) throw new InvalidOperationException("That event has no Join button.");
                    panel.Join(item);
                    break;
                }
                case "new-event": Panel(shell).ViewModel.NewEventCommand.Execute(null); break;
                case "open-calendar": Panel(shell).ViewModel.OpenCalendarCommand.Execute(null); break;
                case "retry": Panel(shell).ViewModel.RetryCommand.Execute(null); break;
                case "focus-first": Panel(shell).FocusFirst(); break;
                case "state":
                    DebugActions.WriteText(value,
                        $"offered={shell.DebugAgendaOffered} shown={shell.DebugAgendaShown} briefingShown={shell.DebugBriefingShown} overlay={shell.DebugBriefingOverlay} "
                        + $"available={shell.DebugAgendaViewModel?.IsAvailable.ToString() ?? "-"}\n"
                        + shell.DescribeHeader() + "\n"
                        + (shell.DebugAgendaPanel?.Describe() ?? "no panel"));
                    break;
                default: throw new ArgumentException($"Unknown {Name} operation '{op}'.");
            }
        });
        Serilog.Log.Information("Debug action: agenda {Operation} {Value} done.", op, value);
    }

    private static Views.Extras.AgendaPanel Panel(Views.Shell.ShellView shell)
        => shell.DebugAgendaPanel ?? throw new InvalidOperationException("The agenda panel was not created; open it first.");

    private static uint EventPosition(Views.Extras.AgendaPanel panel, string value)
    {
        var index = int.Parse(value, CultureInfo.InvariantCulture);
        var positions = panel.EventPositions();
        if (index < 0 || index >= positions.Count) throw new ArgumentOutOfRangeException(nameof(value), $"The agenda shows {positions.Count} events.");
        return positions[index];
    }

    private static async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-agenda failed."); }
    }
}
#endif
