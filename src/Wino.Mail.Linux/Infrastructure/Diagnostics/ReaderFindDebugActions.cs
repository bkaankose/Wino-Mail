#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Menus;
using Wino.Mail.Linux.Views.Mail;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// Find in the open message of the current reader. <c>debug-reader-find</c> <c>as</c>: <c>['open']</c> (the Find command),
/// <c>['ctrl-f']</c> (focus in the body, then the app.search path), <c>['query', text]</c> (types into the entry and waits
/// for the count), <c>['next']</c> and <c>['prev']</c> (Enter and Shift+Enter), <c>['escape']</c> (focus in the body, then
/// Escape through the window's router path), <c>['close']</c> (the close button), <c>['state', path]</c>.
/// </summary>
internal static class ReaderFindDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-reader-find", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) => _ = RunAsync(services(), args.Parameter?.GetStrv(out var _) ?? []);
        application.AddAction(action);
    }

    private static async Task RunAsync(IServiceProvider? services, string[] arguments)
    {
        try
        {
            var command = Argument(arguments, 0);
            var view = ReaderDiagnostics.Current ?? throw new InvalidOperationException("No reader is shown.");
            var bar = view.DebugFindBar ?? throw new InvalidOperationException("The reader has no find box.");
            switch (command)
            {
                case "open":
                    if (view.ViewModel.MenuItems.OfType<MailOperationMenuItem>().FirstOrDefault(static item => item.Operation == MailOperation.Find) is not { } find)
                        throw new InvalidOperationException("The reader offers no Find command.");
                    await view.ViewModel.OperationClickedCommand.ExecuteAsync(find);
                    break;
                case "ctrl-f":
                    view.FocusPrimary();
                    Log($"ctrl-f handled={FindInPageTargets.TryOpen(view.Root.GetRoot() as Gtk.Window)}");
                    break;
                case "query":
                    ((Gtk.Editable)bar.QueryEntry).SetText(Argument(arguments, 1));
                    await Task.Delay(600);
                    break;
                case "next":
                    view.MoveFind(true);
                    await Task.Delay(200);
                    break;
                case "prev":
                    view.MoveFind(false);
                    await Task.Delay(200);
                    break;
                case "escape":
                    view.FocusPrimary();
                    var handled = services?.GetService<GtkNavigationService>()?.Shell is { } shell && ReferenceEquals(shell.Root.GetRoot(), view.Root.GetRoot())
                        ? shell.TryHandleKeyAction(LinuxKeymap.PaneBack)
                        : view.TryCloseFindFromMessage();
                    Log($"escape handled={handled}");
                    break;
                case "close": view.CloseFindAndFocusMessage(); break;
                case "state":
                    var vm = view.ViewModel;
                    var focus = (view.Root.GetRoot() as Gtk.Window)?.GetFocus();
                    DebugActions.WriteText(Argument(arguments, 1),
                        $"open={bar.IsOpen} vmVisible={vm.IsFindVisible} query=\"{bar.Query}\" vmQuery=\"{vm.FindQuery}\" status=\"{bar.StatusText}\" vmStatus=\"{vm.FindStatusText}\" " +
                        $"none={bar.ShowsNoMatches} count={vm.FindMatchCount} canMove={bar.CanMove} canOpen={vm.CanOpenFind} shortcutTaken={vm.IsFindShortcutTakenByUser()} " +
                        $"command={vm.MenuItems.OfType<MailOperationMenuItem>().Any(static item => item.Operation == MailOperation.Find)} focus={focus?.GetType().Name ?? "-"} focusInBar={bar.ContainsFocus(focus)}\n");
                    break;
                default: throw new ArgumentException($"'{command}' is not a debug-reader-find command.");
            }
            Log($"done {command} status={bar.StatusText}");
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-reader-find failed."); }
    }

    private static void Log(string line) => Serilog.Log.Information("reader-find-debug: {Line}", line);

    private static string Argument(string[] arguments, int index)
        => index < arguments.Length ? arguments[index] : throw new ArgumentException($"Argument {index} is missing.");
}
#endif
