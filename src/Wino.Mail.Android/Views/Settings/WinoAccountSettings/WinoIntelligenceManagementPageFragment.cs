using Google.Android.Material.MaterialSwitch;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.WinoAccountSettings;

/// <summary>
/// One mail account set up for Wino Intelligence (Windows WinoIntelligenceManagementPage, Mac
/// WinoIntelligenceManagementPageViewController): its status, Change folders, the labels shown in the mail list and the
/// data on this device. The page title follows the account address.
/// </summary>
public sealed class WinoIntelligenceManagementPageFragment : SettingsPageFragment<IntelligenceAccountPageViewModel>, ISettingsPageTitleSource
{
    private BindingScope? _indicatorScope;

    public string? PageTitle => ViewModel is not { } vm || string.IsNullOrWhiteSpace(vm.AccountAddress) ? Translator.SemanticIndex_Title : vm.AccountAddress;

    protected override void BuildPage()
    {
        var vm = VM;
        Bindings.Own(new ActionDisposable(() =>
        {
            _indicatorScope?.Dispose();
            _indicatorScope = null;
        }));
        Bind.Bind(vm, nameof(vm.AccountAddress), s => s.AccountAddress, _ => UpdateTitle());

        var status = Card(Translator.ActionCard_Status, null, WinoIconGlyph.None, Bind.Label(vm, nameof(vm.StatusText), s => s.StatusText));
        var change = ActionCard(Translator.IntelligenceSetup_ChangeFoldersTitle, vm.ChangeFoldersCommand);
        AddGroup(null, status, change).Footer = Translator.IntelligenceSetup_ChangeFoldersDescription;

        var indicators = AddGroup(Translator.SemanticIndex_IntelligenceIndicatorsTitle);
        indicators.Footer = Translator.SemanticIndex_IntelligenceIndicatorsDescription;
        Bind.Collection(vm.IntelligenceIndicatorSettings, () => RebuildIndicators(indicators));
        RebuildIndicators(indicators);

        AddGroup(Translator.IntelligenceSetup_DataGroupTitle,
            ActionCard(Translator.SemanticIndex_WipeData, vm.DeleteDataCommand, destructive: true)).Footer = Translator.IntelligenceSetup_DataDescription;
    }

    private void RebuildIndicators(WinoSettingsGroup group)
    {
        _indicatorScope?.Dispose();
        _indicatorScope = new BindingScope();
        var scope = _indicatorScope;
        var rows = Bind.Child(scope);
        group.Clear();
        var vm = VM;
        foreach (var item in vm.IntelligenceIndicatorSettings.ToList())
        {
            var toggle = WinoMaterialAccent.Tint(new MaterialSwitch(Ctx) { ContentDescription = item.DisplayName });
            bool applying = false;
            rows.Views.BindAny(item, i => (i.IsVisible, i.IsBusy), s =>
            {
                applying = true;
                toggle.Checked = s.IsVisible;
                applying = false;
                toggle.Enabled = !s.IsBusy && vm.IsPageReady;
            });
            rows.Views.BindAny(vm, v => v.IsPageReady, ready => toggle.Enabled = ready && !item.IsBusy);
            EventHandler<global::Android.Widget.CompoundButton.CheckedChangeEventArgs> toggled = async (_, args) =>
            {
                if (applying || !vm.IsPageReady || item.IsBusy || args.IsChecked == item.IsVisible) return;
                item.IsBusy = true;
                try { item.IsVisible = await vm.SetIntelligenceIndicatorVisibilityAsync(item.Identifier, args.IsChecked); }
                catch (Exception exception) { ReportError(exception); }
                finally
                {
                    item.IsBusy = false;
                    applying = true;
                    toggle.Checked = item.IsVisible;
                    applying = false;
                }
            };
            toggle.CheckedChange += toggled;
            scope.Own(new ActionDisposable(() => toggle.CheckedChange -= toggled));
            group.Add(new WinoSettingsCard(Ctx, item.DisplayName, null, WinoIconGlyph.None, toggle));
        }
        group.Visibility = group.Sources.Count > 0 ? global::Android.Views.ViewStates.Visible : global::Android.Views.ViewStates.Gone;
    }
}
