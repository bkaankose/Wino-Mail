#nullable enable
using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels.Calendar.Printing;

namespace Wino.Mail.ViewModels.Calendar;

public partial class EventDetailsPageViewModel
{
    private readonly CalendarPrintService? _calendarPrintService;
    private readonly IHtmlPrintPresenter? _htmlPrintPresenter;

    /// <summary>False on a head that has no calendar print presenter.</summary>
    public bool CanPrintEvent => _calendarPrintService is not null && _htmlPrintPresenter is not null;

    [RelayCommand(CanExecute = nameof(CanPrintEvent))]
    private async Task PrintEventAsync()
    {
        if (_calendarPrintService is not { } printService || _htmlPrintPresenter is not { } presenter || CurrentEvent is not { } item)
            return;

        try
        {
            await CalendarPrintFlow.PrintAsync(presenter, _dialogService, printService.BuildEvent(item));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Building the event printout failed.");
            _dialogService.InfoBarMessage(Translator.DialogMessage_PrintingFailedTitle, Translator.CalendarPrint_FailedMessage, InfoBarMessageType.Error);
        }
    }
}
