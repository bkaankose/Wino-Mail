#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Linux.Views.Account;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Mail.Linux.Views.Settings;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-business</c> <c>as</c>: state (the organization state the coordinator holds), page (what the open
/// Team and Business page shows); signin [join] opens the work email dialog through the dialog service, and while it is
/// open dialog (what it shows), set email|code value, run send|replace|back|resend|verify|join|cancel-request|retry,
/// invite i, close; setup (the app lock setup screen), setup-pin pin confirmation, setup-signout; reader (the organization bars of the open message), bar report|block, link url [text]; report-sample (presents the Report to IT dialog with sample details and logs the choice), report (the open Report to IT dialog), report-reason phishing|spam|other, report-junk on|off, report-send, report-cancel; notify-actions first second sets the two new-mail notification actions (MailOperation names); composer (the organization footer notice of the open composer); work clicks "Sign in with a work email" in the open Wino Account sign-in dialog. Typed values are
/// never logged. One log line <c>Debug action debug-business &lt;verb&gt;: &lt;result&gt;</c>; a last
/// argument ending in .txt also receives it.
/// </summary>
internal static class BusinessDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-business", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) => _ = RunAsync(services, args.Parameter?.GetStrv(out _) ?? []);
        application.AddAction(action);
    }

    private static async Task RunAsync(Func<IServiceProvider?> services, string[] arguments)
    {
        var verb = arguments.Length > 0 ? arguments[0] : string.Empty;
        string? path = arguments.Length > 1 && arguments[^1].EndsWith(".txt", StringComparison.Ordinal) ? arguments[^1] : null;
        string result;
        try
        {
            var provider = services() ?? throw new InvalidOperationException("no services");
            var dispatcher = provider.GetRequiredService<IDispatcher>();
            var value = arguments.Length > 2 ? arguments[2] : string.Empty;
            var argument = arguments.Length > 1 ? arguments[1] : string.Empty;
            switch (verb)
            {
                case "page":
                    result = BusinessPage.Current?.Describe() ?? "no business page";
                    break;
                case "signin":
                    var account = await provider.GetRequiredService<IMailDialogService>().ShowBusinessSignInDialogAsync(argument == "join");
                    result = "dialog ended, account " + (account is null ? "none" : "present");
                    break;
                case "dialog":
                    result = BusinessSignInDialog.Current?.Describe() ?? "no dialog";
                    break;
                case "set":
                    await dispatcher.ExecuteOnUIThread(() => BusinessSignInDialog.Current?.DebugSet(argument, value));
                    result = "set " + argument;
                    break;
                case "run":
                    await dispatcher.ExecuteOnUIThread(() => BusinessSignInDialog.Current?.DebugRun(argument));
                    result = "ran " + argument;
                    break;
                case "invite" when int.TryParse(argument, out var index):
                    await dispatcher.ExecuteOnUIThread(() => BusinessSignInDialog.Current?.DebugAcceptInvite(index));
                    result = "invite " + index;
                    break;
                case "close":
                    await dispatcher.ExecuteOnUIThread(() => BusinessSignInDialog.Current?.DebugClose());
                    result = "closed";
                    break;
                case "work":
                    await dispatcher.ExecuteOnUIThread(() => WinoAccountLoginDialog.Current?.DebugWorkEmail());
                    result = "work email requested";
                    break;
                case "setup":
                    result = await SetupAsync(provider, dispatcher, null);
                    break;
                case "setup-pin":
                    result = await SetupAsync(provider, dispatcher, screen => screen.DebugTurnOn(argument, value));
                    break;
                case "reader":
                    result = await OnUI(dispatcher, () => ReaderDiagnostics.Current?.Describe() is { } text
                        ? string.Join(" | ", text.Split(Environment.NewLine).Where(line => line.StartsWith("organization", StringComparison.Ordinal) || line.StartsWith("privacy", StringComparison.Ordinal)))
                        : "no reader");
                    break;
                case "bar":
                    result = await OnUI(dispatcher, () => ReaderDiagnostics.Current?.DebugClickOrganization(argument) ?? "no reader");
                    break;
                case "link":
                    await dispatcher.ExecuteOnUIThread(() => ReaderDiagnostics.Current?.DebugOpenLink(new Uri(argument), value.Length > 0 ? value : null));
                    result = "link opened";
                    break;
                case "notify-actions" when Enum.TryParse<Core.Domain.Enums.MailOperation>(argument, out var firstAction)
                    && Enum.TryParse<Core.Domain.Enums.MailOperation>(value, out var secondAction):
                    var preferences = provider.GetRequiredService<IPreferencesService>();
                    preferences.FirstMailNotificationAction = firstAction;
                    preferences.SecondMailNotificationAction = secondAction;
                    result = $"notification actions {preferences.FirstMailNotificationAction}, {preferences.SecondMailNotificationAction}";
                    break;
                case "report-sample":
                    // Only an organization with the report portal (Wino Business) reaches this dialog from the reader.
                    var choice = await provider.GetRequiredService<IMailDialogService>().ShowReportToOrganizationDialogAsync(new(
                        "Sample Organization", "Dave Greenmail <dave@greenmail.test>", "Large attachment for streaming tests", "10/11/2026 09:27",
                        "SPF pass, DKIM none, DMARC none", new List<string> { "greenmail.test" }, new List<string> { "diagram.png", "large-5MiB.bin" }, "it@team.test",
                        new List<string> { "Flagged by your organization" }));
                    result = choice is null ? "report cancelled" : $"reason={choice.Reason} junk={choice.MoveToJunk} alsoEmail={choice.AlsoEmailFullMessage}";
                    break;
                case "report":
                    result = await OnUI(dispatcher, () => ReportToOrganizationDialog.Debug?.Describe() ?? "no report dialog");
                    break;
                case "report-reason":
                    result = await OnUI(dispatcher, () => { ReportToOrganizationDialog.Debug?.SetReason(argument); return ReportToOrganizationDialog.Debug?.Describe() ?? "no report dialog"; });
                    break;
                case "report-junk":
                    result = await OnUI(dispatcher, () => { ReportToOrganizationDialog.Debug?.SetMoveToJunk(argument == "on"); return ReportToOrganizationDialog.Debug?.Describe() ?? "no report dialog"; });
                    break;
                case "report-send" or "report-cancel":
                    result = await OnUI(dispatcher, () =>
                    {
                        if (ReportToOrganizationDialog.Debug is not { } dialog) return "no report dialog";
                        dialog.Respond(verb == "report-send");
                        return verb;
                    });
                    break;
                case "composer":
                    result = await OnUI(dispatcher, () => ComposeDebugActions.Current?.DebugOrganizationFooter() ?? "no composer");
                    break;
                case "setup-signout":
                    var screenToSignOut = provider.GetRequiredService<AppLockCoordinator>().SetupScreen;
                    if (screenToSignOut is null) { result = "no setup screen"; break; }
                    await screenToSignOut.DebugSignOutAsync();
                    result = "signed out";
                    break;
                default:
                    result = State(provider);
                    break;
            }
        }
        catch (Exception exception)
        {
            result = "error: " + exception.Message;
        }
        Serilog.Log.Information("Debug action debug-business {Verb}: {Result}", verb, result);
        if (path is not null) DebugActions.WriteText(path, result);
    }

    private static async Task<string> OnUI(IDispatcher dispatcher, Func<string> read)
    {
        var text = string.Empty;
        await dispatcher.ExecuteOnUIThread(() => text = read());
        return text;
    }

    private static async Task<string> SetupAsync(IServiceProvider provider, IDispatcher dispatcher, Action<Views.AppLock.AppLockRequiredScreen>? act)
    {
        var text = string.Empty;
        await dispatcher.ExecuteOnUIThread(() =>
        {
            var coordinator = provider.GetRequiredService<AppLockCoordinator>();
            if (coordinator.SetupScreen is { } screen) act?.Invoke(screen);
            text = $"setupScreen={coordinator.SetupScreen is not null} locked={coordinator.IsLocked} error='{coordinator.SetupScreen?.ErrorText}' "
                + $"appLockOn={provider.GetRequiredService<IAppLockService>().IsEnabled}";
        });
        return text;
    }

    private static string State(IServiceProvider provider)
    {
        var coordinator = provider.GetRequiredService<IOrganizationShellCoordinator>();
        var state = coordinator.Current;
        return $"enabled={coordinator.IsEnabled} member={state.IsMember} active={state.IsActive} name='{state.OrganizationName}' tier='{state.Tier}' "
            + $"role='{state.Role}' requireAppLock={state.RequireAppLock} setupRequired={coordinator.IsAppLockSetupRequired} "
            + $"prompt={coordinator.ShouldPromptForAppLock} invites={state.PendingInviteCount} title='{state.SettingsTitle}'";
    }
}
#endif
