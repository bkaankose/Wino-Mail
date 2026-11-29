#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Printing;

namespace Wino.Mail.ViewModels.Calendar.Printing;

/// <summary>Sends a calendar printout to the print dialog or to a PDF file and reports the outcome in an info bar.</summary>
internal static class CalendarPrintFlow
{
    public static async Task PrintAsync(IHtmlPrintPresenter presenter, IMailDialogService dialogService, HtmlPrintRequest request)
    {
        try
        {
            var result = await presenter.PrintAsync(request);
            if (result == PrintingResult.Failed)
                dialogService.InfoBarMessage(Translator.DialogMessage_PrintingFailedTitle, Translator.CalendarPrint_FailedMessage, InfoBarMessageType.Error);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Printing the calendar failed.");
            dialogService.InfoBarMessage(Translator.DialogMessage_PrintingFailedTitle, Translator.CalendarPrint_FailedMessage, InfoBarMessageType.Error);
        }
    }

    public static async Task SavePdfAsync(IHtmlPrintPresenter presenter, IMailDialogService dialogService, HtmlPrintRequest request, string fileName)
    {
        try
        {
            var folder = await dialogService.PickFolderAsync();
            if (string.IsNullOrEmpty(folder))
                return;

            var path = Path.Combine(folder, fileName);
            var result = await presenter.ExportPdfAsync(request, path);

            if (result.IsSuccess)
            {
                dialogService.InfoBarMessage(Translator.Info_PDFSaveSuccessTitle, string.Format(Translator.Info_PDFSaveSuccessMessage, path), InfoBarMessageType.Success);
            }
            else if (result.Status is not (PlatformOperationStatus.Cancelled or PlatformOperationStatus.Unavailable))
            {
                dialogService.InfoBarMessage(Translator.Info_PDFSaveFailedTitle, result.ErrorMessage ?? Translator.CalendarPrint_FailedMessage, InfoBarMessageType.Error);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Saving the calendar as PDF failed.");
            dialogService.InfoBarMessage(Translator.Info_PDFSaveFailedTitle, Translator.CalendarPrint_FailedMessage, InfoBarMessageType.Error);
        }
    }
}
