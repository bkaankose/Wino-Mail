#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Wino.Mail.ViewModels.Data;
using Wino.Services.Interfaces;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// The read-receipt card of the current reader. <c>debug-read-receipt</c> <c>as</c>: <c>['state', path]</c> writes the
/// card's state, <c>['send']</c>, <c>['dont-send']</c> and <c>['dont-ask-again']</c> press its buttons, <c>['toggle']</c>,
/// <c>['expand']</c> and <c>['collapse']</c> drive the explanation. <c>['simulate', receiptAddress, returnPath?]</c>
/// reloads the open message's MIME with a <c>Disposition-Notification-To</c> header and runs the shared check on it, so
/// the card can be shown without a requesting message; a return path other than the receipt address shows the caution.
/// </summary>
internal static class ReadReceiptDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-read-receipt", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) => _ = RunAsync(services(), args.Parameter?.GetStrv(out var _) ?? []);
        application.AddAction(action);
    }

    private static async Task RunAsync(IServiceProvider? services, string[] arguments)
    {
        try
        {
            var command = Argument(arguments, 0);
            var view = ReaderDiagnostics.Current ?? throw new InvalidOperationException("No reader is shown.");
            var card = view.DebugReadReceipt ?? throw new InvalidOperationException("The reader has no read-receipt card.");
            var vm = view.ViewModel.ReadReceipt;
            switch (command)
            {
                case "state": DebugActions.WriteText(Argument(arguments, 1), card.Describe() + "\n"); break;
                case "send": card.Send(); break;
                case "dont-send": card.DontSend(); break;
                case "dont-ask-again": card.DontAskAgain(); break;
                case "toggle": card.Toggle(); break;
                case "expand": vm.IsExpanded = true; break;
                case "collapse": vm.IsExpanded = false; break;
                case "simulate":
                    if (view.ViewModel.CurrentMailItemDisplayInformation is not MailItemViewModel { MailCopy: { AssignedAccount: { } account } mailCopy })
                        throw new InvalidOperationException("The reader shows no mail of an account.");
                    var mime = services?.GetService<IMimeFileService>() ?? throw new InvalidOperationException("No MIME service.");
                    var information = await mime.GetMimeMessageInformationAsync(mailCopy.FileId, account.Id);
                    var message = information.MimeMessage ?? throw new InvalidOperationException("The open message has no MIME.");
                    var receiptAddress = Argument(arguments, 1);
                    message.Headers[HeaderId.DispositionNotificationTo] = receiptAddress;
                    message.Headers[HeaderId.ReturnPath] = $"<{(arguments.Length > 2 ? arguments[2] : receiptAddress)}>";
                    vm.Reset();
                    await vm.LoadAsync(mailCopy, message, [account.Address], CancellationToken.None);
                    break;
                default: throw new ArgumentException($"'{command}' is not a debug-read-receipt command.");
            }
            Serilog.Log.Information("read-receipt-debug: done {Command} {Card}", command, card.Describe());
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-read-receipt failed."); }
    }

    private static string Argument(string[] arguments, int index)
        => index < arguments.Length ? arguments[index] : throw new ArgumentException($"Argument {index} is missing.");
}
#endif
