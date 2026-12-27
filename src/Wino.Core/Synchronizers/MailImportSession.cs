using System.Threading;
using System.Threading.Tasks;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Core.Synchronizers;

/// <summary>The session of a provider whose <see cref="IWinoSynchronizerBase.ImportMailAsync"/> needs no connection of its own.</summary>
internal sealed class MailImportSession(IWinoSynchronizerBase synchronizer) : IMailImportSession
{
    public Task<MailImportResult> ImportMailAsync(MailImportPackage package, CancellationToken cancellationToken = default)
        => synchronizer.ImportMailAsync(package, cancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
