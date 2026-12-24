using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;

namespace Wino.Mail.Linux.Views.Settings.Intelligence;

/// <summary>
/// One mail account set up for Wino Intelligence (Windows WinoIntelligenceManagementPage over
/// <see cref="IntelligenceAccountPageViewModel"/>): the live status line, Change folders, "Labels in the mail list" with a
/// switch per label, and deleting the account's Intelligence data. The page title follows the account address.
/// </summary>
internal sealed class IntelligenceAccountPage(IntelligenceAccountPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<IntelligenceAccountPageViewModel>(viewModel, services), ISettingsPageTitleSource
{
    private Adw.ExpanderRow? _indicators;
    private readonly List<Gtk.Widget> _indicatorRows = [];
    private GtkBinder<IntelligenceAccountPageViewModel>? _indicatorBinder;

    public string? PageTitle => string.IsNullOrWhiteSpace(ViewModel.AccountAddress) ? Translator.SemanticIndex_Title : ViewModel.AccountAddress;

    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        Bind.Bind(nameof(vm.AccountAddress), static s => s.AccountAddress, _ => PageTitleChanged?.Invoke(this, EventArgs.Empty));

        var top = Page.AddGroup();
        top.HidesWhenEmpty = false;
        var status = IntelligenceViews.Text(string.Empty, "heading", "dim-label");
        WinoA11y.Label(status, vm.StatusText);
        Bind.Bind(nameof(vm.StatusText), static s => s.StatusText, text =>
        {
            status.SetText(text);
            WinoA11y.Label(status, text);
        });
        top.Root.Add(status);

        var change = WinoA11y.Rename(Settings.Button(Translator.IntelligenceSetup_ChangeFoldersButton, vm.ChangeFoldersCommand), Translator.IntelligenceSetup_ChangeFoldersTitle);
        change.SetValign(Gtk.Align.Center);
        var changeRow = WinoSettingsRows.Action(Translator.IntelligenceSetup_ChangeFoldersTitle, Translator.IntelligenceSetup_ChangeFoldersDescription, WinoIconGlyph.Folder);
        WinoSettingsRows.Suffix(changeRow, change);
        AddGroup(null, changeRow);

        var labels = Page.AddGroup(Translator.SemanticIndex_CoverageFeaturesGroupTitle);
        labels.HidesWhenEmpty = false;
        var indicators = _indicators = WinoSettingsRows.Expander(Translator.SemanticIndex_IntelligenceIndicatorsTitle,
            Translator.SemanticIndex_IntelligenceIndicatorsDescription, WinoIconGlyph.NoteEdit);
        Bind.Bind(nameof(vm.IsPageReady), static s => s.IsPageReady, indicators.SetSensitive);
        labels.Add(indicators);

        var delete = WinoA11y.Rename(Settings.Button(Translator.Buttons_Delete, vm.DeleteDataCommand, destructive: true), Translator.IntelligenceSetup_DeleteDataTitle);
        delete.SetValign(Gtk.Align.Center);
        var dataRow = WinoSettingsRows.Action(Translator.IntelligenceSetup_DataTitle, Translator.IntelligenceSetup_DataDescription, WinoIconGlyph.LockClosed);
        WinoSettingsRows.Suffix(dataRow, delete);
        AddGroup(Translator.IntelligenceSetup_DataGroupTitle, dataRow);

        Bind.BindCollection(vm.IntelligenceIndicatorSettings, RebuildIndicators);
#if DEBUG
        Current = this;
#endif
    }

    protected override Task DeactivateAsync()
    {
#if DEBUG
        if (ReferenceEquals(Current, this)) Current = null;
#endif
        return base.DeactivateAsync();
    }

    private void RebuildIndicators()
    {
        if (_indicators is not { } expander) return;
        _indicatorBinder?.Scope.Dispose();
        var binder = _indicatorBinder = Bind.Child();
        foreach (var row in _indicatorRows) expander.Remove(row);
        _indicatorRows.Clear();
        foreach (var item in ViewModel.IntelligenceIndicatorSettings.ToList())
        {
            var row = WinoSettingsRows.Action(item.DisplayName);
            if (!string.IsNullOrEmpty(item.Glyph))
            {
                var glyph = WinoIcons.Label(item.Glyph, 16);
                glyph.SetValign(Gtk.Align.Center);
                row.AddPrefix(glyph);
            }
            var toggle = Gtk.Switch.New();
            toggle.SetValign(Gtk.Align.Center);
            WinoA11y.Label(toggle, item.DisplayName);
            var applying = false;
            binder.For(item).BindAny(static i => (i.IsVisible, i.IsBusy), state =>
            {
                applying = true;
                try { toggle.SetActive(state.IsVisible); }
                finally { applying = false; }
                toggle.SetSensitive(!state.IsBusy);
            });
            binder.Scope.Own(GtkSignals.OnNotify(toggle, "active", () =>
            {
                if (applying || !ViewModel.IsPageReady || item.IsBusy || toggle.GetActive() == item.IsVisible) return;
                Observe(ToggleIndicatorAsync(item, toggle.GetActive()));
            }));
            WinoSettingsRows.Suffix(row, toggle);
            row.SetActivatableWidget(toggle);
            expander.AddRow(row);
            _indicatorRows.Add(row);
        }
    }

    private async Task ToggleIndicatorAsync(IntelligenceIndicatorSettingsItem item, bool visible)
    {
        item.IsBusy = true;
        try { item.IsVisible = await ViewModel.SetIntelligenceIndicatorVisibilityAsync(item.Identifier, visible); }
        catch (Exception exception) { ReportError(exception); }
        finally { item.IsBusy = false; }
    }

#if DEBUG
    internal static IntelligenceAccountPage? Current { get; private set; }

    internal void DebugExpandAll() => _indicators?.SetExpanded(true);

    internal string Describe()
    {
        var vm = ViewModel;
        return $"address='{vm.AccountAddress}' ready={vm.IsPageReady} setUp={vm.IsSetUp} busy={vm.IsBusy} status='{vm.StatusText}' "
            + $"indicators={vm.IntelligenceIndicatorSettings.Count} indicatorRows={_indicatorRows.Count}";
    }
#endif
}
