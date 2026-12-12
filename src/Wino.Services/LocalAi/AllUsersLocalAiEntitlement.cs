using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Interfaces;

namespace Wino.Services.LocalAi;

public sealed class AllUsersLocalAiEntitlement : ILocalAiEntitlement
{
    public ValueTask<bool> IsEntitledAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
}
