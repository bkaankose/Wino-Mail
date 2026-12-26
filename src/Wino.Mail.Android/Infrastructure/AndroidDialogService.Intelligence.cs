using System.Globalization;
using Android.Content;
using Android.Views;
using Android.Widget;
using Google.Android.Material.CheckBox;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Android.Views.Settings.WinoAccountSettings;
using Wino.Mail.ViewModels.Intelligence;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Infrastructure;

/// <summary>The Wino Intelligence setup sheet and the disconnect prompt (Windows IntelligenceSetupDialog and IntelligenceDisconnectDialog).</summary>
public sealed partial class AndroidDialogService
{
    public Task<IntelligenceSetupDialogResult?> ShowIntelligenceSetupDialogAsync(IntelligenceSetupDialogRequest request)
        => PresentAsync<IntelligenceSetupDialogResult?>((activity, completion) =>
        {
            var wizard = new IntelligenceSetupWizard(services.GetRequiredService<IIntelligenceSetupService>(), request);
            return new IntelligenceSetupSheet(activity, wizard, completion).Dialog;
        }, null);

    /// <summary>A prompt with Disconnect in the error colour; its check box also deletes the account's data.</summary>
    public async Task<IntelligenceDisconnectChoice> ShowIntelligenceDisconnectDialogAsync(string accountAddress)
    {
        MaterialCheckBox? deleteData = null;
        bool delete = false;
        var answer = await AlertAsync(
            Translator.IntelligenceSetup_DisconnectTitle,
            string.Format(CultureInfo.CurrentCulture, Translator.IntelligenceSetup_DisconnectMessage, accountAddress),
            Translator.IntelligenceSetup_DisconnectButton,
            Translator.Buttons_Cancel,
            content: context =>
            {
                var body = Body(context);
                deleteData = new MaterialCheckBox(context) { Text = Translator.IntelligenceSetup_DisconnectDeleteData };
                deleteData.SetTextColor(WinoColors.PrimaryText(context));
                WinoMaterialAccent.Tint(deleteData);
                body.AddView(deleteData, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                return body;
            },
            chosen: _ => delete = deleteData?.Checked == true,
            shown: dialog =>
            {
                if (dialog.Context is { } context) dialog.GetButton((int)DialogButtonType.Positive)?.SetTextColor(WinoColors.Critical(context));
            });
        var confirmed = answer == 0;
        return new IntelligenceDisconnectChoice(confirmed, confirmed && delete);
    }
}
