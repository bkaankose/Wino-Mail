#nullable enable
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Models.MailFileImport;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Imports the mail of an Outlook data file (.pst, .ost) into an account. The file is read on this device and every
/// message is stored on the account's server; synchronization then brings it into Wino. One import runs at a time.
/// </summary>
public interface IMailFileImportService
{
    /// <summary>The running import, or the last one of this session; null when there was none.</summary>
    MailFileImportProgress? Progress { get; }

    /// <summary>Lists the folders of the file.</summary>
    /// <exception cref="MailFileImportFileException">The file cannot be read.</exception>
    Task<MailFileImportContent> ReadContentAsync(string filePath, CancellationToken cancellationToken = default);

    /// <summary>The accounts whose server can store imported mail.</summary>
    Task<IReadOnlyList<MailAccount>> GetTargetAccountsAsync();

    /// <summary>
    /// Starts the import and returns; <see cref="Messaging.UI.MailFileImportProgressChanged"/> reports how it goes. A
    /// second import of the same file into the same folder skips the mail the first one stored.
    /// </summary>
    /// <exception cref="MailOperationDecisionRequiredException">The account needs a permission first.</exception>
    Task StartAsync(MailFileImportRequest request);

    void Cancel();
}
