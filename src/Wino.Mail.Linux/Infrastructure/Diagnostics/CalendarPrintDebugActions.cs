#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Printing;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Printing;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-calendar-print</c> <c>as</c>; results go to the log as "Debug action debug-calendar-print …".
/// <list type="bullet">
/// <item><c>['open']</c>: the Print button's command in Calendar (the Print calendar dialog, then the chosen action).</item>
/// <item><c>['state', path]</c>: the open dialog's fields and the presenter's state, written to the file.</item>
/// <item><c>['set', field, value]</c>: <c>layout agenda|month</c>, <c>range current|today|week|month|custom</c>,
/// <c>from|to yyyy-MM-dd</c>, <c>location|description|declined|color on|off</c>, through the dialog's widgets.</item>
/// <item><c>['print']</c>, <c>['pdf']</c>, <c>['cancel']</c>: the dialog's buttons. Before <c>pdf</c>, <c>['next-folder', dir]</c>
/// answers the folder picker that follows.</item>
/// <item><c>['event']</c>: the Print button of the event shown in Calendar (the GTK print dialog).</item>
/// <item><c>['html', path(, agenda|month(, current|today|week|month))]</c>, <c>['export', pdfPath(, …)]</c>: the calendar
/// printout of the current view without a dialog, as HTML or through the presenter's PDF export.</item>
/// <item><c>['event-html', path]</c>, <c>['event-export', pdfPath]</c>: the same for the shown event.</item>
/// </list>
/// </summary>
internal static class CalendarPrintDebugActions
{
    private const string Name = "debug-calendar-print";

    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New(Name, GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) =>
        {
            var arguments = args.Parameter?.GetStrv(out _) ?? [];
            var verb = arguments.Length > 0 ? arguments[0] : string.Empty;
            Observe(verb, RunAsync(services() ?? throw new InvalidOperationException("The app has not started."), verb, arguments.Length > 1 ? arguments[1..] : []));
        };
        application.AddAction(action);
    }

    private static async Task<string> RunAsync(IServiceProvider services, string verb, string[] args)
    {
        switch (verb)
        {
            case "open":
            {
                var page = CalendarViewModel(services);
                if (!page.PrintCalendarCommand.CanExecute(null)) return "print is not available";
                Observe("open-completed", Completed(page.PrintCalendarCommand.ExecuteAsync(null)));
                return "dialog requested";
            }
            case "state" when args.Length > 0:
            {
                var text = (CalendarPrintDialog.DebugDescribe() ?? "no dialog") + "\npresenter=" + services.GetRequiredService<LinuxHtmlPrintPresenter>().DebugDescribe();
                DebugActions.WriteText(args[0], text);
                return text.Replace('\n', ';');
            }
            case "set" when args.Length >= 2:
                return CalendarPrintDialog.DebugApply(args[0], args[1..]) ? "ok" : "no dialog or bad arguments";
            case "print" or "pdf" or "cancel":
                return CalendarPrintDialog.DebugApply(verb, []) ? "ok" : "no dialog or not allowed";
            case "next-folder" when args.Length > 0:
                FilePickers.DebugNext.Enqueue(args[0]);
                return "queued";
            case "event":
            {
                var details = EventViewModel(services);
                if (!details.PrintEventCommand.CanExecute(null)) return "print is not available";
                Observe("event-completed", Completed(details.PrintEventCommand.ExecuteAsync(null)));
                return "print requested";
            }
            case "html" when args.Length > 0:
            {
                var request = await BuildCalendarAsync(services, args[1..]);
                DebugActions.WriteText(args[0], request.Html);
                return $"written title='{request.Title}' landscape={request.Landscape} backgrounds={request.PrintBackgrounds} length={request.Html.Length}";
            }
            case "export" when args.Length > 0:
                return await ExportAsync(services, await BuildCalendarAsync(services, args[1..]), args[0]);
            case "event-html" when args.Length > 0:
            {
                var request = BuildEvent(services);
                DebugActions.WriteText(args[0], request.Html);
                return $"written title='{request.Title}' length={request.Html.Length}";
            }
            case "event-export" when args.Length > 0:
                return await ExportAsync(services, BuildEvent(services), args[0]);
            default:
                return "usage: open | state p | set field value | print | pdf | cancel | next-folder dir | event | html p [layout [range]] | export p.pdf [layout [range]] | event-html p | event-export p.pdf";
        }
    }

    private static async Task<HtmlPrintRequest> BuildCalendarAsync(IServiceProvider services, string[] args)
    {
        var page = CalendarViewModel(services);
        var printService = services.GetRequiredService<CalendarPrintService>();
        var today = DateOnly.FromDateTime(DateTime.Now);
        var visible = page.CurrentVisibleRange;
        var context = new CalendarPrintRangeContext(today, visible?.StartDate ?? today, visible?.EndDate ?? today, page.CurrentSettings?.FirstDayOfWeek ?? DayOfWeek.Monday);
        var options = (printService.LastOptions ?? CalendarPrintService.DefaultOptions(context.CurrentViewStart, context.CurrentViewEnd)) with
        {
            Layout = args.Length > 0 && args[0] == "month" ? CalendarPrintLayout.Month : CalendarPrintLayout.Agenda,
            RangeKind = (args.Length > 1 ? args[1] : "current") switch
            {
                "today" => CalendarPrintRangeKind.Today,
                "week" => CalendarPrintRangeKind.ThisWeek,
                "month" => CalendarPrintRangeKind.ThisMonth,
                _ => CalendarPrintRangeKind.CurrentView
            }
        };
        var (start, end) = CalendarPrintRange.Resolve(options, context);
        if (CalendarPrintRange.Validate(options.Layout, start, end) is { } error) throw new InvalidOperationException(error);
        return await printService.BuildCalendarAsync([.. page.AccountCalendarStateService.ActiveCalendars], options, start, end);
    }

    private static HtmlPrintRequest BuildEvent(IServiceProvider services)
    {
        var item = EventViewModel(services).CurrentEvent ?? throw new InvalidOperationException("No event is shown.");
        return services.GetRequiredService<CalendarPrintService>().BuildEvent(item);
    }

    private static async Task<string> ExportAsync(IServiceProvider services, HtmlPrintRequest request, string path)
    {
        var result = await services.GetRequiredService<IHtmlPrintPresenter>().ExportPdfAsync(request, path);
        var file = new FileInfo(path);
        return $"{result.Status} {result.ErrorMessage} bytes={(file.Exists ? file.Length : 0)} title='{request.Title}' landscape={request.Landscape}";
    }

    private static CalendarPageViewModel CalendarViewModel(IServiceProvider services)
        => services.GetRequiredService<GtkNavigationService>().ShellContentViewModel as CalendarPageViewModel
           ?? throw new InvalidOperationException("Calendar is not shown.");

    private static EventDetailsPageViewModel EventViewModel(IServiceProvider services)
        => services.GetRequiredService<GtkNavigationService>().RenderingFrameViewModel as EventDetailsPageViewModel
           ?? throw new InvalidOperationException("No event is shown in Calendar.");

    private static async Task<string> Completed(Task task)
    {
        await task;
        return "done";
    }

    private static async void Observe(string verb, Task<string> task)
    {
        try { Serilog.Log.Information("Debug action {Action} {Verb}: {Result}", Name, verb, await task); }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action {Action} {Verb} failed.", Name, verb); }
    }
}
#endif
