#if DEBUG
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models;
using Wino.Mail.Linux.Infrastructure.CommandPalette;
using Wino.Mail.Linux.Views.Settings;
using Wino.Mail.ViewModels.CommandPalette;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-palette</c> <c>as</c>, registered by <see cref="LinuxCommandPaletteCoordinator"/> when the app runs with
/// <c>--debug-actions</c>. Verbs: <c>toggle</c> (the shortcut's message, as the accelerator sends it), <c>open</c>,
/// <c>close</c>, <c>type &lt;text&gt;</c> (sets the entry's text), <c>key &lt;accelerator&gt;</c> (a key through the palette's
/// key handler, such as <c>Down</c>, <c>Return</c>, <c>Escape</c>, <c>Tab</c>, <c>&lt;Control&gt;p</c>, <c>&lt;Alt&gt;Up</c> or the
/// palette's own shortcut), <c>click &lt;row id&gt;</c> (the list's click path), <c>pin &lt;row id&gt;</c> (the pin button),
/// <c>choose &lt;value&gt;</c> (picks a value in the inline choice being edited), <c>rows</c> (one line per row: kind,
/// selection, title and state), <c>conflict &lt;accelerator&gt;</c> (the recorder's check), <c>accel</c> (what the application
/// action has), <c>settings-arm</c>, <c>settings-key &lt;accelerator&gt;</c> and <c>settings-state</c> (the settings page's
/// recorder) and <c>state</c>. One log line <c>Debug action debug-palette &lt;verb&gt;: &lt;result&gt;</c>; a last argument
/// ending in .txt also receives it. The query runs asynchronously: wait a moment after <c>type</c> before <c>rows</c>.
/// </summary>
internal static class CommandPaletteDebugActions
{
    public static void Register(Adw.Application application, IServiceProvider services)
    {
        if (application.LookupAction("debug-palette") is not null) return;
        var action = Gio.SimpleAction.New("debug-palette", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) => _ = RunAsync(services, args.Parameter?.GetStrv(out _) ?? []);
        application.AddAction(action);
    }

    private static async Task RunAsync(IServiceProvider services, string[] arguments)
    {
        var verb = arguments.Length > 0 ? arguments[0] : string.Empty;
        string? path = arguments.Length > 1 && arguments[^1].EndsWith(".txt", StringComparison.Ordinal) ? arguments[^1] : null;
        var argument = arguments.Length > 1 && (path is null || arguments.Length > 2) ? arguments[1] : string.Empty;
        string result;
        try
        {
            var coordinator = services.GetRequiredService<LinuxCommandPaletteCoordinator>();
            var host = coordinator.Host ?? throw new InvalidOperationException("the palette host does not exist");
            var controller = coordinator.Controller ?? throw new InvalidOperationException("the palette controller does not exist");
            var viewModel = controller.ViewModel;
            switch (verb)
            {
                case "toggle":
                    services.GetRequiredService<IMessenger>().Send(new CommandPaletteToggleRequested());
                    await Task.Delay(300);
                    result = State(coordinator, host, controller);
                    break;
                case "open":
                    await controller.OpenAsync();
                    result = State(coordinator, host, controller);
                    break;
                case "close":
                    controller.Close();
                    result = State(coordinator, host, controller);
                    break;
                case "type":
                    viewModel.Query = argument;
                    result = $"query='{viewModel.Query}'";
                    break;
                case "key":
                    if (!ShortcutKeys.TryParseAccelerator(argument, out var keyval, out var state)) throw new ArgumentException($"'{argument}' is not an accelerator.");
                    result = $"handled={host.View.KeyPressed(keyval, 0, state)} {State(coordinator, host, controller)}";
                    break;
                case "click":
                    var index = IndexOf(host, argument);
                    host.View.Activate((uint)index);
                    await Task.Delay(300);
                    result = State(coordinator, host, controller);
                    break;
                case "pin":
                    await viewModel.TogglePinAsync(host.View.Model[IndexOf(host, argument)]);
                    result = $"footer='{viewModel.FooterText}'";
                    break;
                case "choose":
                    var editing = viewModel.Rows.FirstOrDefault(static row => row.IsEditingChoice) ?? throw new InvalidOperationException("no choice is being edited");
                    await viewModel.ApplyChoiceAsync(editing, argument);
                    result = $"value={editing.SelectedOptionValue} editing={viewModel.IsEditingChoice}";
                    break;
                case "rows":
                    result = Rows(host);
                    break;
                case "conflict":
                    if (!ShortcutKeys.TryParseAccelerator(argument, out var conflictKey, out var conflictState) || ShortcutKeys.KeyName(conflictKey) is not { } name)
                        throw new ArgumentException($"'{argument}' is not an accelerator.");
                    var gesture = new HotKeyGesture(name, ShortcutKeys.Modifiers(conflictState));
                    result = $"platform='{host.FindPlatformConflict(gesture)}' shared='{await services.GetRequiredService<ICommandPaletteService>().GetShortcutConflictAsync(gesture)}'";
                    break;
                case "accel":
                    var application = Gio.Application.GetDefault() as Gtk.Application;
                    var action = application?.LookupAction(AppActions.CommandPalette) as Gio.SimpleAction;
                    result = $"accels=[{string.Join(",", application?.GetAccelsForAction(AppActions.Detailed(AppActions.CommandPalette)) ?? [])}] enabled={action?.GetEnabled()} expected={coordinator.Accelerator ?? "-"}";
                    break;
                case "settings-arm":
                    (CommandPaletteSettingsPage.DebugCurrent ?? throw new InvalidOperationException("the settings page is not open")).DebugArm();
                    result = CommandPaletteSettingsPage.DebugCurrent.DebugState();
                    break;
                case "settings-key":
                    var page = CommandPaletteSettingsPage.DebugCurrent ?? throw new InvalidOperationException("the settings page is not open");
                    if (!ShortcutKeys.TryParseAccelerator(argument, out var settingsKey, out var settingsState)) throw new ArgumentException($"'{argument}' is not an accelerator.");
                    var consumed = page.HandleKey(settingsKey, settingsState);
                    await Task.Delay(300);
                    result = $"consumed={consumed} {page.DebugState()}";
                    break;
                case "settings-state":
                    result = CommandPaletteSettingsPage.DebugCurrent?.DebugState() ?? "the settings page is not open";
                    break;
                default:
                    result = State(coordinator, host, controller);
                    break;
            }
        }
        catch (Exception exception)
        {
            result = "error: " + exception.Message;
        }
        Serilog.Log.Information("Debug action debug-palette {Verb}: {Result}", verb, result);
        if (path is not null) DebugActions.WriteText(path, result);
    }

    private static int IndexOf(LinuxCommandPaletteHost host, string id)
    {
        var model = host.View.Model;
        for (var index = 0; index < model.Count; index++)
        {
            if (model[index].IsItem && model[index].Id == id) return index;
        }
        throw new ArgumentException($"No row has the id '{id}'.");
    }

    private static string State(LinuxCommandPaletteCoordinator coordinator, LinuxCommandPaletteHost host, CommandPaletteController controller)
    {
        var vm = controller.ViewModel;
        return $"open={controller.IsOpen} {host.Describe()} accel={coordinator.Accelerator ?? "-"} query='{vm.Query}' scope='{vm.ScopeLabel}' " +
               $"rows={vm.Rows.Count} selected={vm.Selected?.Id ?? "-"} editing={vm.IsEditingChoice} empty={vm.IsEmpty} footer='{vm.FooterText}'";
    }

    private static string Rows(LinuxCommandPaletteHost host)
    {
        var text = new StringBuilder();
        var model = host.View.Model;
        for (var index = 0; index < model.Count; index++)
        {
            var row = model[index];
            if (row.IsSectionHeader) text.Append("== ").AppendLine(row.Title);
            else if (row.IsHeader) text.Append("# ").Append(row.Title).Append(row.IsAccountHeader ? $" <{row.AccountAddress}> avatar" : string.Empty).AppendLine();
            else
            {
                text.Append(row.IsSelected ? "> " : "  ").Append(row.Id).Append(" | ").Append(row.Title);
                if (row.HasSubtitle) text.Append(" | ").Append(row.Subtitle);
                if (row.HasAccountIcon) text.Append(" [badge]");
                if (row.HasUnreadCount) text.Append(" unread=").Append(row.UnreadCount);
                if (row.HasShortcut) text.Append(" key=").Append(row.ShortcutText);
                if (row.IsToggle) text.Append(" on=").Append(row.IsOn);
                if (row.IsChoice) text.Append(" value=").Append(row.SelectedOptionTitle).Append(row.IsEditingChoice ? " (editing)" : string.Empty);
                if (row.IsPinned) text.Append(" pinned");
                if (!row.IsEnabled) text.Append(" disabled");
                var cell = host.View.CellOf(row);
                text.Append(cell is null ? " (unbound)" : string.Empty).AppendLine();
            }
        }
        return text.ToString();
    }
}
#endif
