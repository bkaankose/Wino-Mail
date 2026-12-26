using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.MacOS.Views.Dialogs;
using Wino.Mail.ViewModels.Intelligence;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>The Wino Intelligence setup sheet and the disconnect alert (Windows IntelligenceSetupDialog and IntelligenceDisconnectDialog).</summary>
public sealed partial class AppKitDialogService
{
    public Task<IntelligenceSetupDialogResult?> ShowIntelligenceSetupDialogAsync(IntelligenceSetupDialogRequest request)
        => PresentAsync(window =>
        {
            var wizard = new IntelligenceSetupWizard(services!.GetRequiredService<IIntelligenceSetupService>(), request);
            return new IntelligenceSetupSheet(wizard).PresentAsync(window);
        });

    /// <summary>An alert sheet with Disconnect as a destructive button; its check box also deletes the account's data.</summary>
    public async Task<IntelligenceDisconnectChoice> ShowIntelligenceDisconnectDialogAsync(string accountAddress)
    {
        var deleteData = false;
        var answer = await AlertAsync(
            Translator.IntelligenceSetup_DisconnectTitle,
            string.Format(CultureInfo.CurrentCulture, Translator.IntelligenceSetup_DisconnectMessage, accountAddress),
            [Translator.IntelligenceSetup_DisconnectButton, Translator.Buttons_Cancel],
            configure: alert =>
            {
                alert.Buttons[0].HasDestructiveAction = true;
                alert.Buttons[1].KeyEquivalent = "\u001b";
                alert.ShowsSuppressionButton = true;
                alert.SuppressionButton!.Title = Translator.IntelligenceSetup_DisconnectDeleteData;
                alert.SuppressionButton.State = AppKit.NSCellStateValue.Off;
            },
            completed: alert => deleteData = alert.SuppressionButton?.State == AppKit.NSCellStateValue.On);
        var confirmed = answer == 0;
        return new IntelligenceDisconnectChoice(confirmed, confirmed && deleteData);
    }
}
