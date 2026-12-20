using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using MimeKit.Cryptography;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reader;
using Wino.Services.Models.MailItem;
using Wino.Services.Models.Reader;

namespace Wino.Services.Interfaces;

public interface IMimeFileService
{
    /// <summary>
    /// Finds the EML file for the given mail id for address, parses and returns MimeMessage.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Mime message information</returns>
    Task<MimeMessageInformation> GetMimeMessageInformationAsync(Guid fileId, Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the mime message information for the given EML file bytes.
    /// This override is used when EML file association launch is used
    /// because we may not have the access to the file path.
    /// </summary>
    /// <param name="fileBytes">Byte array of the file.</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Mime message information</returns>
    Task<MimeMessageInformation> GetMimeMessageInformationAsync(byte[] fileBytes, string emlFilePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves EML file to the disk.
    /// </summary>
    /// <param name="copy">MailCopy of the native message.</param>
    /// <param name="mimeMessage">MimeMessage that is parsed from native message.</param>
    /// <param name="accountId">Which account Id to save this file for.</param>
    Task<bool> SaveRemoteMimeMessageAsync(Guid fileId, MimeMessage mimeMessage, Guid accountId, string remoteId);

    Task<bool> SaveDraftMimeMessageAsync(Guid fileId, MimeMessage mimeMessage, Guid accountId);

    Task<bool> SaveMimeMessageAsync(Guid fileId, MimeMessage mimeMessage, Guid accountId);

    /// <summary>
    /// Returns a path that all Mime resources (including eml) is stored for this MailCopyId
    /// This is useful for storing previously rendered attachments as well.
    /// </summary>
    /// <param name="accountAddress">Account address</param>
    /// <param name="mailCopyId">Resource mail copy id</param>
    Task<string> GetMimeResourcePathAsync(Guid accountId, Guid fileId);

    /// <summary>
    /// Returns whether mime file exists locally or not.
    /// </summary>
    Task<bool> IsMimeExistAsync(Guid accountId, Guid fileId);

    /// <summary>
    /// Creates the S/MIME context the readers, reply quotes and forwarded attachments decrypt and verify with. The
    /// caller disposes each context it creates.
    /// </summary>
    Func<SecureMimeContext> SecureMimeContextFactory { get; }

    /// <summary>
    /// Deletes the given mime file from the disk.
    /// </summary>
    Task<bool> DeleteMimeMessageAsync(Guid accountId, Guid fileId);

    Task<string> GetTranslationMapJsonAsync(Guid accountId, Guid fileId, string cacheKey, CancellationToken cancellationToken = default);

    Task SaveTranslationMapJsonAsync(Guid accountId, Guid fileId, string cacheKey, string json, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns cached summary text for the given mime resource if it exists.
    /// </summary>
    Task<string> GetSummaryTextAsync(Guid accountId, Guid fileId, string cacheKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves summary text for the given mime resource.
    /// </summary>
    Task SaveSummaryTextAsync(Guid accountId, Guid fileId, string cacheKey, string summary, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes every file in the mime cache for the given account.
    /// </summary>
    /// <param name="accountId">Account id.</param>
    /// <param name="keepSearchEntries">
    /// True when the user deletes downloaded mail on the Storage page: the mail keeps its search entries and stays
    /// findable until the account is removed. False when the account's mail data goes away (reset, removal).
    /// </param>
    Task DeleteUserMimeCacheAsync(Guid accountId, bool keepSearchEntries = false);

    /// <summary>
    /// Root folder that holds every account's MIME storage.
    /// </summary>
    string GetMimeRootPath();

    /// <summary>
    /// Total on-disk size of each account's MIME storage, in bytes. Missing folders count as zero.
    /// </summary>
    Task<Dictionary<Guid, long>> GetAccountsMimeStorageSizesAsync(IEnumerable<Guid> accountIds);

    /// <summary>
    /// Deletes the MIME folders of the given files for the account and returns how many folders were removed. For the
    /// Storage page: the messages keep their search entries and stay findable until the account is removed.
    /// </summary>
    Task<int> DeleteMimeStorageAsync(Guid accountId, IEnumerable<Guid> fileIds);
}
