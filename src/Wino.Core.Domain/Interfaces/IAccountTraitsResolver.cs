#nullable enable
using System;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Accounts;

namespace Wino.Core.Domain.Interfaces;

/// <summary>The provider traits of an account by its id, for code that knows only the id.</summary>
public interface IAccountTraitsResolver
{
    /// <summary>The account's traits; null when the account does not exist.</summary>
    Task<MailProviderTraits?> GetTraitsAsync(Guid accountId);
}
