#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.ViewModels.Calendar.Printing;

namespace Wino.Mail.ViewModels.Calendar;

public partial class CalendarPageViewModel
{
    private readonly CalendarPrintService? _calendarPrintService;
    private readonly IHtmlPrintPresenter? _htmlPrintPresenter;

    /// <summary>False on a head that has no calendar print presenter.</summary>
    public CalendarDisplayType WeekViewType
    {
        get => _preferencesService.CalendarWeekViewType;
        set => _preferencesService.CalendarWeekViewType = value;
    }

    public bool CanPrintCalendar => _calendarPrintService is not null && _htmlPrintPresenter is not null;

    [RelayCommand(CanExecute = nameof(CanPrintCalendar))]
    private async Task PrintCalendarAsync()
    {
        if (_calendarPrintService is not { } printService || _htmlPrintPresenter is not { } presenter)
            return;

        var today = DateOnly.FromDateTime(DateTime.Now);
        var visible = CurrentVisibleRange;
        var context = new CalendarPrintRangeContext(
            today,
            visible?.StartDate ?? today,
            visible?.EndDate ?? today,
            CurrentSettings?.FirstDayOfWeek ?? DayOfWeek.Monday);

        var defaults = (printService.LastOptions ?? CalendarPrintService.DefaultOptions(context.CurrentViewStart, context.CurrentViewEnd)) with
        {
            RangeKind = CalendarPrintRangeKind.CurrentView,
            From = context.CurrentViewStart,
            To = context.CurrentViewEnd
        };

        var choice = await _dialogService.ShowCalendarPrintDialogAsync(defaults, context);
        if (choice is null)
            return;

        printService.LastOptions = choice.Options;

        var (start, end) = CalendarPrintRange.Resolve(choice.Options, context);
        if (CalendarPrintRange.Validate(choice.Options.Layout, start, end) is not null)
            return;

        try
        {
            var calendars = AccountCalendarStateService.ActiveCalendars.ToList();
            var request = await printService.BuildCalendarAsync(calendars, choice.Options, start, end);

            if (choice.Action == CalendarPrintAction.SaveAsPdf)
                await CalendarPrintFlow.SavePdfAsync(presenter, _dialogService, request, CalendarPrintService.PdfFileName(start, end));
            else
                await CalendarPrintFlow.PrintAsync(presenter, _dialogService, request);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Building the calendar printout failed.");
            _dialogService.InfoBarMessage(Translator.DialogMessage_PrintingFailedTitle, Translator.CalendarPrint_FailedMessage, InfoBarMessageType.Error);
        }
    }
}
