using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Platform;
using Wino.Core.Domain.Models.Printing;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Infrastructure;

/// <summary>
/// Prints an HTML document Wino builds (a calendar printout) or saves it as PDF over <c>WebKit.PrintOperation</c>, as
/// <see cref="LinuxMailPrintPresenter"/> does for a message: the document is loaded into an off-screen web view of its
/// own (ephemeral session, no JavaScript, no remote content, no navigation), which is released when the job ends.
/// Print opens the GTK print dialog over the active window; PDF export runs without a dialog on GTK's "Print to File"
/// printer. One job at a time; errors are results.
/// </summary>
internal sealed class LinuxHtmlPrintPresenter(IDispatcher dispatcher) : IHtmlPrintPresenter
{
    private const double MarginPoints = LinuxMailPrintPresenter.PdfMarginPoints;
    private const string ContentSecurityPolicy =
        "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; img-src data:; font-src data:\">";
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PdfTimeout = TimeSpan.FromSeconds(60);

    private Job? _current;

    public async Task<PrintingResult> PrintAsync(HtmlPrintRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        Task<PrintingResult> operation = Task.FromResult(PrintingResult.Unavailable);
        await dispatcher.ExecuteOnUIThread(() => operation = BeginPrint(request));
        var result = await operation;
        return cancellationToken.IsCancellationRequested ? PrintingResult.Canceled : result;
    }

    public async Task<PlatformOperationResult> ExportPdfAsync(HtmlPrintRequest request, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(path)) return new PlatformOperationResult(PlatformOperationStatus.Failed, "No PDF path was given.");
        Task<PlatformOperationResult> operation = Task.FromResult(new PlatformOperationResult(PlatformOperationStatus.Unavailable));
        await dispatcher.ExecuteOnUIThread(() => operation = BeginPdfExport(request, path));
        var result = await operation;
        return cancellationToken.IsCancellationRequested ? new PlatformOperationResult(PlatformOperationStatus.Cancelled) : result;
    }

#if DEBUG
    internal string DebugDescribe() => _current is { } job ? $"busy view={job.HasView}" : "idle";
#endif

    private Task<PrintingResult> BeginPrint(HtmlPrintRequest request)
    {
        if (_current is not null || ActiveWindow() is null) return Task.FromResult(PrintingResult.Unavailable);
        var completion = new TaskCompletionSource<PrintingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = Start(request, completion, PrintingResult.Failed);
        if (job is null) return Task.FromResult(PrintingResult.Failed);
        job.Loaded = () =>
        {
            // RunDialog spins a nested main loop until the dialog closes; starting it from an idle callback keeps the
            // load signal's emission from being held inside that loop.
            MainLoop.Post(() =>
            {
                try { RunPrintDialog(job, request); }
                catch (Exception exception)
                {
                    Serilog.Log.Warning(exception, "Printing {Title} failed.", request.Title);
                    job.Complete(PrintingResult.Failed);
                }
            });
        };
        return completion.Task;
    }

    private void RunPrintDialog(Job<PrintingResult> job, HtmlPrintRequest request)
    {
        if (job.IsCompleted || job.View is not { } view) return;
        if (ActiveWindow() is not { } window)
        {
            job.Complete(PrintingResult.Unavailable);
            return;
        }
        var settings = job.Keep(Gtk.PrintSettings.New());
        settings.Set(Gtk.Constants.PRINT_SETTINGS_OUTPUT_BASENAME, Sanitize(request.Title));
        var operation = job.Keep(WebKit.PrintOperation.New(view));
        operation.SetPrintSettings(settings);
        operation.SetPageSetup(PageSetup(job, request));
        job.Watch(operation, failed => failed ? PrintingResult.Failed : PrintingResult.Submitted);
        var response = operation.RunDialog(window);
        if (response == WebKit.PrintOperationResponse.Cancel) job.Complete(PrintingResult.Canceled);
    }

    private Task<PlatformOperationResult> BeginPdfExport(HtmlPrintRequest request, string path)
    {
        if (_current is not null) return Task.FromResult(new PlatformOperationResult(PlatformOperationStatus.Unavailable));
        string full;
        try
        {
            full = Path.GetFullPath(path);
            if (Path.GetDirectoryName(full) is { Length: > 0 } directory) Directory.CreateDirectory(directory);
            if (File.Exists(full)) File.Delete(full);
        }
        catch (Exception exception)
        {
            return Task.FromResult(new PlatformOperationResult(PlatformOperationStatus.Failed, exception.Message));
        }

        var completion = new TaskCompletionSource<PlatformOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = Start(request, completion, new PlatformOperationResult(PlatformOperationStatus.Failed, "The document could not be loaded."));
        if (job is null) return Task.FromResult(new PlatformOperationResult(PlatformOperationStatus.Failed, "The document could not be loaded."));
        job.Timeout?.Dispose();
        job.Timeout = MainLoop.Delay((uint)(LoadTimeout + PdfTimeout).TotalMilliseconds,
            () => job.Complete(new PlatformOperationResult(PlatformOperationStatus.Failed, "The PDF export did not finish in time.")));
        job.Loaded = () =>
        {
            try
            {
                if (job.IsCompleted || job.View is not { } view) return;
                var settings = job.Keep(Gtk.PrintSettings.New());
                // GTK's file backend registers its printer under the translated name.
                settings.SetPrinter(GLib.Functions.Dgettext("gtk40", "Print to File"));
                settings.Set(Gtk.Constants.PRINT_SETTINGS_OUTPUT_FILE_FORMAT, "pdf");
                settings.Set(Gtk.Constants.PRINT_SETTINGS_OUTPUT_URI, job.Keep(Gio.FileHelper.NewForPath(full)).GetUri());
                var operation = job.Keep(WebKit.PrintOperation.New(view));
                operation.SetPrintSettings(settings);
                operation.SetPageSetup(PageSetup(job, request));
                job.Watch(operation, failed => PdfResult(full, failed));
                operation.Print();
            }
            catch (Exception exception)
            {
                Serilog.Log.Warning(exception, "Saving {Title} as PDF failed.", request.Title);
                job.Complete(new PlatformOperationResult(PlatformOperationStatus.Failed, exception.Message));
            }
        };
        return completion.Task;
    }

    private Job<T>? Start<T>(HtmlPrintRequest request, TaskCompletionSource<T> completion, T loadFailed)
    {
        Job<T>? job = null;
        try
        {
            WebKit.Module.Initialize();
            job = new Job<T>(this, completion);
            _current = job;
            job.Load(request, loadFailed);
            job.Timeout = MainLoop.Delay((uint)LoadTimeout.TotalMilliseconds, () =>
            {
                if (!job.IsLoaded) job.Complete(loadFailed);
            });
            return job;
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "The printout {Title} could not be prepared.", request.Title);
            job?.Complete(loadFailed);
            if (ReferenceEquals(_current, job)) _current = null;
            return null;
        }
    }

    private static Gtk.PageSetup PageSetup<T>(Job<T> job, HtmlPrintRequest request)
    {
        var setup = job.Keep(Gtk.PageSetup.New());
        setup.SetPaperSizeAndDefaultMargins(job.Keep(Gtk.PaperSize.New(Gtk.Functions.PaperSizeGetDefault())));
        setup.SetOrientation(request.Landscape ? Gtk.PageOrientation.Landscape : Gtk.PageOrientation.Portrait);
        setup.SetTopMargin(MarginPoints, Gtk.Unit.Points);
        setup.SetBottomMargin(MarginPoints, Gtk.Unit.Points);
        setup.SetLeftMargin(MarginPoints, Gtk.Unit.Points);
        setup.SetRightMargin(MarginPoints, Gtk.Unit.Points);
        return setup;
    }

    private static PlatformOperationResult PdfResult(string path, bool failed)
    {
        if (failed) return new PlatformOperationResult(PlatformOperationStatus.Failed, "The PDF could not be written.");
        var file = new FileInfo(path);
        return file.Exists && file.Length > 0
            ? new PlatformOperationResult(PlatformOperationStatus.Succeeded)
            : new PlatformOperationResult(PlatformOperationStatus.Failed, "The PDF file was not written.");
    }

    private static string WithContentPolicy(string html)
    {
        var head = html.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
        return head >= 0 ? html.Insert(head + "<head>".Length, ContentSecurityPolicy) : ContentSecurityPolicy + html;
    }

    private static Gtk.Window? ActiveWindow()
        => Gio.Application.GetDefault() is Gtk.Application application ? application.GetActiveWindow() : null;

    private static string Sanitize(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "Wino Mail";
        var invalid = Path.GetInvalidFileNameChars();
        var characters = title.Trim().Select(character => character == '/' || Array.IndexOf(invalid, character) >= 0 ? '_' : character).ToArray();
        return new string(characters);
    }

    private abstract class Job
    {
        public abstract bool HasView { get; }
    }

    private sealed class Job<T>(LinuxHtmlPrintPresenter owner, TaskCompletionSource<T> completion) : Job
    {
        private readonly List<IDisposable> _subscriptions = [];
        // Every native object of the job, released on the main thread in reverse order: WebKit aborts when the
        // finalizer thread drops the last reference to one of its objects.
        private readonly List<IDisposable> _owned = [];
        private bool _navigated;

        public WebKit.WebView? View { get; private set; }

        // Holding the operation keeps its wrapper and handlers alive while the native job runs.
        public WebKit.PrintOperation? Operation { get; private set; }

        public IDisposable? Timeout { get; set; }
        public Action? Loaded { get; set; }
        public bool IsLoaded { get; private set; }
        public bool IsCompleted => completion.Task.IsCompleted;
        public override bool HasView => View is not null;

        public TObject Keep<TObject>(TObject owned) where TObject : IDisposable
        {
            _owned.Add(owned);
            return owned;
        }

        public void Load(HtmlPrintRequest request, T loadFailed)
        {
            var networkSession = Keep(WebKit.NetworkSession.NewEphemeral());
            WebKit.WebView view;
            using (var session = new GObject.Value(networkSession))
                view = WebKit.WebView.NewWithProperties([new GObject.ConstructArgument("network-session", session)]);
            View = Keep(view);
            var settings = Keep(view.GetSettings());
            settings.SetEnableJavascript(false);
            settings.SetEnableDeveloperExtras(false);
            settings.SetAllowFileAccessFromFileUrls(false);
            settings.SetJavascriptCanOpenWindowsAutomatically(false);
            settings.SetPrintBackgrounds(request.PrintBackgrounds);

            // Only the document itself loads (about:blank); a link, a refresh or a form in server HTML goes nowhere.
            _subscriptions.Add(GtkSignals.ConnectReturning<WebKit.WebView, WebKit.WebView.DecidePolicySignalArgs, bool>(
                h => view.OnDecidePolicy += h, h => view.OnDecidePolicy -= h, (_, args) =>
                {
                    if (args.DecisionType == WebKit.PolicyDecisionType.Response) return false;
                    // Released here on the main thread rather than by the finalizer, like every object of the job.
                    using var decision = args.Decision;
                    if (args.DecisionType == WebKit.PolicyDecisionType.NavigationAction && !_navigated)
                    {
                        _navigated = true;
                        decision.Use();
                        return true;
                    }
                    decision.Ignore();
                    return true;
                }, false));
            _subscriptions.Add(GtkSignals.ConnectReturning<WebKit.WebView, WebKit.WebView.LoadFailedSignalArgs, bool>(
                h => view.OnLoadFailed += h, h => view.OnLoadFailed -= h, (_, args) =>
                {
                    Serilog.Log.Warning("The printout {Title} did not load: {Message}", request.Title, args.Error.Message);
                    if (!IsLoaded) Complete(loadFailed);
                    return false;
                }, false));
            _subscriptions.Add(GtkSignals.Connect<WebKit.WebView, WebKit.WebView.LoadChangedSignalArgs>(
                h => view.OnLoadChanged += h, h => view.OnLoadChanged -= h, (_, args) =>
                {
                    if (args.LoadEvent != WebKit.LoadEvent.Finished || IsLoaded || IsCompleted) return;
                    IsLoaded = true;
                    Loaded?.Invoke();
                }));
            view.LoadHtml(WithContentPolicy(request.Html), null);
        }

        public void Watch(WebKit.PrintOperation operation, Func<bool, T> finished)
        {
            Operation = operation;
            // WebKit emits finished after failed too: the first signal decides.
            _subscriptions.Add(GtkSignals.Connect<WebKit.PrintOperation, WebKit.PrintOperation.FailedSignalArgs>(
                h => operation.OnFailed += h, h => operation.OnFailed -= h, (_, args) =>
                {
                    Serilog.Log.Warning("Printing failed: {Message}", args.Error.Message);
                    Complete(finished(true));
                }));
            _subscriptions.Add(GtkSignals.Connect<WebKit.PrintOperation>(
                h => operation.OnFinished += h, h => operation.OnFinished -= h, (_, _) => Complete(finished(false))));
        }

        public void Complete(T result)
        {
            if (!completion.TrySetResult(result)) return;
            Timeout?.Dispose();
            Timeout = null;
            Loaded = null;
            if (ReferenceEquals(owner._current, this)) owner._current = null;
            // Released after the signal that completed the job has returned to WebKit.
            MainLoop.Post(Release);
        }

        private void Release()
        {
            foreach (var subscription in _subscriptions) subscription.Dispose();
            _subscriptions.Clear();
            View?.StopLoading();
            View = null;
            Operation = null;
            // Gir.Core wraps signal arguments in GObject values that only the finalizer unsets, and each holds a
            // reference to the web view or the print operation. Dropping the wrappers alone would leave the last
            // reference to the finalizer thread, where WebKit aborts the process. So the job keeps one native
            // reference of its own, lets the finalizers drop theirs, and releases the objects here on the main thread.
            var handles = new List<IntPtr>();
            foreach (var owned in _owned)
            {
                if (owned is not GObject.Object gobject) continue;
                var handle = gobject.Handle.DangerousGetHandle();
                GObject.Internal.Object.Ref(handle);
                handles.Add(handle);
            }
            for (var index = _owned.Count - 1; index >= 0; index--)
            {
                try { _owned[index].Dispose(); }
                catch (Exception exception) { Serilog.Log.Warning(exception, "A print object could not be released."); }
            }
            _owned.Clear();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            for (var index = handles.Count - 1; index >= 0; index--) GObject.Internal.Object.Unref(handles[index]);
        }
    }
}
