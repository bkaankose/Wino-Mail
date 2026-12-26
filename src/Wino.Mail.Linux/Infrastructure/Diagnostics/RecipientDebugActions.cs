#if DEBUG
using Wino.Mail.Controls.Linux.Compose;
using Wino.Mail.Linux.Views.Mail.Compose;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-recipients</c> <c>as</c> on the active composer's token fields (to, cc, bcc): <c>['type', field, text]</c> (sets the
/// entry text: the paste split path runs), <c>['commit', field]</c>, <c>['backspace', field]</c>,
/// <c>['menu', field, index, copy|edit|remove|to|cc|bcc]</c>, <c>['drag', from, index, to]</c> (drops the chip's payload),
/// <c>['clipboard']</c> (logs the clipboard text), <c>['paste', field]</c> (focuses the field's entry and runs GTK's own
/// clipboard paste, the path of Ctrl+V and the context menu), <c>['scroll', field, top|end|fraction]</c>,
/// <c>['probe', 'start'|path]</c> (measures the longest main-loop stall and when the chip count last changed),
/// <c>['dump', path]</c>.
/// </summary>
internal static class RecipientDebugActions
{
    public static void Register(Adw.Application application)
    {
        var action = Gio.SimpleAction.New("debug-recipients", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) => _ = RunAsync(args.Parameter?.GetStrv(out var _) ?? []);
        application.AddAction(action);
    }

    private static async Task RunAsync(string[] arguments)
    {
        try
        {
            var command = Argument(arguments, 0);
            var view = ComposeDebugActions.Current ?? throw new InvalidOperationException("No composer is shown.");
            switch (command)
            {
                case "type":
                    if (Argument(arguments, 1) != "to") view.ViewModel.IsCCBCCVisible = true;
                    Box(view, Argument(arguments, 1)).Entry.SetText(Argument(arguments, 2));
                    break;
                case "commit": Log($"commit {Argument(arguments, 1)}={Box(view, Argument(arguments, 1)).CommitTyped()}"); break;
                case "backspace": Box(view, Argument(arguments, 1)).HandleBackspace(); break;
                case "menu": Box(view, Argument(arguments, 1)).RunChipCommand(int.Parse(Argument(arguments, 2)), Argument(arguments, 3)); break;
                case "drag":
                {
                    var from = Box(view, Argument(arguments, 1));
                    var payload = from.DragPayload(int.Parse(Argument(arguments, 2)));
                    Log($"drop accepted={Box(view, Argument(arguments, 3)).AcceptDrop(payload)}");
                    break;
                }
                case "paste":
                {
                    if (Argument(arguments, 1) != "to") view.ViewModel.IsCCBCCVisible = true;
                    var box = Box(view, Argument(arguments, 1));
                    box.FocusEntry();
                    if (box.Entry.GetDelegate() is not Gtk.Widget editable || !editable.ActivateAction("clipboard.paste", null))
                        throw new InvalidOperationException("clipboard.paste did not run.");
                    break;
                }
                case "scroll":
                {
                    var vertical = ((Gtk.ScrolledWindow)Box(view, Argument(arguments, 1)).Root).GetVadjustment();
                    var end = vertical.GetUpper() - vertical.GetPageSize();
                    var where = Argument(arguments, 2);
                    vertical.SetValue(where == "top" ? 0 : where == "end" ? end : end * double.Parse(where, System.Globalization.CultureInfo.InvariantCulture));
                    Log($"scroll {where} value={vertical.GetValue():0} upper={vertical.GetUpper():0} page={vertical.GetPageSize():0}");
                    break;
                }
                case "probe":
                    if (Argument(arguments, 1) == "start") StallProbe.Start(view);
                    else DebugActions.WriteText(Argument(arguments, 1), StallProbe.Stop() + "\n");
                    break;
                case "clipboard":
                    var text = await view.Root.GetClipboard().ReadTextAsync();
                    Log($"clipboard '{text}'");
                    break;
                case "dump":
                {
                    await view.SyncAllRecipientsAsync(false);
                    var vm = view.ViewModel;
                    static string Join(IEnumerable<Wino.Core.Domain.Entities.Shared.AccountContact> items) => string.Join(",", items.Select(static c => c.Address));
                    var lines = $"{view.ToBox}\n{view.CcBox}\n{view.BccBox}\nvm to={Join(vm.ToItems)} cc={Join(vm.CCItems)} bcc={Join(vm.BCCItems)} ccbcc={vm.IsCCBCCVisible}\n" +
                        $"error to={view.ToBox.Entry.HasCssClass("error")} chips={WinoLiveObjects.Instances(nameof(WinoRecipientChip)).Length} boxes={WinoLiveObjects.Instances(nameof(WinoRecipientTokenBox)).Length}\n";
                    DebugActions.WriteText(Argument(arguments, 1), lines);
                    break;
                }
                default: throw new ArgumentException($"'{command}' is not a debug-recipients command.");
            }
            Log("done " + command);
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-recipients failed."); }
    }

    /// <summary>A high-priority 1 ms timer: the longest gap between its runs is the longest time the main loop was busy.</summary>
    private static class StallProbe
    {
        private static uint _source;
        private static long _started, _last, _longest, _longestAt, _chipsChangedAt;
        private static int _chips;

        public static void Start(ComposeView view)
        {
            Stop();
            _started = _last = System.Diagnostics.Stopwatch.GetTimestamp();
            _longest = _longestAt = _chipsChangedAt = 0;
            _chips = Count(view);
            _source = GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_HIGH, 1, () =>
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (now - _last > _longest) { _longest = now - _last; _longestAt = now - _started; }
                _last = now;
                var chips = Count(view);
                if (chips != _chips) { _chips = chips; _chipsChangedAt = now - _started; }
                return true;
            });
        }

        public static string Stop()
        {
            if (_source != 0) GLib.Functions.SourceRemove(_source);
            _source = 0;
            static double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            return $"longestStallMs={Ms(_longest):0} atMs={Ms(_longestAt):0} lastChipChangeMs={Ms(_chipsChangedAt):0} chips={_chips}";
        }

        private static int Count(ComposeView view) => view.ToBox.ChipCount + view.CcBox.ChipCount + view.BccBox.ChipCount;
    }

    private static WinoRecipientTokenBox Box(ComposeView view, string field) => field switch
    {
        "to" => view.ToBox,
        "cc" => view.CcBox,
        "bcc" => view.BccBox,
        _ => throw new ArgumentException($"'{field}' is not a recipient field.")
    };

    private static void Log(string line) => Serilog.Log.Information("recipients-debug: {Line}", line);

    private static string Argument(string[] arguments, int index)
        => index < arguments.Length ? arguments[index] : throw new ArgumentException($"Argument {index} is missing.");
}
#endif
