#if DEBUG
using System.Diagnostics;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Mail.Linux.Views.Mail;
using Wino.Mail.ViewModels.Messages;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

internal static class ReaderDiagnostics
{
    private static WeakReference<MailReaderView>? _current;

    public static MailReaderView? Current
    {
        get => _current is not null && _current.TryGetTarget(out var view) ? view : null;
        set => _current = value is null ? null : new WeakReference<MailReaderView>(value);
    }
}

/// <summary>
/// Reader render time: selection (<c>ActiveMailItemChangedEvent</c>) -> navigation -> render call -> render returned ->
/// the mail view's next drawn frame.
/// </summary>
internal static class ReaderRenderTiming
{
    private static readonly TimeSpan PaintTimeout = TimeSpan.FromSeconds(2);

    private sealed class Sample
    {
        public long Origin;
        public long Navigated;
        public long RenderCalled;
        public long Rendered;
        public long Painted;
    }

    private static readonly object Gate = new();
    private static readonly List<Sample> Samples = [];
    private static long _selected;
    private static Sample? _current;

    public static int Count { get { lock (Gate) return Samples.Count; } }

    public static void Selected()
    {
        lock (Gate) _selected = Stopwatch.GetTimestamp();
    }

    public static void Navigated(MailReaderView view)
    {
        var now = Stopwatch.GetTimestamp();
        lock (Gate)
        {
            var origin = _selected != 0 && Stopwatch.GetElapsedTime(_selected, now) < TimeSpan.FromSeconds(2) ? _selected : now;
            _selected = 0;
            _current = new Sample { Origin = origin, Navigated = now };
        }
    }

    public static void RenderCalled()
    {
        lock (Gate)
        {
            if (_current is { RenderCalled: 0 } sample) sample.RenderCalled = Stopwatch.GetTimestamp();
        }
    }

    /// <summary>Watches <paramref name="view"/> while <paramref name="render"/> runs: the reader may draw the new mail before the render returns.</summary>
    public static async Task WatchPaintAsync(Wino.Tuval.Gtk.MailView view, Task render)
    {
        lock (Gate)
        {
            if (_current is not { RenderCalled: not 0, Rendered: 0 }) return;
        }
        long firstFrame = 0;
        var painted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler frame = (_, _) =>
        {
            Interlocked.CompareExchange(ref firstFrame, Stopwatch.GetTimestamp(), 0);
            painted.TrySetResult();
        };
        view.FrameRendered += frame;
        try
        {
            try { await render; }
            catch (Exception) { return; }
            Sample? sample;
            lock (Gate)
            {
                sample = _current;
                if (sample is null || sample.Rendered != 0) return;
                sample.Rendered = Stopwatch.GetTimestamp();
            }
            if (await Task.WhenAny(painted.Task, Task.Delay(PaintTimeout)) != painted.Task) return;
            lock (Gate)
            {
                if (!ReferenceEquals(_current, sample)) return;
                sample.Painted = Interlocked.Read(ref firstFrame);
                Samples.Add(sample);
                if (Samples.Count > 50) Samples.RemoveAt(0);
                _current = null;
            }
        }
        finally { view.FrameRendered -= frame; }
    }

    public static void Reset()
    {
        lock (Gate)
        {
            Samples.Clear();
            _current = null;
        }
    }

    public static string Report()
    {
        lock (Gate)
        {
            var text = new StringBuilder("# nav_ms render_call_ms rendered_ms painted_ms from the selection (resolution: one 5 ms poll plus one frame)\n");
            foreach (var sample in Samples)
                text.Append($"{Ms(sample, sample.Navigated):F1} {Ms(sample, sample.RenderCalled):F1} {Ms(sample, sample.Rendered):F1} {Ms(sample, sample.Painted):F1}\n");
            var painted = Samples.Select(sample => Ms(sample, sample.Painted)).Order().ToArray();
            if (painted.Length > 0)
                text.Append($"samples={painted.Length} median={Percentile(painted, 0.5):F1} p95={Percentile(painted, 0.95):F1}\n");
            return text.ToString();
        }
    }

    private static double Ms(Sample sample, long stamp) => stamp == 0 ? 0 : Stopwatch.GetElapsedTime(sample.Origin, stamp).TotalMilliseconds;

    private static double Percentile(double[] sorted, double fraction)
    {
        var index = (int)Math.Ceiling(fraction * sorted.Length) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }
}

/// <summary>
/// Reader checks: <c>debug-reader-state</c> <c>s</c> path (the view and its engine session), <c>debug-reader-text</c>
/// <c>s</c> path (the reader's flat text), <c>debug-reader-timing</c> <c>s</c> path,
/// <c>debug-reader-timing-reset</c>, <c>debug-reader-card</c>, <c>debug-reader-expand</c>
/// <c>i</c> row, <c>debug-reader-cover</c> <c>s</c> text (empty removes it), <c>debug-clipboard-text</c> <c>s</c> path,
/// <c>debug-reader-select</c> <c>i</c> list position (selects it and starts a timing sample at the selection).
/// </summary>
internal static partial class ReaderDebugActions
{
    private sealed class SelectionRecipient
    {
    }

    private static readonly SelectionRecipient Recipient = new();
    private static bool _subscribed;

    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        Add(application, "debug-reader-state", "s", value => Write(value, Current().Describe()));
        Add(application, "debug-reader-timing", "s", value => Write(value, ReaderRenderTiming.Report()));
        Add(application, "debug-reader-timing-reset", null, _ => ReaderRenderTiming.Reset());
        Add(application, "debug-reader-text", "s", value => Write(value, Current().DebugFlatText()));
        Add(application, "debug-reader-card", null, _ => Current().DebugShowSenderCard());
        Add(application, "debug-reader-expand", "i", value => Current().DebugHeader.Recipients.Expand(int.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));
        Add(application, "debug-reader-cover", "s", value =>
        {
            var navigation = (services() ?? throw new InvalidOperationException("No services.")).GetRequiredService<GtkNavigationService>();
            navigation.SetReadingPaneCover(value.Length == 0 ? null : Gtk.Label.New(value));
        });
        Add(application, "debug-clipboard-text", "s", value => Observe(ClipboardAsync(value)));
        Add(application, "debug-reader-select", "i", value =>
        {
            var list = MailListView.DebugCurrent ?? throw new InvalidOperationException("No mail list is shown.");
            ReaderRenderTiming.Selected();
            list.DebugSelectPositions([uint.Parse(value, System.Globalization.CultureInfo.InvariantCulture)]);
        });
        RegisterCommands(application, services);
        RegisterAttachments(application, services);
        RegisterPrivacy(application, services);
        RegisterPrint(application, services);
        RegisterInvitation(application, services);
        RegisterWindows(application, services);
        RegisterIntelligence(application, services);
        RegisterMicrophone(application, services);
        RegisterVoiceBubble(application, services);
        RegisterVoice(application, services);

        GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, 500, () =>
        {
            if (_subscribed) return false;
            if (services() is not { } provider) return true;
            _subscribed = true;
            provider.GetRequiredService<IMessenger>().Register<SelectionRecipient, ActiveMailItemChangedEvent>(Recipient, static (_, message) =>
            {
                if (message.SelectedMailItemViewModel is not null) ReaderRenderTiming.Selected();
            });
            return false;
        });
    }

    static partial void RegisterCommands(Adw.Application application, Func<IServiceProvider?> services);
    static partial void RegisterAttachments(Adw.Application application, Func<IServiceProvider?> services);
    static partial void RegisterPrivacy(Adw.Application application, Func<IServiceProvider?> services);
    static partial void RegisterPrint(Adw.Application application, Func<IServiceProvider?> services);
    static partial void RegisterInvitation(Adw.Application application, Func<IServiceProvider?> services);
    static partial void RegisterWindows(Adw.Application application, Func<IServiceProvider?> services);
    static partial void RegisterIntelligence(Adw.Application application, Func<IServiceProvider?> services);
    static partial void RegisterMicrophone(Adw.Application application, Func<IServiceProvider?> services);
    static partial void RegisterVoiceBubble(Adw.Application application, Func<IServiceProvider?> services);
    static partial void RegisterVoice(Adw.Application application, Func<IServiceProvider?> services);

    private static MailReaderView Current() => ReaderDiagnostics.Current ?? throw new InvalidOperationException("No reader is shown.");

    private static async Task ClipboardAsync(string path)
    {
        var display = Gdk.Display.GetDefault() ?? throw new InvalidOperationException("No display.");
        var text = await display.GetClipboard().ReadTextAsync();
        Write(path, text ?? string.Empty);
    }

    private static void Add(Adw.Application application, string name, string? type, Action<string> run)
    {
        var action = Gio.SimpleAction.New(name, type is null ? null : GLib.VariantType.New(type));
        action.OnActivate += (_, args) =>
        {
            try
            {
                var value = type switch
                {
                    null => string.Empty,
                    "i" => (args.Parameter?.GetInt32() ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    _ => args.Parameter?.GetString(out var _) ?? string.Empty,
                };
                run(value);
                Serilog.Log.Information("Debug action {Action} done.", name);
            }
            catch (Exception exception) { Serilog.Log.Error(exception, "Debug action {Action} failed.", name); }
        };
        application.AddAction(action);
    }

    private static async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { Serilog.Log.Error(exception, "Reader debug action failed."); }
    }

    private static void Write(string path, string text)
    {
        if (string.IsNullOrEmpty(path)) throw new ArgumentException("An output path is required.");
        DebugActions.WriteText(path, text);
    }
}
#endif
