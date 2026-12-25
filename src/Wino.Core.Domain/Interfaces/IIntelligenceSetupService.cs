#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Intelligence;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Which mail accounts use Wino Intelligence, which folders it reads for smart labels and for the daily briefing,
/// and from which date it reads older mail. Processing reads these choices: per-folder flags, the start date, oldest
/// to newest, new mail before older mail.
/// </summary>
public interface IIntelligenceSetupService
{
    Task<IntelligenceSetupState> GetSetupStateAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every folder Intelligence may read, with the account's current choices. An account that is not set up gets
    /// the defaults: Inbox for both, Sent for the briefing only.
    /// </summary>
    Task<IReadOnlyList<IntelligenceFolderChoice>> GetFolderChoicesAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <param name="startDateUtc">Older mail from this date is read too. Null reads only new mail.</param>
    Task SaveSetupAsync(Guid accountId, IReadOnlyCollection<IntelligenceFolderChoice> folderChoices, DateTime? startDateUtc, CancellationToken cancellationToken = default);

    /// <summary>A folder added here is read from now on; its older mail is not read.</summary>
    Task ChangeFoldersAsync(Guid accountId, IReadOnlyCollection<IntelligenceFolderChoice> folderChoices, CancellationToken cancellationToken = default);

    /// <summary>Stops Intelligence for the account and takes it out of the daily briefing.</summary>
    Task DisconnectAsync(Guid accountId, bool deleteData, CancellationToken cancellationToken = default);

    /// <summary>Deletes the account's labels, priority and briefing items from this device. The setup stays.</summary>
    Task DeleteDataAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <param name="refreshQuota">Asks the server for the quota again instead of using the last answer.</param>
    Task<IntelligenceSetupEstimate> GetEstimateAsync(
        Guid accountId,
        IReadOnlyCollection<string> remoteFolderIds,
        DateTime? startDateUtc,
        bool refreshQuota = false,
        CancellationToken cancellationToken = default);

    Task<bool> IsInitialSyncDoneAsync(Guid accountId);
}
