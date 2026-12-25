using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.UIKit.Views.Dialogs;
using Wino.Mail.ViewModels.Intelligence;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Infrastructure;

/// <summary>The Wino Intelligence setup sheet and the disconnect question (Windows IntelligenceSetupDialog and IntelligenceDisconnectDialog).</summary>
public sealed partial class UIKitDialogService
{
    public Task<IntelligenceSetupDialogResult?> ShowIntelligenceSetupDialogAsync(IntelligenceSetupDialogRequest request)
        => PresentAsync(presenter =>
        {
            var wizard = new IntelligenceSetupWizard(services.GetRequiredService<IIntelligenceSetupService>(), request);
            return new IntelligenceSetupSheet(wizard).PresentAsync(presenter);
        }, null);

    /// <summary>
    /// A form sheet with the question, the "also delete" switch (the desktop check box) and Disconnect in red as the
    /// trailing button; Cancel or a swipe down keeps the setup.
    /// </summary>
    public Task<IntelligenceDisconnectChoice> ShowIntelligenceDisconnectDialogAsync(string accountAddress)
        => PresentAsync(async presenter =>
        {
            // The question is too long for a bar between Cancel and Disconnect, so it heads the sheet's body.
            var form = new FormSheet(string.Empty, null, Translator.IntelligenceSetup_DisconnectButton);
            var heading = WinoStyle.Label(Translator.IntelligenceSetup_DisconnectTitle, WinoStyle.Heading, WinoStyle.PrimaryText, 0);
            heading.AccessibilityTraits = UIAccessibilityTrait.Header;
            var message = WinoStyle.Label(string.Format(CultureInfo.CurrentCulture, Translator.IntelligenceSetup_DisconnectMessage, accountAddress),
                WinoStyle.Subheadline, WinoStyle.SecondaryText, 0);
            var text = WinoLayout.VStack(WinoStyle.Space2, heading, message);
            text.Alignment = UIStackViewAlignment.Fill;
            form.AddRow(null, text);
            var deleteData = form.AddSwitch(Translator.IntelligenceSetup_DisconnectDeleteData, false);
            if (form.Controller.NavigationItem.RightBarButtonItem is { } confirm) confirm.TintColor = UIColor.SystemRed;
            var confirmed = await form.PresentAsync(presenter);
            return new IntelligenceDisconnectChoice(confirmed, confirmed && deleteData.On);
        }, new IntelligenceDisconnectChoice(false, false));
}
