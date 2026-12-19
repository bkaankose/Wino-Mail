#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Wino.Core.Domain.Interfaces;

/// <summary>Reads the To recipients of downloaded messages from the search index. Never throws: a file that is not indexed is left out.</summary>
public interface IMailRecipientReader
{
    /// <summary>The To line of each indexed file, as <see cref="Models.MailItem.MailRecipientDisplay.Format"/> builds it.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetToDisplayAsync(Guid accountId, IReadOnlyList<Guid> fileIds, CancellationToken cancellationToken = default);
}
