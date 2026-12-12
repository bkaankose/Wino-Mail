using System.Windows.Input;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings.WinoAccountSettings;

/// <summary>
/// Signed out: the page intro with the benefit art and Sign in / Create account, the plan with Plus and Pro (App Store
/// purchases need no Wino Account), then What you get with one row per offer. A row shows its Free or Add-on tag and
/// opens the offer's detail page.
/// </summary>
public sealed partial class WinoAccountManagementPageViewController
{
    private UIView SignedOutPanel()
    {
        var vm = ViewModel;
        var artwork = new WinoAccountBenefitIllustrationView { Kind = WinoAccountBenefitType.DeviceTransfer };
        artwork.WidthAnchor.ConstraintEqualTo(220).Active = true;
        var intro = new WinoSettingsPageIntro(Translator.WinoAccount_SettingsSection_Title, Translator.Mobile_WinoAccount_OfferText, artwork: artwork)
        {
            AccessibilityIdentifier = "WinoAccountSignedOutIntro",
        };
        intro.SetActions(Translator.Mobile_Account_SignIn, () => Run(vm.SignInCommand), Translator.Mobile_Account_CreateAccount, () => Run(vm.RegisterCommand));

        var offers = new WinoSettingsGroup(Translator.Mobile_WinoAccount_WhatYouGet) { Footer = Translator.Mobile_WinoAccount_BenefitsFooter };
        offers.AddRange(vm.Benefits.ToList().Select(OfferRow).ToArray());

        var plan = new WinoSettingsGroup(Translator.WinoAccount_Management_AddOnsSectionHeader);
        plan.AddRange(PlanRow(), PlusRow(), ProRow());

        var panel = Panel();
        AddTo(panel, intro);
        AddTo(panel, plan);
        AddTo(panel, offers);
        return panel;
    }

    private WinoSettingsRow OfferRow(WinoAccountBenefitItemViewModel benefit)
    {
        var row = new WinoSettingsRow(OfferTitle(benefit))
        {
            Trailing = SettingsRowParts.Tag(benefit.BadgeText),
            Accessory = WinoSettingsAccessory.Chevron,
            Activates = true,
        };
        row.Activated += (_, _) => OpenOffer(benefit);
        return row;
    }

    private string OfferTitle(WinoAccountBenefitItemViewModel benefit) => benefit.Type switch
    {
        WinoAccountBenefitType.DeviceTransfer => Translator.Mobile_WinoAccount_MoveToDevice,
        WinoAccountBenefitType.Entitlements => Translator.Mobile_WinoAccount_AddOnsFollow,
        WinoAccountBenefitType.Intelligence => Translator.WinoAddOn_AI_PACK_Name,
        _ => Translator.WinoAddOn_UNLIMITED_ACCOUNTS_Name,
    };

    /// <summary>The offer's detail: its illustration, lede, points and call to action, on a page of its own.</summary>
    private void OpenOffer(WinoAccountBenefitItemViewModel benefit)
    {
        ViewModel.SelectedBenefit = benefit;
        PushPage(OfferTitle(benefit), () =>
        {
            var detail = new WinoAccountBenefitDetailPanel();
            detail.Show(benefit);
            Bind.OnActivated(detail.CallToAction, () => Run(benefit.CtaCommand));
            Add(detail);
        });
    }

    private void Run(ICommand? command, object? parameter = null)
    {
        try
        {
            if (command?.CanExecute(parameter) == true) command.Execute(parameter);
        }
        catch (Exception exception) { ReportError(exception); }
    }
}
