using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.Search;

public static class AdvancedSearchRegistration
{
    /// <summary>Registers the search index once: the search contract, the MIME store's notifier, the facts reader and the startup hook share one instance.</summary>
    public static IServiceCollection AddAdvancedSearch(this IServiceCollection services)
    {
        services.AddSingleton(provider => new AdvancedSearchService(
            provider.GetRequiredService<IApplicationConfiguration>(),
            provider.GetRequiredService<IMainDatabaseMailReader>(),
            provider.GetService<IMessenger>(),
            () => provider.GetService<IAccountTraitsResolver>()));
        services.AddSingleton<IAdvancedSearchService>(provider => provider.GetRequiredService<AdvancedSearchService>());
        services.AddSingleton<IAdvancedSearchIndexNotifier>(provider => provider.GetRequiredService<AdvancedSearchService>());
        services.AddSingleton<IMailFactsReader>(provider => provider.GetRequiredService<AdvancedSearchService>());
        services.AddSingleton<IMailRecipientReader>(provider => provider.GetRequiredService<AdvancedSearchService>());
        services.AddSingleton<IStartupInitializer>(provider => provider.GetRequiredService<AdvancedSearchService>());
        return services;
    }
}
