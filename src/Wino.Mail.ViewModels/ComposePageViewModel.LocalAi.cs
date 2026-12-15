#nullable enable
using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.AI;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

/// <summary>
/// The local model in the composer. Send reads the user's own text once: a mention of an attachment with nothing
/// attached is a draft check.
/// A marked date in the text opens an event or a task from the composer's menu.
/// </summary>
public partial class ComposePageViewModel
{
    private readonly ILocalAiService? _localAi;
    private readonly Links.ConnectedItemsCoordinator? _connectedItems;

    /// <summary>Reads the user's own text for Send, once per send. Empty without a local model or a composer that has one.</summary>
    private async Task<TextAnalysis> AnalyzeForSendAsync(IComposeDraftChecks checks)
    {
        if (_localAi is not { IsAvailable: true })
            return TextAnalysis.Empty;

        try
        {
            return await checks.AnalyzeOwnTextAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Reading the message before sending failed; it is sent without the local checks.");
            return TextAnalysis.Empty;
        }
    }

    /// <summary>
    /// The text mentions an attachment and the message carries none. Pictures in the text are not attachments; they
    /// are not in <see cref="IncludedAttachments"/>.
    /// </summary>
    private bool IsAttachmentMissing(TextAnalysis analysis)
        => analysis.Signals.Contains(TextSignal.AttachmentMention) && IncludedAttachments.Count == 0;

    /// <summary>Opens a new event on a date marked in the user's text, with the subject as its title. The draft stays saved.</summary>
    [RelayCommand]
    private async Task AddDateToCalendarAsync(MailDetectedDate? date)
    {
        if (date is null || CurrentMailDraftItem?.MailCopy is not { } draft || _connectedItems is null)
            return;

        try
        {
            await UpdateMimeChangesAsync();

            var (start, end, isAllDay) = MailRenderingPageViewModel.GetEventTimes(date);
            await _connectedItems.CreateEventFromMailAsync(draft, start, end, isAllDay, Subject);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Opening an event from a date in the composer failed.");
            _dialogService.InfoBarMessage(Translator.Info_RequestCreationFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }

    /// <summary>Creates a task due on a date marked in the user's text.</summary>
    [RelayCommand]
    private async Task CreateTaskForDateAsync(MailDetectedDate? date)
    {
        if (date is null || CurrentMailDraftItem?.MailCopy is not { } draft || _connectedItems is null)
            return;

        try
        {
            await _connectedItems.CreateTaskFromMailAsync(draft, date.Date.ToDateTime(TimeOnly.MinValue), Subject);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Creating a task from a date in the composer failed.");
            _dialogService.InfoBarMessage(Translator.Info_RequestCreationFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }
}
