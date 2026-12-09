#nullable enable
using System;
using System.Threading.Tasks;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Services.Interfaces;

namespace Wino.Core.Providers;

public sealed class AccountTraitsResolver(IAccountService accountService, IMailProviderRegistry providers) : IAccountTraitsResolver
{
    public async Task<MailProviderTraits?> GetTraitsAsync(Guid accountId)
    {
        var account = await accountService.GetAccountAsync(accountId).ConfigureAwait(false);
        return account is null ? null : providers.GetTraits(account);
    }
}
