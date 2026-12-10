#if DEBUG
using System.Globalization;
using Wino.Mail.Linux.Views.Common;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Mail.Linux.Views.Mail;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-ai-suggest</c> <c>as</c> drives the local model's suggestions, because Wayland lets no agent type keys. A
/// presenter is named <c>todo</c>, <c>quickevent</c> or <c>eventtitle</c>: <c>['type', name, text]</c> sets the input's
/// text (the real text-changed path runs); <c>['key', name, 'escape'|'review'|'altdown']</c> runs the input's key path;
/// <c>['line', name]</c> clicks the line; <c>['remove', name]</c> clicks its remove button; <c>['toggle', name, index]</c>
/// and <c>['done', name]</c> drive the review popover; <c>['review-shot', name, path]</c> captures it (a popover is a surface of
/// its own, which the window screenshot leaves out); <c>['state', name, path]</c> writes the state. The snooze, send later
/// and follow-up dialog's box: <c>['typed', text]</c>, <c>['typed-escape']</c>, <c>['typed-enter']</c>. The reader's row:
/// <c>['reader-invoke', index]</c>, <c>['reader-dismiss']</c>. Results go to the log.
/// </summary>
internal static class SmartSuggestionDebugActions
{
    public static void Register(Adw.Application application)
    {
        var action = Gio.SimpleAction.New("debug-ai-suggest", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) => Run(args.Parameter?.GetStrv(out var _) ?? []);
        application.AddAction(action);
    }

    private static void Run(string[] arguments)
    {
        var verb = Argument(arguments, 0);
        try
        {
            string result;
            switch (verb)
            {
                case "type":
                {
                    var presenter = Presenter(arguments);
                    var editable = presenter.Target as Gtk.Editable ?? throw new InvalidOperationException("The input is not editable.");
                    presenter.Target.GrabFocus();
                    editable.SetText(Argument(arguments, 2));
                    editable.SetPosition(-1);
                    result = "typed";
                    break;
                }
                case "key":
                {
                    var presenter = Presenter(arguments);
                    var (keyval, state) = Argument(arguments, 2) switch
                    {
                        "escape" => ((uint)Gdk.Constants.KEY_Escape, (Gdk.ModifierType)0),
                        "review" => ((uint)Gdk.Constants.KEY_period, Gdk.ModifierType.ControlMask),
                        "altdown" => ((uint)Gdk.Constants.KEY_Down, Gdk.ModifierType.AltMask),
                        var other => throw new ArgumentException($"Unknown key '{other}'."),
                    };
                    result = $"handled={presenter.HandleKey(keyval, state)}";
                    break;
                }
                case "line":
                    Presenter(arguments).Source.OpenReviewFromLineCommand.Execute(null);
                    result = "line clicked";
                    break;
                case "remove":
                    Presenter(arguments).Source.DismissCommand.Execute(null);
                    result = "remove clicked";
                    break;
                case "toggle":
                    Presenter(arguments).DebugReview.DebugToggle(int.Parse(Argument(arguments, 2), CultureInfo.InvariantCulture));
                    result = "toggled";
                    break;
                case "done":
                    Presenter(arguments).DebugReview.DebugDone();
                    result = "done";
                    break;
                case "review-shot":
                    PopoverDebug.Capture(Presenter(arguments).DebugReview.DebugPopover, Argument(arguments, 2));
                    result = "captured";
                    break;
                case "state":
                    result = Presenter(arguments).Describe();
                    if (arguments.Length > 2) DebugActions.WriteText(arguments[2], result + "\n");
                    break;
                case "typed":
                    Snooze().TypeText(Argument(arguments, 1));
                    result = "typed";
                    break;
                case "typed-escape":
                    Snooze().TypedEscape();
                    result = Snooze().Describe();
                    break;
                case "typed-enter":
                    Snooze().TypedEnter();
                    result = "enter";
                    break;
                case "reader-invoke":
                    (ReaderDiagnostics.Current?.DebugSuggestionRow ?? throw new InvalidOperationException("No reader is shown."))
                        .DebugInvoke(int.Parse(Argument(arguments, 1), CultureInfo.InvariantCulture));
                    result = "invoked";
                    break;
                case "reader-dismiss":
                    (ReaderDiagnostics.Current ?? throw new InvalidOperationException("No reader is shown.")).ViewModel.DismissReaderSuggestionsCommand.Execute(null);
                    result = "dismissed";
                    break;
                default:
                    throw new ArgumentException($"Unknown verb '{verb}'.");
            }

            Serilog.Log.Information("Debug action: ai-suggest {Verb}: {Result}", verb, result);
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Debug action debug-ai-suggest {Verb} failed.", verb);
        }
    }

    private static SuggestionPresenter Presenter(string[] arguments)
    {
        var name = Argument(arguments, 1);
        return SuggestionPresenter.Registry.TryGetValue(name, out var reference) && reference.TryGetTarget(out var presenter)
            ? presenter
            : throw new InvalidOperationException($"No suggestion presenter named '{name}' is shown.");
    }

    private static SnoozeMailDialog.DebugForm Snooze()
        => SnoozeMailDialog.Debug ?? throw new InvalidOperationException("No Snooze, Send later or Follow-up dialog is open.");

    private static string Argument(string[] arguments, int index)
        => index < arguments.Length ? arguments[index] : string.Empty;
}
#endif
