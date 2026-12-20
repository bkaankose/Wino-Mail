#if DEBUG
using System.Diagnostics;
using AppKit;
using Foundation;
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// <c>compose-paste-stats</c> reports the last recipient list paste: entries, recipients added, the time until the
/// last one was in the field, and the longest gap between ticks of a 5 ms main-thread timer while it ran (the
/// longest stall the user could see).
/// </summary>
public sealed partial class ComposePageViewController
{
    private NSTimer? _pasteProbe;
    private Stopwatch? _pasteClock;
    private double _pasteLastTick;
    private double _pasteLongestGap;
    private string _pasteStats = "no paste yet";

    private void StartPasteProbe()
    {
        _pasteProbe?.Invalidate();
        _pasteClock = Stopwatch.StartNew();
        _pasteLastTick = 0;
        _pasteLongestGap = 0;
        _pasteProbe = NSTimer.CreateRepeatingScheduledTimer(0.005, _ =>
        {
            if (_pasteClock is null || Bindings.IsDisposed)
            {
                _pasteProbe?.Invalidate();
                _pasteProbe = null;
                return;
            }
            var now = _pasteClock.Elapsed.TotalMilliseconds;
            _pasteLongestGap = Math.Max(_pasteLongestGap, now - _pasteLastTick);
            _pasteLastTick = now;
        });
    }

    private void StopPasteProbe(int added, int entries)
    {
        var total = _pasteClock?.Elapsed.TotalMilliseconds ?? 0;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            // One more tick after the last write, so the final layout and drawing are counted.
            NSTimer.CreateScheduledTimer(0.3, _ =>
            {
                _pasteProbe?.Invalidate();
                _pasteProbe = null;
                _pasteStats = $"entries={entries} added={added} totalMs={total:F0} longestStallMs={_pasteLongestGap:F0}";
            });
        });
    }

    private void RegisterRecipientPasteDebugCommands()
        => MacDebugBridge.Register("compose-paste-stats", _ => OnUIAsync(() => _pasteStats + "\n" + string.Join("\n",
            new[] { _toField, _ccField, _bccField }.Select(field => $"{FieldFor(field)}: field={field.Frame} scroller={field.EnclosingScrollView?.Frame} clip={field.EnclosingScrollView?.ContentView.Bounds}"))));
}
#endif
