using Microsoft.Extensions.DependencyInjection;
using Wino.Mail.ViewModels.Suggestions;

namespace Wino.Mail.Linux.Infrastructure;

internal static partial class LinuxViewModelRegistration
{
    /// <summary>This head draws the local model's suggestions (the Preview style); it replaces the shared default, which draws none.</summary>
    static partial void RegisterSuggestions(IServiceCollection services)
    {
        services.AddSingleton(provider => new SmartSuggestionOptions(provider.GetService<SuggestionMuteStore>())
        {
            HasPresenter = true
        });
    }
}
