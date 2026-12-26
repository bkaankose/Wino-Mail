using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Services.Models.MailItem;

namespace Wino.Services.Interfaces;

/// <summary>
/// Stores many messages in one account. A provider that has to sign in for the import keeps its connection until the
/// session is disposed. One message at a time.
/// </summary>
public interface IMailImportSession : IAsyncDisposable
{
    Task<MailImportResult> ImportMailAsync(MailImportPackage package, CancellationToken cancellationToken = default);
}
