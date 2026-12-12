using System.Threading;
using System.Threading.Tasks;

namespace Wino.Core.Domain.Interfaces;

/// <summary>Whether the user's plan includes the local AI features (a Pro feature).</summary>
public interface ILocalAiEntitlement
{
    ValueTask<bool> IsEntitledAsync(CancellationToken cancellationToken = default);
}
