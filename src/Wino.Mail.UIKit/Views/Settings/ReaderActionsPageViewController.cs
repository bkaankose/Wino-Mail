using System.Collections.Specialized;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Reader actions (Windows ReaderActionsPage, Mac ReaderActionsPageViewController): the order and visibility of the
/// actions above an open message and the action labels switch. Rows reorder with their handles; changes stay in the
/// ViewModel's working copy until Apply.
/// </summary>
public sealed class ReaderActionsPageViewController(ReaderActionsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<ReaderActionsPageViewModel>(viewModel, dispatcher, logger)
{
    private const double RowHeight = 48;
    private const double RowSpacing = 6;
    private const string ActionsKey = "actions";

    private readonly SettingsDragGroup _group = new();
    private BindingScope _rowScope = new();

    protected override void BuildPage()
    {
        var vm = ViewModel;

        BarButton(WinoIconGlyph.Save, Translator.Buttons_Save, vm.ApplyCommand);

        AddSection(null, null, Bind.SwitchRow(vm, Translator.SettingsMailRendering_ActionLabels_Title, nameof(vm.ShowActionLabels),
            s => s.ShowActionLabels, (s, v) => s.ShowActionLabels = v));

        _group.Dropped = (_, from, _, target) =>
        {
            if (from == target || from < 0 || from >= vm.Items.Count || target < 0 || target >= vm.Items.Count) return;
            vm.Items.Move(from, target);
        };
        var list = new SettingsDragList<ReaderCommandLayoutItemViewModel>(ActionsKey, vm.Items, _group, (item, _) => ActionRow(item), RowHeight, RowSpacing);
        NotifyCollectionChangedEventHandler changed = (_, _) => _ = Dispatcher.ExecuteOnUIThread(() => ReloadRows(list));
        vm.Items.CollectionChanged += changed;
        Bindings.Own(new ActionDisposable(() => { vm.Items.CollectionChanged -= changed; _rowScope.Dispose(); }));
        ReloadRows(list);

        var arrange = new WinoSettingsGroup(null, Translator.Mobile_ReaderActions_Footer);
        arrange.Add(list);
        Add(arrange);

        AddSection(null, null, CommandRow(Translator.ReaderActions_ResetToDefault, vm.ResetToDefaultCommand));
    }

    /// <summary>Rows bind to their items; a changed collection rebuilds them under a fresh scope.</summary>
    private void ReloadRows(SettingsDragList<ReaderCommandLayoutItemViewModel> list)
    {
        _rowScope.Dispose();
        _rowScope = new BindingScope();
        list.Reload();
    }

    /// <summary>One action in the toolbar: its title and the "show in the bar" switch; dimmed while it is off.</summary>
    private WinoSettingsRow ActionRow(ReaderCommandLayoutItemViewModel item)
    {
        var rows = Bind.Child(_rowScope);
        var toggle = rows.Switch(item, nameof(item.IsVisible), s => s.IsVisible, (s, v) => s.IsVisible = v, item.VisibilityAutomationName);
        var row = new WinoSettingsRow(item.Title) { Trailing = toggle };
        rows.Bind(item, nameof(item.IsVisible), s => s.IsVisible, visible => row.Alpha = visible ? 1 : 0.55f);
        return row;
    }
}
