using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Interfaces;

namespace Wino.Services.LocalAi;

/// <summary>The local AI features and Magika are part of Wino Pro.</summary>
public sealed class ProLocalAiEntitlement(IWinoBillingService billing) : ILocalAiEntitlement
{
    public async ValueTask<bool> IsEntitledAsync(CancellationToken cancellationToken = default)
        => await billing.HasProAsync(cancellationToken).ConfigureAwait(false);
}
