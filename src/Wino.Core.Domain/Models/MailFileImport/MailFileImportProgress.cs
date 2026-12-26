#nullable enable
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.MailFileImport;

/// <summary>The running import, or the last one of this session.</summary>
/// <param name="AlreadyImportedCount">Mail an earlier import of the same file already stored in the account.</param>
/// <param name="FailedCount">Mail the file could not give or the server refused.</param>
public sealed record MailFileImportProgress(
    MailFileImportState State,
    string FileName,
    string AccountName,
    int TotalCount,
    int ImportedCount = 0,
    int AlreadyImportedCount = 0,
    int FailedCount = 0,
    MailFileImportStopReason StopReason = MailFileImportStopReason.None)
{
    public bool IsRunning => State is MailFileImportState.PreparingFolders or MailFileImportState.Importing;

    public int ProcessedCount => ImportedCount + AlreadyImportedCount + FailedCount;
}
