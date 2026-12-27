#nullable enable
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.MailFileImport;

/// <summary>The words for an import's state, shared by the settings page and the message shown when it ends.</summary>
public static class MailFileImportText
{
    public static string Describe(MailFileImportProgress progress)
    {
        if (progress.State == MailFileImportState.PreparingFolders)
            return string.Format(Translator.MailFileImport_PreparingFolders, progress.AccountName);

        if (progress.State == MailFileImportState.Importing)
            return string.Format(Translator.MailFileImport_Importing, progress.ProcessedCount, progress.TotalCount, progress.AccountName);

        var text = string.Format(Translator.MailFileImport_ResultImported, progress.ImportedCount, progress.TotalCount, progress.AccountName);

        if (progress.AlreadyImportedCount > 0)
            text += " " + string.Format(Translator.MailFileImport_ResultAlreadyImported, progress.AlreadyImportedCount);

        if (progress.FailedCount > 0)
            text += " " + string.Format(Translator.MailFileImport_ResultFailed, progress.FailedCount);

        var reason = progress.StopReason switch
        {
            MailFileImportStopReason.PermissionRequired => string.Format(Translator.MailFileImport_StopPermissionRequired, progress.AccountName),
            MailFileImportStopReason.SignInRejected => string.Format(Translator.MailFileImport_StopSignInRejected, progress.AccountName),
            MailFileImportStopReason.FolderCreationFailed => string.Format(Translator.MailFileImport_StopFolderCreationFailed, progress.AccountName),
            MailFileImportStopReason.TooManyFailures => Translator.MailFileImport_StopTooManyFailures,
            MailFileImportStopReason.FileUnreadable => Translator.MailFileImport_StopFileUnreadable,
            _ => string.Empty
        };

        if (reason.Length > 0)
            text += " " + reason;

        return progress.State == MailFileImportState.Completed ? text : text + " " + Translator.MailFileImport_ResumeHint;
    }
}
