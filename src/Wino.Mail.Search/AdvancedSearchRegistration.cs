using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.Search;

public static class AdvancedSearchRegistration
{
    /// <summary>Registers Advanced Search once: the search contract, the MIME store's notifier and the startup hook share one instance.</summary>
    public static IServiceCollection AddAdvancedSearch(this IServiceCollection services)
    {
        services.AddSingleton<AdvancedSearchService>();
        services.AddSingleton<IAdvancedSearchService>(provider => provider.GetRequiredService<AdvancedSearchService>());
        services.AddSingleton<IAdvancedSearchIndexNotifier>(provider => provider.GetRequiredService<AdvancedSearchService>());
        services.AddSingleton<IStartupInitializer>(provider => provider.GetRequiredService<AdvancedSearchService>());
        return services;
    }
}
