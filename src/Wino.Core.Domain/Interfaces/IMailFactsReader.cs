#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.AdvancedSearch;

namespace Wino.Core.Domain.Interfaces;

/// <summary>Reads the stored <see cref="MailFacts"/> of downloaded messages. Never throws: a file that is not indexed, or an index that cannot be read, is left out of the result.</summary>
public interface IMailFactsReader
{
    Task<IReadOnlyList<MailFacts>> GetAsync(Guid accountId, IReadOnlyList<Guid> fileIds, CancellationToken cancellationToken = default);
}
