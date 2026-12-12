#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Attachments;
using Wino.Mail.ViewModels.Data;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Mail.ViewModels.Common.Attachments;

/// <summary>Opens and saves a received attachment, for the reader and for the person hub.</summary>
public sealed class MailAttachmentActions(
    IAttachmentFileService files,
    IMailDialogService dialogs,
    IPreferencesService preferences,
    IMimeFileService mimeFiles,
    IMailService mailService,
    ISynchronizationManager synchronizationManager,
    IMailAttachmentIndexService attachmentIndex)
{
    public async Task OpenAsync(MailAttachmentViewModel attachment, string workingFolderPath)
    {
        ArgumentNullException.ThrowIfNull(attachment);

        try
        {
            if (!await CoreBaseViewModel.ConfirmExecutableAttachmentAsync(preferences, dialogs, attachment.FileName, fromReceivedMail: true))
                return;

            attachment.IsBusy = true;
            var source = attachment.CreateFileSource(AttachmentFileOrigin.Received);
            var detection = attachment.InspectionTask != null
                ? await attachment.GetInspectionAsync()
                : await files.InspectAsync(source);
            var result = await files.OpenAsync(source, workingFolderPath, detection, mismatchApproved: false);

            if (result.Status == AttachmentFileOperationStatus.ConfirmationRequired)
            {
                var approved = await dialogs.ShowWinoCustomMessageDialogAsync(
                    Translator.Attachment_ContentTypeMismatchTitle,
                    string.Format(
                        Translator.Attachment_ContentTypeMismatchMessage,
                        attachment.FileName,
                        detection.Description ?? detection.Label ?? Translator.Attachment_UnknownContentType),
                    Translator.Attachment_OpenAnyway,
                    WinoCustomMessageDialogIcon.Warning,
                    Translator.Buttons_Cancel);

                if (approved)
                    result = await files.OpenAsync(source, workingFolderPath, detection, mismatchApproved: true);
            }

            if (result.Status is AttachmentFileOperationStatus.Failed or AttachmentFileOperationStatus.PolicyBlocked or AttachmentFileOperationStatus.Unavailable)
                throw new IOException(result.ErrorMessage);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to open attachment.");

            ShowOpenFailed();
        }
        finally
        {
            attachment.IsBusy = false;
        }
    }

    public async Task SaveAsync(MailAttachmentViewModel attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);

        if (!await CoreBaseViewModel.EnsureExecutableAttachmentSaveAllowedAsync(preferences, dialogs, attachment.FileName))
            return;

        try
        {
            attachment.IsBusy = true;

            var pickedPath = await dialogs.PickFolderAsync();

            if (string.IsNullOrEmpty(pickedPath)) return;

            var result = await files.SaveAsync(attachment.CreateFileSource(AttachmentFileOrigin.Received), pickedPath);

            if (!result.IsSuccess)
                throw new IOException(result.ErrorMessage);

            dialogs.InfoBarMessage(Translator.Info_AttachmentSaveSuccessTitle, Translator.Info_AttachmentSaveSuccessMessage, InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save attachment.");

            dialogs.InfoBarMessage(Translator.Info_AttachmentSaveFailedTitle, Translator.Info_AttachmentSaveFailedMessage, InfoBarMessageType.Error);
        }
        finally
        {
            attachment.IsBusy = false;
        }
    }

    /// <summary>
    /// Produces an indexed attachment for the person hub, downloading its message when the MIME is not stored.
    /// Null when the part cannot be produced; the failure was shown. When the stored message no longer matches the
    /// index, the message is indexed again and the caller refreshes its list.
    /// </summary>
    public async Task<ResolvedMailAttachment?> ResolveAsync(Guid accountId, Guid fileId, Guid mailUniqueId, int partIndex,
        string expectedFileName, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await mimeFiles.IsMimeExistAsync(accountId, fileId))
            {
                var mail = await mailService.GetSingleMailItemAsync(mailUniqueId);

                if (mail != null)
                    await synchronizationManager.DownloadMimeMessageAsync(mail, accountId, cancellationToken);

                if (!await mimeFiles.IsMimeExistAsync(accountId, fileId))
                {
                    ShowOpenFailed();
                    return null;
                }
            }

            var information = await mimeFiles.GetMimeMessageInformationAsync(fileId, accountId, cancellationToken);
            var parts = MailAttachmentParts.Enumerate(information.MimeMessage, mimeFiles.SecureMimeContextFactory);
            var match = parts.Parts.FirstOrDefault(part => part.PartIndex == partIndex);

            if (match == null || !string.Equals(MailAttachmentParts.DisplayFileName(match.Part), expectedFileName, StringComparison.Ordinal))
            {
                await attachmentIndex.IndexAsync(accountId, fileId, information.MimeMessage, allowDecryption: true, cancellationToken);
                ShowOpenFailed();
                return null;
            }

            return new ResolvedMailAttachment(new MailAttachmentViewModel(match.Part), information.Path);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load an attachment for the person hub.");

            ShowOpenFailed();
            return null;
        }
    }

    private void ShowOpenFailed()
        => dialogs.InfoBarMessage(Translator.Info_AttachmentOpenFailedTitle, Translator.Info_AttachmentOpenFailedMessage, InfoBarMessageType.Error);
}

public sealed record ResolvedMailAttachment(MailAttachmentViewModel Attachment, string WorkingFolderPath);
