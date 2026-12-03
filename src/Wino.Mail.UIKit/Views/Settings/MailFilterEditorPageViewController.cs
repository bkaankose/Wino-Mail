using System.Windows.Input;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// A mail filter (Windows MailFilterEditorPage, shared MailFilterEditorPageViewModel): the name, where the filter runs and
/// the source folder, then If (the match mode and one row per condition) and Then (one row per action), then the Enabled
/// and Stop other filters switches. A condition or action opens its own page with its field, operator, value or folder.
/// Save is the navigation bar's trailing button.
/// </summary>
public sealed partial class MailFilterEditorPageViewController(MailFilterEditorPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<MailFilterEditorPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private readonly WinoSettingsGroup _ifGroup = new(Translator.Mobile_FilterEdit_IfHeader);
    private readonly WinoSettingsGroup _thenGroup = new(Translator.Mobile_FilterEdit_ThenHeader, Translator.Mobile_FilterEdit_ThenFooter);
    private readonly WinoSettingsRow _addConditionRow = ActionRowFor(Translator.MailFilterEditor_AddCondition, () => viewModel.AddCondition());
    private readonly WinoSettingsRow _addActionRow = ActionRowFor(Translator.MailFilterEditor_AddAction, () => viewModel.AddAction());
    private UIView? _matchRow;
    private BindingScope? _conditionScope;
    private BindingScope? _actionScope;
    private bool _conditionsQueued;
    private bool _actionsQueued;
    private string? _title;

    public string? PageTitle => _title;
    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var save = TextBarButton(Translator.Buttons_Save, () => Run(vm.SaveAsync()));
        Bind.Bind(vm, nameof(vm.IsSaving), s => s.IsSaving, saving => save.Enabled = !saving);

        var name = Bind.TextRow(vm, Translator.ActionCard_Name, nameof(vm.FilterName), s => s.FilterName, (s, v) => s.FilterName = v, Translator.MailFilterEditor_NamePlaceholder);
        var runsOn = Bind.ChoiceRow<MailFilterEditorPageViewModel, MailFilterManagementOption>(vm, Translator.Mobile_FilterEdit_RunsOn,
            s => s.ManagementTypes.ToList(), option => option.DisplayName,
            nameof(vm.SelectedManagementType), s => s.SelectedManagementType, (s, v) => s.SelectManagementType(v.Value),
            itemsProperty: nameof(vm.ManagementTypes));
        Bind.Enabled(runsOn, vm, nameof(vm.CanChangeManagementType), s => s.CanChangeManagementType);
        Bind.Visible(runsOn, vm, nameof(vm.IsProviderAvailable), s => s.IsProviderAvailable);
        var arrivesIn = Bind.ChoiceRow<MailFilterEditorPageViewModel, MailFilterFolderOption>(vm, Translator.Mobile_FilterEdit_ArrivesIn,
            s => s.Folders.ToList(), folder => folder.DisplayName,
            nameof(vm.SelectedSourceFolder), s => s.SelectedSourceFolder, (s, v) => s.SelectedSourceFolder = v,
            itemsProperty: nameof(vm.Folders));
        Bind.Visible(arrivesIn, vm, nameof(vm.IsWinoManaged), s => s.IsWinoManaged);
        AddGroup(null, name, runsOn, arrivesIn);

        _matchRow = Bind.SegmentedRow(vm, Translator.MailFilterEditor_Match, new string[] { Translator.MailFilterEditor_MatchAll, Translator.MailFilterEditor_MatchAny },
            nameof(vm.SelectedMatchModeIndex), s => s.SelectedMatchModeIndex, (s, v) => s.SelectedMatchModeIndex = v);
        Add(_ifGroup);
        Bind.Collection(vm.Conditions, QueueConditionsRebuild);

        Add(_thenGroup);
        Bind.Collection(vm.Actions, QueueActionsRebuild);
        Bind.Enabled(_addActionRow, vm, nameof(vm.CanAddAction), s => s.CanAddAction);

        var enabled = Bind.SwitchRow(vm, Translator.MailFilters_Enabled, nameof(vm.IsEnabled), s => s.IsEnabled, (s, v) => s.IsEnabled = v);
        var stop = Bind.SwitchRow(vm, Translator.Mobile_FilterEdit_StopOthers, nameof(vm.StopProcessing), s => s.StopProcessing, (s, v) => s.StopProcessing = v);
        AddGroup(null, enabled, stop);

        Bind.Bind(vm, nameof(vm.Account), s => s.Account, _ => PageTitleChanged?.Invoke(this, EventArgs.Empty));
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        await base.InitializeAsync(mode, parameter);
        await ViewModel.LoadAsync(parameter);
        // Same titles as the Windows breadcrumb: Create, Duplicate, or the filter's name when editing.
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            _title = parameter switch
            {
                MailFilterEditorNavigationParameter { FilterId: not null } when !string.IsNullOrWhiteSpace(ViewModel.FilterName) => ViewModel.FilterName,
                MailFilterEditorNavigationParameter { DuplicateFilterId: not null } => Translator.MailFilterEditor_DuplicateTitle,
                _ => Translator.MailFilterEditor_CreateTitle
            };
            PageTitleChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    private void QueueConditionsRebuild()
    {
        if (_conditionsQueued) return;
        _conditionsQueued = true;
        BeginInvokeOnMainThread(() =>
        {
            _conditionsQueued = false;
            if (!Bindings.IsDisposed) RebuildConditions();
        });
    }

    private void QueueActionsRebuild()
    {
        if (_actionsQueued) return;
        _actionsQueued = true;
        BeginInvokeOnMainThread(() =>
        {
            _actionsQueued = false;
            if (!Bindings.IsDisposed) RebuildActions();
        });
    }

    private void RebuildConditions()
    {
        _conditionScope?.Dispose();
        _conditionScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_conditionScope);
        var items = ViewModel.Conditions.ToList();
        _ifGroup.Clear();
        if (_matchRow is not null) _ifGroup.Add(_matchRow);
        foreach (var item in items) _ifGroup.Add(ConditionRow(rows, item, items.Count > 1));
        _ifGroup.Add(_addConditionRow);
    }

    private void RebuildActions()
    {
        _actionScope?.Dispose();
        _actionScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_actionScope);
        var items = ViewModel.Actions.ToList();
        _thenGroup.Clear();
        foreach (var item in items) _thenGroup.Add(ActionItemRow(rows, item, items.Count > 1));
        _thenGroup.Add(_addActionRow);
    }

    /// <summary>One condition: "Field operator" with its value, opening the condition's page.</summary>
    private WinoSettingsRow ConditionRow(SettingsBinder rows, MailFilterConditionEditorItem item, bool canRemove)
    {
        var row = NavigationRow(ConditionTitle(item), () => PushPage(ConditionTitle(item), () => ConditionPage(item, canRemove)), ConditionValue(item));
        rows.Bind(item, nameof(item.SelectedField), s => s.SelectedField, _ => Refresh());
        rows.Bind(item, nameof(item.SelectedOperator), s => s.SelectedOperator, _ => Refresh());
        rows.Bind(item, nameof(item.Value), s => s.Value, _ => Refresh());
        rows.Bind(item, nameof(item.SelectedChoice), s => s.SelectedChoice, _ => Refresh());
        void Refresh()
        {
            row.Title = ConditionTitle(item);
            row.Value = ConditionValue(item);
        }
        return row;
    }

    private static string ConditionTitle(MailFilterConditionEditorItem item)
        => string.Join(" ", new[] { item.SelectedField?.DisplayName, item.SelectedOperator?.DisplayName }.Where(text => !string.IsNullOrWhiteSpace(text)));

    private static string? ConditionValue(MailFilterConditionEditorItem item)
    {
        var value = item.IsChoiceField ? item.SelectedChoice?.DisplayName : item.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private void ConditionPage(MailFilterConditionEditorItem item, bool canRemove)
    {
        var field = Bind.ChoiceRow<MailFilterConditionEditorItem, MailFilterConditionFieldOption>(item, Translator.Mobile_FilterEdit_Field,
            s => s.FieldOptions, option => option.DisplayName,
            nameof(item.SelectedField), s => s.SelectedField, (s, v) => s.SelectedField = v, itemsProperty: nameof(item.FieldOptions));
        var op = Bind.ChoiceRow<MailFilterConditionEditorItem, MailFilterConditionOperatorOption>(item, Translator.Mobile_FilterEdit_Operator,
            s => s.AvailableOperators, option => option.DisplayName,
            nameof(item.SelectedOperator), s => s.SelectedOperator, (s, v) => s.SelectedOperator = v, itemsProperty: nameof(item.AvailableOperators));
        var text = Bind.TextRow(item, Translator.Mobile_FilterEdit_Value, nameof(item.Value), s => s.Value, (s, v) => s.Value = v, null);
        Bind.Visible(text, item, nameof(item.IsTextField), s => s.IsTextField);
        var choice = Bind.ChoiceRow<MailFilterConditionEditorItem, MailFilterValueChoiceOption>(item, Translator.Mobile_FilterEdit_Value,
            s => s.ChoiceOptions, option => option.DisplayName,
            nameof(item.SelectedChoice), s => s.SelectedChoice, (s, v) => s.SelectedChoice = v, itemsProperty: nameof(item.ChoiceOptions));
        Bind.Visible(choice, item, nameof(item.IsChoiceField), s => s.IsChoiceField);
        var remove = ActionRowFor(Translator.MailFilterEditor_Remove, () =>
        {
            ViewModel.RemoveCondition(item);
            NavigationController?.PopViewController(true);
        }, destructive: true);
        remove.Hidden = !canRemove;
        AddSection(null, null, field, op, text, choice, remove);
    }

    private WinoSettingsRow ActionItemRow(SettingsBinder rows, MailFilterActionEditorItem item, bool canRemove)
    {
        var row = NavigationRow(item.SelectedAction?.DisplayName ?? string.Empty, () => PushPage(item.SelectedAction?.DisplayName ?? string.Empty, () => ActionPage(item, canRemove)), ActionValue(item));
        rows.Bind(item, nameof(item.SelectedAction), s => s.SelectedAction, _ => Refresh());
        rows.Bind(item, nameof(item.SelectedTargetFolder), s => s.SelectedTargetFolder, _ => Refresh());
        rows.Bind(item, nameof(item.SelectedTargetCategory), s => s.SelectedTargetCategory, _ => Refresh());
        void Refresh()
        {
            row.Title = item.SelectedAction?.DisplayName ?? string.Empty;
            row.Value = ActionValue(item);
        }
        return row;
    }

    private static string? ActionValue(MailFilterActionEditorItem item)
        => item.SelectedAction?.Value switch
        {
            MailFilterActionType.Move => item.SelectedTargetFolder?.DisplayName,
            MailFilterActionType.AssignCategory => item.SelectedTargetCategory?.DisplayName,
            _ => null
        };

    private void ActionPage(MailFilterActionEditorItem item, bool canRemove)
    {
        var action = Bind.ChoiceRow<MailFilterActionEditorItem, MailFilterActionOption>(item, Translator.KeyboardShortcuts_Action,
            s => s.ActionOptions, option => option.DisplayName,
            nameof(item.SelectedAction), s => s.SelectedAction, (s, v) => s.SelectedAction = v, itemsProperty: nameof(item.ActionOptions));
        var folder = Bind.ChoiceRow<MailFilterActionEditorItem, MailFilterFolderOption>(item, Translator.AccountGroupIcon_Folder,
            s => s.FolderOptions.ToList(), option => option.DisplayName,
            nameof(item.SelectedTargetFolder), s => s.SelectedTargetFolder, (s, v) => s.SelectedTargetFolder = v, itemsProperty: nameof(item.FolderOptions));
        Bind.Visible(folder, item, nameof(item.NeedsTargetFolder), s => s.NeedsTargetFolder);
        var category = Bind.ChoiceRow<MailFilterActionEditorItem, MailFilterCategoryOption>(item, Translator.MailFilterEditor_TargetCategory,
            s => s.CategoryOptions, option => option.DisplayName,
            nameof(item.SelectedTargetCategory), s => s.SelectedTargetCategory, (s, v) => s.SelectedTargetCategory = v);
        Bind.Visible(category, item, nameof(item.NeedsTargetCategory), s => s.NeedsTargetCategory);
        var remove = ActionRowFor(Translator.MailFilterEditor_Remove, () =>
        {
            ViewModel.RemoveAction(item);
            NavigationController?.PopViewController(true);
        }, destructive: true);
        remove.Hidden = !canRemove;
        AddSection(null, null, action, folder, category, remove);
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }
}
