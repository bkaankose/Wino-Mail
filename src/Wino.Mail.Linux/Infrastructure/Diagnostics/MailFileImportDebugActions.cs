#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// The import from an Outlook data file: <c>debug-mail-file-import</c> (<c>as</c>) <c>['open', file]</c> opens the dialog in
/// place of the file picker and starts the import it returns, <c>['state', path]</c> writes the dialog and the progress,
/// <c>['toggle', folder]</c> clicks a folder's check box, <c>['confirm']</c> presses Import, <c>['cancel']</c> stops the import.
/// </summary>
internal static class MailFileImportDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-mail-file-import", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) => Observe(RunAsync(services, args.Parameter?.GetStrv(out _) ?? []));
        application.AddAction(action);
    }

    private static async Task RunAsync(Func<IServiceProvider?> services, string[] parts)
    {
        var provider = services() ?? throw new InvalidOperationException("The app has not started.");
        var importer = provider.GetRequiredService<IMailFileImportService>();
        var value = parts.Length > 1 ? parts[1] : string.Empty;

        switch (parts.Length > 0 ? parts[0] : string.Empty)
        {
            case "open":
                if (await provider.GetRequiredService<IMailDialogService>().ShowMailFileImportDialogAsync(value) is { } request)
                    await importer.StartAsync(request);
                break;
            case "state":
                DebugActions.WriteText(value, $"{MailFileImportDialog.DebugDescribe()}progress={importer.Progress}\n");
                break;
            case "toggle":
                Serilog.Log.Information("Debug action: mail file import toggle {Result}.", MailFileImportDialog.DebugToggle(value));
                break;
            case "confirm":
                MailFileImportDialog.DebugConfirm();
                break;
            case "cancel":
                importer.Cancel();
                break;
            default:
                throw new ArgumentException($"Unknown debug-mail-file-import operation '{string.Join(' ', parts)}'.");
        }
    }

    private static async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-mail-file-import failed."); }
    }
}
#endif
