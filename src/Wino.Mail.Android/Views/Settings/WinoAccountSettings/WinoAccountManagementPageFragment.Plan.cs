using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.WinoAccountSettings;

/// <summary>
/// The plan (Windows "Plan and add-ons"): the plan line, then Wino Plus and Wino Pro as status rows. Android sells
/// nothing (IPlatformCapabilities.Purchases is false), so the rows show Unlocked, Pro that includes Plus, or Not
/// owned, and the footer says where Plus and Pro are sold.
/// </summary>
public sealed partial class WinoAccountManagementPageFragment
{
    private void AddPlanRows(WinoSettingsGroup group)
    {
        var vm = VM;

        group.Add(Card(Translator.WinoPlan_Title, null, WinoIconGlyph.None, Bind.Label(vm, nameof(vm.PlanText), s => s.PlanText, maximumLines: 2)));

        var plusValue = Text(string.Empty, WinoTextStyle.Description, maxLines: 2);
        var proValue = Text(string.Empty, WinoTextStyle.Description, maxLines: 2);
        group.Add(Card(Translator.WinoAddOn_PLUS_Name, null, WinoIconGlyph.None, plusValue));
        group.Add(Card(Translator.WinoAddOn_PRO_Name, null, WinoIconGlyph.None, proValue));

        void Update()
        {
            // Plus owned through Pro reads as included; a Plus or Pro purchase reads Unlocked.
            plusValue.Text = !vm.ShowPlusOwned ? Translator.WinoPlan_NotOwned
                : vm.CurrentPlan == WinoPlan.Pro ? vm.PlusSubtitleText
                : Translator.WinoAccount_Management_Unlocked;
            proValue.Text = vm.ShowProOwned ? Translator.WinoAccount_Management_Unlocked : Translator.WinoPlan_NotOwned;
            group.Footer = vm.CurrentPlan == WinoPlan.Pro ? null : Translator.WinoPlan_SoldOnWebsiteAndDesktop;
        }

        Bind.Bind(vm, nameof(vm.ShowPlusOwned), s => s.ShowPlusOwned, _ => Update());
        Bind.Bind(vm, nameof(vm.ShowProOwned), s => s.ShowProOwned, _ => Update());
        Bind.Bind(vm, nameof(vm.CurrentPlan), s => s.CurrentPlan, _ => Update());
        Bind.Bind(vm, nameof(vm.PlusSubtitleText), s => s.PlusSubtitleText, _ => Update());
        Update();
    }

    /// <summary>Signed out: the plan this device has (always Free on Android without a Wino Account).</summary>
    private WinoSettingsGroup SignedOutPlanGroup()
    {
        var group = new WinoSettingsGroup(Ctx, null);
        AddPlanRows(group);
        return group;
    }
}
