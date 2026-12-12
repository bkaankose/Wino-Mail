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
/// attached is a draft check, and a promise with a day ("I'll send it by Friday") offers a task after the message left.
/// A marked date in the text opens an event or a task from the composer's menu.
/// </summary>
public partial class ComposePageViewModel
{
    /// <summary>Every composer shows at most one offer at a time; the next navigation or send closes it.</summary>
    public const string CommitmentInfoBarKey = "compose-commitment";

    private readonly ILocalAiService? _localAi;
    private readonly Links.ConnectedItemsCoordinator? _connectedItems;
    private TextAnalysis? _sendAnalysis;

    /// <summary>Reads the user's own text for Send, once per send. Empty without a local model or a composer that has one.</summary>
    private async Task<TextAnalysis> AnalyzeForSendAsync(IComposeDraftChecks checks)
    {
        Interlocked.Exchange(ref _sendAnalysis, null);

        if (_localAi is not { IsAvailable: true })
            return TextAnalysis.Empty;

        try
        {
            var analysis = await checks.AnalyzeOwnTextAsync();
            Interlocked.Exchange(ref _sendAnalysis, analysis);
            return analysis;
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

    private void OfferCommitmentTask(MailCopy? sentMail)
    {
        var analysis = Interlocked.Exchange(ref _sendAnalysis, null);
        if (sentMail is null || analysis is null || _connectedItems is not { } connectedItems || !analysis.Signals.Contains(TextSignal.Commitment))
            return;

        var today = DateOnly.FromDateTime(DateTime.Now);
        var days = analysis.Entities
            .Where(static entity => entity.Confidence >= SuggestionConfidence.SureConfidence)
            .Select(static entity => entity.Value)
            .OfType<DateValue>()
            .Where(value => value.Date >= today)
            .ToList();

        var due = days.FirstOrDefault(static value => value.Modifier is DateModifier.By or DateModifier.Before or DateModifier.Until) ?? days.FirstOrDefault();
        if (due is null)
            return;

        var culture = CultureInfo.CurrentCulture;
        var day = due.Date.ToDateTime(TimeOnly.MinValue);
        var label = string.Format(culture, Translator.ComposeCommitment_CreateTaskFormat, $"{day.ToString("ddd", culture)}, {day.ToString("M", culture)}");

        Messenger.Send(new InfoBarMessageRequested(
            InfoBarMessageType.Information,
            Translator.ComposeCommitment_Title,
            Translator.ComposeCommitment_Message,
            label,
            () => _ = CreateCommitmentTaskAsync(connectedItems, sentMail, day),
            CommitmentInfoBarKey));
    }

    private void CloseCommitmentOffer() => Messenger.Send(new InfoBarCloseRequested(CommitmentInfoBarKey));

    private async Task CreateCommitmentTaskAsync(Links.ConnectedItemsCoordinator connectedItems, MailCopy sentMail, DateTime due)
    {
        try
        {
            await connectedItems.CreateTaskFromMailAsync(sentMail, due);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Creating the task for a promise in a sent message failed.");
            _dialogService.InfoBarMessage(Translator.Info_RequestCreationFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }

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
