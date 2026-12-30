using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// One mail account set up for Wino Intelligence (Windows WinoIntelligenceManagementPage): its status, Change folders,
/// the labels shown in the mail list and the data on this device. The window title follows the account address.
/// </summary>
public sealed class WinoIntelligenceManagementPageViewController(IntelligenceAccountPageViewModel viewModel,
    IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<IntelligenceAccountPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private readonly NSStackView _indicatorRows = WinoLayout.VStack(0);
    private BindingScope? _indicatorScope;

    public string? PageTitle => string.IsNullOrWhiteSpace(ViewModel.AccountAddress) ? Translator.SemanticIndex_Title : ViewModel.AccountAddress;
    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        Bind.Bind(vm, nameof(vm.AccountAddress), s => s.AccountAddress, _ => PageTitleChanged?.Invoke(this, EventArgs.Empty));

        var status = Bind.Label(vm, nameof(vm.StatusText), s => s.StatusText, WinoStyle.BodyStrong, WinoStyle.SecondaryText, 0);
        status.AccessibilityRole = NSAccessibilityRoles.StaticTextRole;
        Add(status);

        var change = Bind.Button(Translator.IntelligenceSetup_ChangeFoldersButton, vm.ChangeFoldersCommand);
        WinoAccessibility.Label(change, Translator.IntelligenceSetup_ChangeFoldersTitle);
        AddGroup(null, Card(Translator.IntelligenceSetup_ChangeFoldersTitle, Translator.IntelligenceSetup_ChangeFoldersDescription, WinoIconGlyph.Folder, change));

        var indicators = new WinoSettingsExpander(Translator.SemanticIndex_IntelligenceIndicatorsTitle,
            Translator.SemanticIndex_IntelligenceIndicatorsDescription, WinoIconGlyph.NoteEdit);
        _indicatorRows.Alignment = NSLayoutAttribute.Leading;
        indicators.Add(_indicatorRows, 0, 0, 0, 0);
        Bind.Bind(vm, nameof(vm.IsPageReady), s => s.IsPageReady, on => SettingsBinder.SetEnabled(_indicatorRows, on));
        AddGroup(Translator.SemanticIndex_CoverageFeaturesGroupTitle, indicators);

        var delete = Bind.Button(Translator.Buttons_Delete, vm.DeleteDataCommand);
        delete.HasDestructiveAction = true;
        delete.BezelColor = WinoStyle.Critical;
        WinoAccessibility.Label(delete, Translator.IntelligenceSetup_DeleteDataTitle);
        AddGroup(Translator.IntelligenceSetup_DataGroupTitle,
            Card(Translator.IntelligenceSetup_DataTitle, Translator.IntelligenceSetup_DataDescription, WinoIconGlyph.LockClosed, delete));

        Bind.Collection(vm.IntelligenceIndicatorSettings, RebuildIndicators);
    }

    private void RebuildIndicators()
    {
        _indicatorScope?.Dispose();
        _indicatorScope = Bindings.Own(new BindingScope());
        var scope = _indicatorScope;
        IntelligenceSettingsViews.Clear(_indicatorRows);
        foreach (var item in ViewModel.IntelligenceIndicatorSettings.ToList())
        {
            var toggle = new WinoSwitch { TranslatesAutoresizingMaskIntoConstraints = false };
            WinoAccessibility.Label(toggle, item.DisplayName);
            scope.Own(new AnyPropertyBinding<IntelligenceIndicatorSettingsItem, (bool IsVisible, bool IsBusy)>(
                item, i => (i.IsVisible, i.IsBusy), s =>
                {
                    toggle.State = s.IsVisible ? 1 : 0;
                    toggle.Enabled = !s.IsBusy && ViewModel.IsPageReady;
                }, Dispatcher, ReportError));
            toggle.Activated += async (_, _) =>
            {
                var requested = toggle.State == 1;
                if (!ViewModel.IsPageReady || item.IsBusy || requested == item.IsVisible) return;
                item.IsBusy = true;
                try { item.IsVisible = await ViewModel.SetIntelligenceIndicatorVisibilityAsync(item.Identifier, requested); }
                catch (Exception exception) { ReportError(exception); }
                finally { item.IsBusy = false; toggle.State = item.IsVisible ? 1 : 0; }
            };
            var card = new WinoSettingsCard(item.DisplayName, null, WinoIconGlyph.None, toggle) { IsNested = true };
            if (_indicatorRows.ArrangedSubviews.Length > 0)
            {
                var separator = new WinoSeparator { Fill = WinoSettingsStyle.CardStroke };
                _indicatorRows.AddArrangedSubview(separator);
                separator.WidthAnchor.ConstraintEqualTo(_indicatorRows.WidthAnchor).Active = true;
            }
            card.TranslatesAutoresizingMaskIntoConstraints = false;
            _indicatorRows.AddArrangedSubview(card);
            card.WidthAnchor.ConstraintEqualTo(_indicatorRows.WidthAnchor).Active = true;
        }
    }
}
