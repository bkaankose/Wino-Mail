using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;

namespace Wino.Core.Domain.Interfaces;

/// <summary>Tells personal Microsoft accounts from work and school accounts by the tenant they signed in with.</summary>
public interface IMicrosoftAccountKindProvider
{
    Task<bool> IsPersonalAccountAsync(MailAccount account, CancellationToken cancellationToken = default);
}
