using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    public Task<IntelligenceSetupDialogResult?> ShowIntelligenceSetupDialogAsync(IntelligenceSetupDialogRequest request)
        => PresentAsync(owner => IntelligenceSetupDialog.PresentAsync(owner, services.GetRequiredService<IIntelligenceSetupService>(), request),
            (IntelligenceSetupDialogResult?)null);

    public Task<IntelligenceDisconnectChoice> ShowIntelligenceDisconnectDialogAsync(string accountAddress)
        => PresentAsync(owner => IntelligenceDisconnectDialog.PresentAsync(owner, accountAddress), new IntelligenceDisconnectChoice(false, false));
}
