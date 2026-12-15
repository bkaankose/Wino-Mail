#if DEBUG
using System.Text;
using AppKit;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Suggestions;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// Debug-bridge command <c>strip</c> for the suggestion strips on screen (DEBUG builds only): <c>strip</c> lists them
/// with their chips, <c>strip N click M</c> acts as a click on a chip (a menu chip lists its menu instead of opening it),
/// <c>strip N menu M</c> lists a chip's menu, <c>strip N dismiss M</c> and <c>strip N dismissall</c> dismiss.
/// </summary>
internal sealed partial class MailSuggestionStrip
{
    private static readonly List<WeakReference<MailSuggestionStrip>> DebugStrips = [];
    private static bool _debugRegistered;

    private void DebugTrack()
    {
        DebugStrips.Add(new WeakReference<MailSuggestionStrip>(this));
        if (_debugRegistered) return;
        _debugRegistered = true;
        MacDebugBridge.Register("strip", async args =>
        {
            var result = string.Empty;
            var done = new TaskCompletionSource();
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                try { result = DebugRun(args); }
                catch (Exception ex) { result = "error " + ex.Message; }
                done.TrySetResult();
            });
            await done.Task;
            await Task.Delay(500);
            return result;
        });
    }

    private static List<MailSuggestionStrip> DebugLiveStrips()
    {
        DebugStrips.RemoveAll(reference => !reference.TryGetTarget(out var strip) || strip._disposed);
        return DebugStrips.Select(reference => reference.TryGetTarget(out var strip) ? strip : null).OfType<MailSuggestionStrip>().Where(strip => strip.Window is not null).ToList();
    }

    private static string DebugRun(string[] args)
    {
        var strips = DebugLiveStrips();
        if (args.Length == 0)
        {
            var text = new StringBuilder();
            for (var index = 0; index < strips.Count; index++)
            {
                var strip = strips[index];
                text.Append($"{index} window='{strip.Window?.Title}' hidden={strip.Hidden} chips={strip._source?.Count ?? 0}\n");
                foreach (var chip in strip._source ?? [])
                    text.Append($"   [{chip.ChipKind}] {chip.KindLabel} '{chip.Title}' actions={string.Join(" | ", chip.Actions.Select(action => action.Label))}\n");
            }
            return text.Length == 0 ? "no strips" : text.ToString();
        }

        var target = strips[int.Parse(args[0])];
        if (args[1] == "dismissall")
        {
            target.DismissAllRequested?.Invoke(target, EventArgs.Empty);
            return "dismissed all";
        }

        var suggestion = target._source![int.Parse(args[2])];
        switch (args[1])
        {
            case "click" when suggestion.ChipKind != MailSuggestionChipKind.Menu:
                target.Invoke(suggestion.Actions[0]);
                return $"invoked '{suggestion.Actions[0].Label}' clipboard='{NSPasteboard.GeneralPasteboard.GetStringForType(NSPasteboardType.String.GetConstant()!)}'";
            case "click":
            case "menu":
                var menu = target.CreateMenu(suggestion, withActions: suggestion.ChipKind == MailSuggestionChipKind.Menu);
                return "menu: " + string.Join(" | ", menu.Items.Select(item => item.IsSeparatorItem ? "---" : item.Title));
            case "dismiss":
                target.Dismiss(suggestion);
                return "dismissed " + suggestion.Title;
            default:
                return "usage: strip [N click|menu|dismiss M | N dismissall]";
        }
    }
}
#endif
