#if DEBUG
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Menus;
using Wino.Mail.Linux.Views;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Mail.Linux.Views.Mail;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-triage</c> <c>as</c> on the selected mails of <see cref="MailListView.DebugCurrent"/>, through the same request
/// the context menu sends: <c>['ignore']</c>, <c>['stop-ignoring']</c>, <c>['block']</c> (opens Block {address}?),
/// <c>['unblock']</c>; <c>['block-dialog-state', path]</c>, <c>['block-dialog-check', 'on'|'off']</c>,
/// <c>['block-dialog-confirm']</c> and <c>['block-dialog-cancel']</c> drive the open alert; <c>['infobar-action']</c> clicks the action
/// button of the main window's info bar (Stop ignoring, Undo, Configure); <c>['state', path]</c> writes the selection's
/// conversations, whether each is ignored and its sender blocked, the triage items of the shared context menu and of the open reader's
/// More menu, and the info bar.
/// </summary>
internal static class TriageDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services, Func<MainWindow?> window)
    {
        var action = Gio.SimpleAction.New("debug-triage", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) => Run(services, window, args.Parameter?.GetStrv(out var _) ?? []);
        application.AddAction(action);
    }

    private static void Run(Func<IServiceProvider?> services, Func<MainWindow?> window, string[] arguments)
    {
        var verb = arguments.Length > 0 ? arguments[0] : string.Empty;
        try
        {
            var provider = services() ?? throw new InvalidOperationException("No services.");
            string result;
            switch (verb)
            {
                case "ignore":
                    result = Start(Request(MailOperation.Ignore));
                    break;
                case "stop-ignoring":
                    result = Start(Request(MailOperation.StopIgnoring));
                    break;
                case "block":
                    result = Start(Request(MailOperation.BlockSender));
                    break;
                case "unblock":
                    result = Start(Request(MailOperation.UnblockSender));
                    break;
                case "block-dialog-state":
                    result = BlockSenderDialog.Debug?.Describe() ?? "no dialog";
                    DebugActions.WriteText(Argument(arguments, 1), result + "\n");
                    break;
                case "block-dialog-check":
                    (BlockSenderDialog.Debug ?? throw new InvalidOperationException("No Block sender alert is open.")).SetMoveExisting(Argument(arguments, 1) == "on");
                    result = BlockSenderDialog.Debug?.Describe() ?? string.Empty;
                    break;
                case "block-dialog-confirm":
                    (BlockSenderDialog.Debug ?? throw new InvalidOperationException("No Block sender alert is open.")).Respond(true);
                    result = "Block sender pressed";
                    break;
                case "block-dialog-cancel":
                    (BlockSenderDialog.Debug ?? throw new InvalidOperationException("No Block sender alert is open.")).Respond(false);
                    result = "cancelled";
                    break;
                case "infobar-action":
                    result = ClickInfoBarAction(window);
                    break;
                case "state":
                    result = State(provider, window);
                    DebugActions.WriteText(Argument(arguments, 1), result);
                    break;
                default:
                    throw new ArgumentException("Verbs: ignore, stop-ignoring, block, unblock, block-dialog-state, block-dialog-check, block-dialog-confirm, block-dialog-cancel, infobar-action, state.");
            }
            Serilog.Log.Information("Debug action: triage {Verb}: {Result}", verb, result);
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-triage {Verb} failed.", verb); }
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
            static task => Serilog.Log.Error(task.Exception, "Debug action debug-triage request failed."), TaskContinuationOptions.OnlyOnFaulted);
        return $"{request.Action} mails={request.MailItems.Count()}";
    }

    private static string ClickInfoBarAction(Func<MainWindow?> window)
    {
        var bar = window()?.InfoBars.Bar ?? throw new InvalidOperationException("The window does not exist.");
        var title = bar.ActionTitle ?? throw new InvalidOperationException("The info bar shows no action.");
        if (FindButton(bar.Root, title) is not { } button) throw new InvalidOperationException($"No button '{title}' in the info bar.");
        button.Activate();
        return $"clicked '{title}'";
    }

    internal static Gtk.Button? FindButton(Gtk.Widget widget, string text)
    {
        if (widget is Gtk.Button button && widget.GetVisible() && (button.GetLabel() ?? string.Empty).Replace("_", string.Empty) == text) return button;
        for (var child = widget.GetFirstChild(); child is not null; child = child.GetNextSibling())
        {
            if (FindButton(child, text) is { } found) return found;
        }
        return null;
    }

    private static string State(IServiceProvider provider, Func<MainWindow?> window)
    {
        var text = new StringBuilder();
        var ignored = provider.GetRequiredService<IIgnoredThreadService>();
        var blocks = provider.GetRequiredService<ISenderBlockService>();
        if (MailListView.DebugCurrent is { } view)
        {
            var mails = view.ViewModel.SelectedItems.Select(static item => item.MailCopy).ToList();
            text.Append("selected=").Append(mails.Count).AppendLine();
            foreach (var mail in mails)
            {
                text.Append("mail ").Append(mail.Subject).Append(" | from=").Append(mail.FromAddress).Append(" | thread=").Append(mail.ThreadId ?? "-")
                    .Append(" | folder=").Append(mail.AssignedFolder?.SpecialFolderType.ToString() ?? "-")
                    .Append(" | ignored=").Append(ignored.IsIgnored(mail))
                    .Append(" | sender_blocked=").Append(mail.AssignedAccount is { } account && blocks.IsBlocked(account.Id, mail.FromAddress));
                text.AppendLine();
            }
            if (mails.Count > 0)
            {
                var menu = provider.GetRequiredService<IContextMenuItemService>().GetMailItemContextMenuActions(mails);
                text.Append("context_menu=").AppendLine(Describe(menu));
            }
        }
        else text.AppendLine("list none");

        if (ReaderDiagnostics.Current is { } reader)
            text.Append("reader_more=").AppendLine(Describe(reader.ViewModel.MenuItems.OfType<MailOperationMenuItem>().Where(static item => item.IsSecondaryMenuPreferred)));
        else text.AppendLine("reader none");

        text.Append("infobar=").AppendLine(window()?.InfoBars.Describe() ?? "no window");
        return text.ToString();
    }

    private static string Describe(IEnumerable<MailOperationMenuItem> items)
        => string.Join(", ", items.Where(static item => IsTriage(item.Operation)).Select(static item => $"{item.Operation}({(item.IsEnabled ? "enabled" : "disabled")})"));

    private static bool IsTriage(MailOperation operation)
        => operation is MailOperation.Snooze or MailOperation.Unsnooze or MailOperation.Ignore or MailOperation.StopIgnoring
            or MailOperation.BlockSender or MailOperation.UnblockSender;

    private static string Argument(string[] arguments, int index)
        => index < arguments.Length ? arguments[index] : throw new ArgumentException($"Argument {index} is missing.");
}
#endif
