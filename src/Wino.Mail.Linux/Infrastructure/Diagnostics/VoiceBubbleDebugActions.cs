#if DEBUG
using Wino.Core.Domain;
using Wino.Mail.Controls.Core.AccountIcon;
using Wino.Mail.Controls.Core.VoiceBubble;
using Wino.Mail.Controls.Linux.VoiceBubble;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

internal static partial class ReaderDebugActions
{
    static partial void RegisterVoiceBubble(Adw.Application application, Func<IServiceProvider?> services) => VoiceBubbleDebugActions.Register(application);
}

/// <summary>
/// <c>debug-voice-demo</c> <c>s</c>: opens the undecorated window <c>Voice bubble demo</c> with a <see cref="WinoVoiceBubble"/>
/// and shows a state with sample content, without the microphone or the API: <c>listening</c> (driven by
/// <see cref="VoiceBubbleSimulator"/> on the window's frame clock), <c>analyzing</c>, <c>inline</c>, <c>steps</c>,
/// <c>question</c>, <c>composing</c>, <c>success</c>, <c>failed</c>; <c>hide</c> plays the exit, <c>close</c> closes the window,
/// and a path writes the bubble's state. Bubble events are logged.
/// </summary>
internal static class VoiceBubbleDebugActions
{
    private const string WindowTitle = "Voice bubble demo";
    private const string Phrase = "Archive every newsletter from last week and flag the mail from Burak about the release";

    private static Gtk.Window? _window;
    private static WinoVoiceBubble? _bubble;
    private static VoiceBubbleSimulator? _simulator;
    private static uint _tick;
    private static long _lastFrameUs;

    public static void Register(Adw.Application application)
    {
        var action = Gio.SimpleAction.New("debug-voice-demo", GLib.VariantType.New("s"));
        action.OnActivate += (_, args) =>
        {
            var argument = args.Parameter?.GetString(out var _) ?? string.Empty;
            try
            {
                if (argument == "close") Close();
                else if (argument.Contains('/')) DebugActions.WriteText(argument, _bubble?.Describe() ?? "no bubble");
                else Show(application, argument.Length == 0 ? "listening" : argument.ToLowerInvariant());
                Serilog.Log.Information("Debug action debug-voice-demo {Argument}: {State}", argument, _bubble?.Describe() ?? "closed");
            }
            catch (Exception exception)
            {
                Serilog.Log.Error(exception, "Debug action debug-voice-demo failed.");
            }
        };
        application.AddAction(action);
    }

    private static void Show(Adw.Application application, string state)
    {
        StopFrames();
        var bubble = EnsureWindow(application);

        if (state == "hide")
        {
            bubble.Present(VoiceBubbleState.Hidden);
            return;
        }

        var outlook = new AccountIconInfo(AccountIconProvider.Microsoft, null, "#0F6CBD");
        var gmail = new AccountIconInfo(AccountIconProvider.Google, null, "#16A085");

        switch (state)
        {
            case "listening":
                bubble.InputMode = VoiceBubbleInputMode.Voice;
                bubble.ShowsTranscript = true;
                bubble.Transcript = null;
                bubble.InterimTranscript = null;
                bubble.Present(VoiceBubbleState.Listening);
                _simulator = new VoiceBubbleSimulator();
                _simulator.Speak(Phrase);
                StartFrames();
                break;
            case "analyzing":
                bubble.ShowsTranscript = true;
                bubble.Transcript = Phrase;
                bubble.InterimTranscript = null;
                bubble.Present(VoiceBubbleState.Analyzing);
                break;
            case "inline":
                bubble.ConfirmationGroups = null;
                bubble.ConfirmationSteps = null;
                bubble.ConfirmationText = VoiceBubbleText.FromMarked("Archive **12 newsletters** from last week?");
                bubble.Present(VoiceBubbleState.Confirmation);
                break;
            case "steps":
                bubble.ConfirmationText = null;
                bubble.ConfirmationSteps = null;
                bubble.ConfirmationGroups =
                [
                    new VoiceBubbleStepGroup(VoiceBubbleStepGroupKind.Account, "Work", "burak@contoso.com", [outlook],
                    [
                        new VoiceBubbleStep(VoiceBubbleText.FromMarked("Archive **12 mails** from newsletters"), "Received last week, in Inbox"),
                        new VoiceBubbleStep(VoiceBubbleText.FromMarked("Flag the mail from **Burak** about the release")),
                    ]),
                    new VoiceBubbleStepGroup(VoiceBubbleStepGroupKind.Accounts, "Personal, Family", "2 accounts", [gmail, outlook],
                    [
                        new VoiceBubbleStep(VoiceBubbleText.FromMarked("Archive **3 mails** from newsletters")),
                    ],
                    ["The Family account has no Archive folder."]),
                ];
                bubble.Present(VoiceBubbleState.Confirmation);
                break;
            case "question":
                bubble.QuestionText = "Which account is \"work\"?";
                bubble.QuestionCaption = "Wino remembers your answer.";
                bubble.IsQuestionSearchable = true;
                bubble.ClearQuestionFilter();
                bubble.SetChoices(
                [
                    new VoiceBubbleChoice("h:1", "burak@contoso.com", null, outlook, isHeader: true),
                    new VoiceBubbleChoice("1", "Inbox", "1,204 mails", null),
                    new VoiceBubbleChoice("2", "Projects", "Inbox / Projects", null),
                    new VoiceBubbleChoice("h:3", "alex.morgan@example.com", null, gmail, isHeader: true),
                    new VoiceBubbleChoice("3", "Inbox", null, null),
                    new VoiceBubbleChoice("4", "Receipts", "Archive / Receipts", null),
                ]);
                bubble.Present(VoiceBubbleState.Question);
                break;
            case "composing":
                bubble.InputMode = VoiceBubbleInputMode.Text;
                bubble.ComposedText = string.Empty;
                bubble.ComposePlaceholder = Translator.VoiceBubble_ComposePlaceholder;
                bubble.CanSwitchToVoice = true;
                bubble.InputNotice = Translator.VoiceBubble_VoiceQuotaUsed;
                bubble.Present(VoiceBubbleState.Composing);
                break;
            case "success":
                bubble.SuccessDismissMilliseconds = 6000;
                bubble.Message = VoiceBubbleText.FromMarked("Archived **12 mails**.\nFlagged **1 mail**.");
                bubble.Present(VoiceBubbleState.Success);
                break;
            case "failed":
                bubble.CanRetry = true;
                bubble.Message = VoiceBubbleText.FromMarked(Translator.VoiceBubble_Error_Unavailable);
                bubble.Present(VoiceBubbleState.Failed);
                break;
            default:
                throw new ArgumentException($"Unknown state '{state}'. Use listening, analyzing, inline, steps, question, composing, success, failed, hide or close.");
        }

        _window?.Present();
    }

    private static WinoVoiceBubble EnsureWindow(Adw.Application application)
    {
        if (_bubble is not null) return _bubble;

        var bubble = new WinoVoiceBubble(Program.ApplicationId)
        {
            ListeningText = Translator.VoiceBubble_Listening,
            ConfirmText = Translator.Buttons_Yes,
            DeclineText = Translator.Buttons_No,
            RetryText = Translator.Buttons_TryAgain,
            ConfirmSelectedText = Translator.VoiceBubble_ConfirmSelected,
            NoticeTitle = Translator.VoiceBubble_CantDo,
            QuestionSearchPlaceholder = Translator.VoiceQuestion_Search,
            QuestionEmptyText = Translator.VoiceQuestion_NoMatches,
            QuestionCancelText = Translator.Buttons_Cancel,
        };
        bubble.SendRequested += (_, _) => Log("send");
        bubble.CancelRequested += (_, _) => Log("cancel");
        bubble.ConfirmRequested += (_, _) => Log("confirm");
        bubble.RetryRequested += (_, _) => Log("retry");
        bubble.Dismissed += (_, _) => Log("dismissed");
        bubble.ExitCompleted += (_, _) => Log("exit-completed");
        bubble.SwitchToVoiceRequested += (_, _) => Log("switch-to-voice");
        bubble.QuestionFilterChanged += (_, filter) => Log("filter " + filter);
        bubble.ChoiceSelected += (_, choice) => Log("choice " + choice.Key);
        bubble.ComposedTextChanged += (_, text) => Log("composed " + text);
        bubble.TargetSizeChanged += (_, size) => Log($"size {size.Width}x{size.Height}");

        var window = Gtk.Window.New();
        window.SetTitle(WindowTitle);
        window.SetDecorated(false);
        window.SetResizable(false);
        window.AddCssClass(WinoVoiceBubble.WindowCssClass);
        window.SetChild(bubble.Root);
        window.SetApplication(application);
        WinoA11y.Label(window, WindowTitle);
        window.OnCloseRequest += (_, _) =>
        {
            Release();
            return false;
        };

        _window = window;
        _bubble = bubble;
        return bubble;
    }

    private static void StartFrames()
    {
        if (_window is not { } window || _tick != 0) return;
        _lastFrameUs = 0;
        _tick = window.AddTickCallback((_, clock) => Frame(clock.GetFrameTime()));
    }

    private static bool Frame(long frameUs)
    {
        if (_simulator is not { } simulator || _bubble is not { } bubble)
        {
            _tick = 0;
            return false;
        }

        var elapsed = _lastFrameUs == 0 ? 0 : (frameUs - _lastFrameUs) / 1_000_000.0;
        _lastFrameUs = frameUs;
        simulator.Step(Math.Clamp(elapsed, 0, 0.05));
        bubble.UpdateBands(simulator.Bands);
        bubble.Transcript = simulator.HeardText;
        bubble.InterimTranscript = simulator.InterimText;
        if (!simulator.IsFinished || simulator.Silence <= 1.5) return true;

        _simulator = null;
        _tick = 0;
        return false;
    }

    private static void StopFrames()
    {
        _simulator = null;
        if (_tick == 0) return;
        _window?.RemoveTickCallback(_tick);
        _tick = 0;
    }

    private static void Log(string what) => Serilog.Log.Information("Debug action: voice bubble raised {Event}.", what);

    private static void Close()
    {
        var window = _window;
        Release();
        window?.Destroy();
    }

    private static void Release()
    {
        StopFrames();
        _bubble?.Dispose();
        _bubble = null;
        _window = null;
    }
}
#endif
