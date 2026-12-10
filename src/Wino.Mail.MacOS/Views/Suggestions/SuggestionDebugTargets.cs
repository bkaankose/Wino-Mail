using System.Diagnostics;
#if DEBUG
using System.Globalization;
using AppKit;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.MacOS.Views.Dialogs;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Services.Interfaces;
#endif

namespace Wino.Mail.MacOS.Views.Suggestions;

/// <summary>
/// Debug bridge commands for the local AI suggestions. Pages name their inputs here (todo, quickevent, eventtitle);
/// the calls compile away in Release.
/// <para>
/// ai-model · ai-type NAME TEXT · ai-state NAME · ai-esc NAME · ai-review NAME · ai-toggle NAME INDEX ·
/// ai-wait NAME [MS] · ai-snooze-open [sendlater|followup] · ai-snooze TEXT · ai-key esc|return|cmdperiod|down|space · ai-language CODE
/// </para>
/// </summary>
internal static class SuggestionDebugTargets
{
#if DEBUG
    private static readonly Dictionary<string, (WeakReference<SuggestionPresenter> Presenter, WeakReference<NSTextField> Field)> Targets = new(StringComparer.OrdinalIgnoreCase);
    private static bool _registered;
#endif

    [Conditional("DEBUG")]
    public static void Register(string name, SuggestionPresenter presenter, NSTextField field)
    {
#if DEBUG
        Targets[name] = (new(presenter), new(field));
        Start();
#endif
    }

    /// <summary>Registers the commands once the debug bridge runs, before any page names an input.</summary>
    [Conditional("DEBUG")]
    public static void Start()
    {
#if DEBUG
        if (_registered) return;
        _registered = true;
        RegisterCommands();
#endif
    }

#if DEBUG
    private static (SuggestionPresenter Presenter, NSTextField Field)? Find(string name)
        => Targets.TryGetValue(name, out var entry) && entry.Presenter.TryGetTarget(out var presenter) && entry.Field.TryGetTarget(out var field)
            ? (presenter, field)
            : null;

    private static Task<string> OnMain(Func<string> action)
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            try { completion.SetResult(action()); }
            catch (Exception exception) { completion.SetResult("error: " + exception.Message); }
        });
        return completion.Task;
    }

    private static string Describe(SmartSuggestionSource source)
        => $"state={source.State} line='{source.LineText}' unsure={source.IsUnsure} review={source.IsReviewOpen} active={source.IsActive} items=[{string.Join("; ", source.Items.Select(static item => $"{item.Field}:{item.ValueText}:{(item.IsAccepted ? "on" : "off")}:'{item.SourceText}'"))}]";

    /// <summary>Puts the text in the field through its field editor, the path typing takes.</summary>
    private static void TypeInto(NSTextField field, string text)
    {
        field.Window?.MakeKeyAndOrderFront(field);
        field.Window?.MakeFirstResponder(field);
        if (field.CurrentEditor is NSTextView editor)
        {
            editor.SelectAll(editor);
            editor.InsertText(new NSString(text), new NSRange(0, editor.Value.Length));
        }
        else
        {
            field.StringValue = text;
            NSNotificationCenter.DefaultCenter.PostNotificationName(NSControl.TextDidChangeNotification, field);
        }
    }

    private static void RegisterCommands()
    {
        MacDebugBridge.Register("ai-model", _ => OnMain(() =>
        {
            var localAi = MacDebugBridge.Get<ILocalAiService>();
            var availability = MacDebugBridge.Get<ILocalAiAvailability>();
            var preferences = MacDebugBridge.Get<IPreferencesService>();
            return $"available={localAi.IsAvailable} state={availability.State} enabled={preferences.IsLocalAiEnabled} language='{preferences.LocalAiLanguage}' arch={System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}";
        }));
        MacDebugBridge.Register("ai-language", args => OnMain(() =>
        {
            var preferences = MacDebugBridge.Get<IPreferencesService>();
            preferences.LocalAiLanguage = args.Length > 0 ? args[0] : string.Empty;
            return $"language='{preferences.LocalAiLanguage}'";
        }));
        MacDebugBridge.Register("ai-type", args => OnMain(() =>
        {
            if (args.Length < 2 || Find(args[0]) is not { } target) return "usage: ai-type NAME TEXT (no such target)";
            TypeInto(target.Field, string.Join(' ', args[1..]));
            return "typed";
        }));
        MacDebugBridge.Register("ai-state", args => OnMain(() =>
            args.Length > 0 && Find(args[0]) is { } target
                ? Describe(target.Presenter.Source) + $" shown={target.Presenter.IsReviewShown} lineHeight={target.Presenter.Line.Frame.Height} text='{target.Field.StringValue}'"
                : "no such target"));
        MacDebugBridge.Register("ai-esc", args => OnMain(() =>
            args.Length > 0 && Find(args[0]) is { } target ? $"handled={target.Presenter.Source.HandleEscape()} " + Describe(target.Presenter.Source) : "no such target"));
        MacDebugBridge.Register("ai-review", args => OnMain(() =>
            args.Length > 0 && Find(args[0]) is { } target ? $"opened={target.Presenter.OpenReview()}" : "no such target"));
        MacDebugBridge.Register("ai-toggle", args => OnMain(() =>
        {
            if (args.Length < 2 || Find(args[0]) is not { } target) return "usage: ai-toggle NAME INDEX";
            var index = int.Parse(args[1], CultureInfo.InvariantCulture);
            var item = target.Presenter.Source.Items[index];
            item.IsAccepted = !item.IsAccepted;
            return Describe(target.Presenter.Source);
        }));
        MacDebugBridge.Register("ai-wait", async args =>
        {
            if (args.Length == 0) return "usage: ai-wait NAME [MS]";
            var timeout = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 5000;
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.ElapsedMilliseconds < timeout)
            {
                var visible = await OnMain(() => Find(args[0]) is { } target && target.Presenter.Source.IsLineVisible ? "yes" : "no");
                if (visible == "yes") break;
                await Task.Delay(100);
            }
            return $"{stopwatch.ElapsedMilliseconds}ms " + await OnMain(() => Find(args[0]) is { } target ? Describe(target.Presenter.Source) : "no such target");
        });
        MacDebugBridge.Register("ai-snooze-open", args =>
        {
            var dialogs = MacDebugBridge.Get<IMailDialogService>();
            _ = (args.Length > 0 ? args[0] : string.Empty) switch
            {
                "sendlater" => dialogs.ShowSendLaterDialogAsync(),
                "followup" => dialogs.ShowFollowUpDialogAsync(true),
                _ => dialogs.ShowSnoozeDialogAsync(true)
            };
            return Task.FromResult("opening");
        });
        MacDebugBridge.Register("ai-snooze-state", _ => OnMain(() => SnoozeMailSheet.Current is { } sheet
            ? $"picker={((DateTime)sheet.Picker.DateValue).ToLocalTime():yyyy-MM-dd HH:mm} text='{sheet.TypedBox.StringValue}'"
            : "no sheet"));
        MacDebugBridge.Register("ai-snooze", async args =>
        {
            var typed = await OnMain(() =>
            {
                if (SnoozeMailSheet.Current is not { } sheet) return "no sheet";
                TypeInto(sheet.TypedBox, string.Join(' ', args));
                return "typed";
            });
            if (typed != "typed") return typed;
            await Task.Delay(2500);
            return await OnMain(() => SnoozeMailSheet.Current is { } sheet
                ? $"picker={((DateTime)sheet.Picker.DateValue).ToLocalTime():yyyy-MM-dd HH:mm} text='{sheet.TypedBox.StringValue}'"
                : "no sheet");
        });
        // ai-key esc|return|cmdperiod sends a real key event to the key window, through the app's key equivalents.
        MacDebugBridge.Register("ai-key", args => OnMain(() =>
        {
            if (NSApplication.SharedApplication.KeyWindow is not { } window) return "no key window";
            var key = args.Length > 0 ? args[0] : "esc";
            var (characters, unmodified, keyCode, flags) = key switch
            {
                "return" => ("\r", "\r", (ushort)36, (NSEventModifierMask)0),
                "cmdperiod" => (".", ".", (ushort)47, NSEventModifierMask.CommandKeyMask),
                "down" => ("\uF701", "\uF701", (ushort)125, NSEventModifierMask.FunctionKeyMask | NSEventModifierMask.NumericPadKeyMask),
                "space" => (" ", " ", (ushort)49, (NSEventModifierMask)0),
                _ => ("\u001b", "\u001b", (ushort)53, (NSEventModifierMask)0)
            };
            var keyEvent = NSEvent.KeyEvent(NSEventType.KeyDown, CoreGraphics.CGPoint.Empty, flags, NSProcessInfo.ProcessInfo.SystemUptime,
                window.WindowNumber, null!, characters, unmodified, false, keyCode);
            if (keyEvent is null) return "no event";
            // Posted to the queue, so key monitors and key equivalents see it as they see a typed key.
            NSApplication.SharedApplication.PostEvent(keyEvent, false);
            var picker = SnoozeMailSheet.Current is { } sheet ? $" picker={((DateTime)sheet.Picker.DateValue).ToLocalTime():yyyy-MM-dd HH:mm}" : string.Empty;
            return $"sent {key} to '{window.Title}' responder={window.FirstResponder?.GetType().Name}{picker}";
        }));
    }
#endif
}
