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
/// A virtual folder (Windows VirtualFolderEditorPage, shared VirtualFolderEditorPageViewModel): Start from (preset tiles in
/// three columns, two on a narrow iPhone; new folders only), the name, Icon and colors, Accounts (multi-select tiles: "All
/// accounts", then one per account with its picture, name and address), Sources (which folders, the one-line
/// Junk/Deleted/Drafts switch), Conditions
/// (Match and one row per condition, each opening its own page like the mail filter editor), the summary sentence and
/// Delete. "Which folders match" opens the folders a "Folders named" rule finds now, with the matching rule. Save is the
/// navigation bar's trailing button.
/// </summary>
public sealed class VirtualFolderEditorPageViewController(VirtualFolderEditorPageViewModel viewModel, IPictureStorageService pictures,
    IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<VirtualFolderEditorPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private readonly WinoSettingsGroup _accountsGroup = new(Translator.VirtualFolderEditor_Accounts);
    private readonly VirtualFolderTileGrid _accountTiles = new(minimumTileWidth: 220, maximumColumns: 4);
    private readonly List<(VirtualFolderAccountOption? Option, VirtualFolderTile Tile)> _accountChoices = [];
    // Set while the page writes the account choice to the ViewModel, so the change notifications it causes do not re-apply a half-made choice.
    private bool _isApplyingAccountSelection;
    private readonly WinoSettingsGroup _pickedGroup = new(Translator.VirtualFolderEditor_ChooseFolders);
    private readonly WinoSettingsGroup _conditionsGroup = new(Translator.VirtualFolderEditor_Conditions);
    private UIView? _matchRow;
    private WinoSettingsRow? _addConditionRow;
    private BindingScope? _accountScope;
    private BindingScope? _conditionScope;
    private bool _accountsQueued;
    private bool _pickedQueued;
    private bool _conditionsQueued;
    private string? _title;

    public string? PageTitle => _title ?? Translator.VirtualFolderEditor_NewTitle;
    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var save = TextBarButton(Translator.Buttons_Save, () => Run(vm.SaveAsync()));
        Bind.Bind(vm, nameof(vm.CanSave), s => s.CanSave, canSave => save.Enabled = canSave);

        // Start from: the presets fill the form; only a new folder offers them.
        var presetTiles = new VirtualFolderTileGrid(minimumTileWidth: 150, maximumColumns: 3);
        presetTiles.SetTiles(vm.Presets.Select(PresetTile));
        WinoAccessibility.Label(presetTiles, Translator.VirtualFolderEditor_StartFrom);
        var presets = AddSection(Translator.VirtualFolderEditor_StartFrom, null, presetTiles);
        Bind.Visible(presets, vm, nameof(vm.IsNew), s => s.IsNew);

        var name = Bind.TextRow(vm, Translator.VirtualFolderEditor_FolderName, nameof(vm.Name), s => s.Name, (s, v) => s.Name = v,
            Translator.VirtualFolderEditor_FolderNamePlaceholder);
        // The title stays on one line; a long placeholder gives way and truncates.
        name.Trailing?.SetContentCompressionResistancePriority(250, UILayoutConstraintAxis.Horizontal);
        AddSection(null, null, name);

        // Icon and colors: the folder's glyph on its colors, the status as the value, the sheet on a tap.
        var glyph = new WinoIconView(vm.Glyph, 18) { Colorful = false };
        WinoLayout.Size(glyph, 22, 22);
        var appearance = new WinoSettingsRow(Translator.VirtualFolderEditor_IconAndColors, glyph) { Accessory = WinoSettingsAccessory.Chevron, Activates = true };
        appearance.Activated += (_, _) => Run(vm.ChooseIconAndColorsAsync());
        void ApplyAppearance()
        {
            glyph.Icon = vm.Glyph;
            glyph.Tint = WinoStyle.FromHexString(vm.TextColorHex) ?? WinoStyle.PrimaryText;
            appearance.Value = vm.AppearanceStatusText;
        }
        Bind.Bind(vm, nameof(vm.Glyph), s => s.Glyph, _ => ApplyAppearance());
        Bind.Bind(vm, nameof(vm.AppearanceStatusText), s => s.AppearanceStatusText, _ => ApplyAppearance());
        Bind.Bind(vm, nameof(vm.TextColorHex), s => s.TextColorHex, _ => ApplyAppearance());
        AddSection(null, null, appearance);

        // Sources: the accounts searched.
        _accountsGroup.Footer = Translator.VirtualFolderEditor_SourcesDescription;
        _accountsGroup.Add(_accountTiles);
        WinoAccessibility.Label(_accountTiles, Translator.VirtualFolderEditor_Accounts);
        Add(_accountsGroup);
        Bind.Bind(vm, nameof(vm.IsAllAccounts), s => s.IsAllAccounts, _ => ApplyAccountSelection());
        Bind.Collection(vm.Accounts, QueueAccountsRebuild);

        // Sources: which folders of those accounts.
        var kinds = Bind.ChoiceRow<VirtualFolderEditorPageViewModel, VirtualFolderSourceKindOption>(vm, Translator.VirtualFolderEditor_Folders,
            s => s.SourceKindOptions, option => option.DisplayName,
            nameof(vm.SelectedSourceKind), s => s.SelectedSourceKind, (s, v) => s.SelectedSourceKind = v);
        var match = Bind.TextRow(vm, Translator.VirtualFolderEditor_FolderNameMatchPlaceholder, nameof(vm.FolderNameMatch), s => s.FolderNameMatch,
            (s, v) => s.FolderNameMatch = v, Translator.VirtualFolderEditor_FolderNameMatchPlaceholder);
        match.Trailing?.SetContentCompressionResistancePriority(250, UILayoutConstraintAxis.Horizontal);
        Bind.Visible(match, vm, nameof(vm.IsNamedFolders), s => s.IsNamedFolders);
        var subfolders = Bind.SwitchRow(vm, Translator.VirtualFolderEditor_IncludeSubfolders, nameof(vm.IncludeSubfolders), s => s.IncludeSubfolders, (s, v) => s.IncludeSubfolders = v);
        Bind.Visible(subfolders, vm, nameof(vm.IsNamedFolders), s => s.IsNamedFolders);
        var hint = NavigationRow(Translator.VirtualFolderEditor_NamedFoldersHintButton, () => Run(ShowMatchingFoldersAsync()));
        Bind.Visible(hint, vm, nameof(vm.IsNamedFolders), s => s.IsNamedFolders);
        var junk = Bind.SwitchRow(vm, Translator.VirtualFolderEditor_IncludeJunkDeletedDrafts, nameof(vm.IncludeJunkDeletedDrafts),
            s => s.IncludeJunkDeletedDrafts, (s, v) => s.IncludeJunkDeletedDrafts = v);
        var folders = AddSection(Translator.VirtualFolderEditor_Sources, null, kinds, match, subfolders, hint, junk);
        Bind.Bind(vm, nameof(vm.IsAllFoldersNoteVisible), s => s.IsAllFoldersNoteVisible,
            visible => folders.Footer = visible ? Translator.VirtualFolderEditor_AllFoldersNote : null);

        // Sources: the folders picked one by one.
        Add(_pickedGroup);
        Bind.Visible(_pickedGroup, vm, nameof(vm.IsPickedFolders), s => s.IsPickedFolders);
        Bind.Collection(vm.PickedFolders, QueuePickedRebuild);

        // Conditions.
        _matchRow = Bind.SegmentedRow(vm, Translator.VirtualFolderEditor_Match, new[] { Translator.MailFilterEditor_MatchAll, Translator.MailFilterEditor_MatchAny },
            nameof(vm.SelectedMatchModeIndex), s => s.SelectedMatchModeIndex, (s, v) => s.SelectedMatchModeIndex = v);
        _addConditionRow = ActionRowFor(Translator.VirtualFolderEditor_AddCondition, vm.AddCondition);
        Add(_conditionsGroup);
        Bind.Collection(vm.Conditions, QueueConditionsRebuild);
        Bind.Bind(vm, nameof(vm.HasNoConditions), s => s.HasNoConditions,
            none => _conditionsGroup.Footer = none ? Translator.VirtualFolderEditor_NoConditions : null);

        // The summary sentence.
        var summary = Bind.Label(vm, nameof(vm.SummaryText), s => s.SummaryText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        var summaryHost = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(summary, summaryHost, 0, WinoSettingsStyle.CardPadding, 0, WinoSettingsStyle.CardPadding);
        Add(summaryHost);

        var delete = AddSection(null, null, ActionRowFor(Translator.VirtualFolderEditor_Delete, () => Run(vm.DeleteAsync()), destructive: true));
        Bind.Visible(delete, vm, nameof(vm.IsExisting), s => s.IsExisting);

        // Same titles as the Windows breadcrumb: New virtual folder, or the folder's name when editing.
        void ApplyTitle()
        {
            var title = vm.IsEditing && !string.IsNullOrWhiteSpace(vm.Name) ? vm.Name : Translator.VirtualFolderEditor_NewTitle;
            if (title == _title) return;
            _title = title;
            PageTitleChanged?.Invoke(this, EventArgs.Empty);
        }
        Bind.Bind(vm, nameof(vm.IsEditing), s => s.IsEditing, _ => ApplyTitle());
        Bind.Bind(vm, nameof(vm.Name), s => s.Name, _ => ApplyTitle());

#if DEBUG
        RegisterDebugCommands();
#endif
    }

    /// <summary>A preset: its glyph, title and description (Windows preset GridView item).</summary>
    private VirtualFolderTile PresetTile(VirtualFolderPresetOption preset)
        => new(VirtualFolderTile.GlyphPicture(preset.Glyph), preset.Title, preset.Description, selectable: false,
            () => ViewModel.ApplyPreset(preset), stacked: true);

    private void QueueAccountsRebuild() => Queue(ref _accountsQueued, () => { _accountsQueued = false; RebuildAccounts(); });

    private void QueuePickedRebuild() => Queue(ref _pickedQueued, () => { _pickedQueued = false; RebuildPicked(); });

    private void QueueConditionsRebuild() => Queue(ref _conditionsQueued, () => { _conditionsQueued = false; RebuildConditions(); });

    private void Queue(ref bool queued, Action rebuild)
    {
        if (queued) return;
        queued = true;
        BeginInvokeOnMainThread(() =>
        {
            if (!Bindings.IsDisposed) rebuild();
        });
    }

    /// <summary>"All accounts", then one tile per account (Windows VirtualFolderAccountChoice).</summary>
    private void RebuildAccounts()
    {
        _accountScope?.Dispose();
        _accountScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_accountScope);
        _accountChoices.Clear();
        _accountChoices.Add((null, new VirtualFolderTile(VirtualFolderTile.AllAccountsPicture(), Translator.VirtualFolderEditor_AllAccounts, null,
            selectable: true, () => AccountTileTapped(null))));
        foreach (var option in ViewModel.Accounts.ToList())
        {
            var icon = MailAccountIconInfoFactory.Create(option.Account, pictures);
            var address = option.Address == option.Name ? null : option.Address;
            _accountChoices.Add((option, new VirtualFolderTile(VirtualFolderTile.AccountPicture(icon), option.Name, address,
                selectable: true, () => AccountTileTapped(option))));
            rows.Bind(option, nameof(option.IsChecked), s => s.IsChecked, _ => ApplyAccountSelection());
        }
        _accountTiles.SetTiles(_accountChoices.Select(choice => (UIView)choice.Tile));
        ApplyAccountSelection();
    }

    /// <summary>
    /// "All accounts" clears the single accounts; an account toggles itself and turns "All accounts" off (Windows
    /// VirtualFolderEditorPage.AccountsSelectionChanged).
    /// </summary>
    private void AccountTileTapped(VirtualFolderAccountOption? option)
    {
        if (_isApplyingAccountSelection) return;
        var vm = ViewModel;
        _isApplyingAccountSelection = true;
        try
        {
            if (option is null)
            {
                vm.IsAllAccounts = true;
                foreach (var account in vm.Accounts) account.IsChecked = false;
            }
            else
            {
                // Leaving "All accounts" starts from no account, then adds this one.
                bool check = vm.IsAllAccounts || !option.IsChecked;
                if (vm.IsAllAccounts)
                    foreach (var account in vm.Accounts) account.IsChecked = false;
                vm.IsAllAccounts = false;
                option.IsChecked = check;
            }
        }
        finally
        {
            _isApplyingAccountSelection = false;
        }
        ApplyAccountSelection();
    }

    /// <summary>Shows the ViewModel's account choice on the tiles: "All accounts" alone, or the checked accounts.</summary>
    private void ApplyAccountSelection()
    {
        if (_isApplyingAccountSelection) return;
        bool all = ViewModel.IsAllAccounts;
        foreach (var (option, tile) in _accountChoices)
            tile.IsSelected = option is null ? all : !all && option.IsChecked;
    }

    /// <summary>The picked folders (a swipe or long press removes one), then Choose folders.</summary>
    private void RebuildPicked()
    {
        var vm = ViewModel;
        _pickedGroup.Clear();
        foreach (var item in vm.PickedFolders.ToList())
        {
            var row = new WinoSettingsRow(item.FolderName) { Subtitle = item.AccountName };
            var remove = SettingsBinder.CreateButton(Translator.Buttons_Remove);
            WinoAccessibility.Label(remove, string.Format(Translator.VirtualFolderEditor_RemovePickedFolder, item.FolderName));
            remove.PrimaryActionTriggered += (_, _) => vm.RemovePickedFolder(item);
            row.Trailing = remove;
            _pickedGroup.Add(row);
        }
        if (vm.PickedFolders.Count == 0) _pickedGroup.Add(new WinoSettingsRow(Translator.VirtualFolderEditor_NoPickedFolders) { IsRowEnabled = false });
        _pickedGroup.Add(ActionRowFor(Translator.VirtualFolderEditor_ChooseFolders, () => Run(vm.PickFoldersAsync())));
    }

    private void RebuildConditions()
    {
        _conditionScope?.Dispose();
        _conditionScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_conditionScope);
        var items = ViewModel.Conditions.ToList();
        _conditionsGroup.Clear();
        if (_matchRow is not null && items.Count > 1) _conditionsGroup.Add(_matchRow);
        foreach (var item in items) _conditionsGroup.Add(ConditionRow(rows, item));
        if (_addConditionRow is not null) _conditionsGroup.Add(_addConditionRow);
    }

    /// <summary>One condition: "Field operator" with its value, opening the condition's page.</summary>
    private WinoSettingsRow ConditionRow(SettingsBinder rows, MailFilterConditionEditorItem item)
    {
        var row = NavigationRow(ConditionTitle(item), () => PushPage(ConditionTitle(item), () => ConditionPage(item)), ConditionValue(item));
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

    private void ConditionPage(MailFilterConditionEditorItem item)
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
        var remove = ActionRowFor(Translator.VirtualFolderEditor_RemoveCondition, () =>
        {
            ViewModel.RemoveCondition(item);
            NavigationController?.PopViewController(true);
        }, destructive: true);
        AddSection(null, null, field, op, text, choice);
        AddSection(null, null, remove);
    }

    /// <summary>The "?" hint of Folders named: the folders the rule finds now in the chosen accounts, and the matching rule.</summary>
    private async Task ShowMatchingFoldersAsync()
    {
        await ViewModel.LoadMatchingFoldersAsync();
        await Dispatcher.ExecuteOnUIThread(() => PushPage(Translator.VirtualFolderEditor_NamedFoldersHintButton, () =>
        {
            var found = ViewModel.MatchingFolders.ToList();
            if (found.Count == 0)
            {
                AddSection(null, Translator.VirtualFolderEditor_NamedFoldersRule, new WinoSettingsRow(Translator.VirtualFolderEditor_NamedFoldersNoneFound));
                return;
            }
            AddSection(Translator.VirtualFolderEditor_NamedFoldersFound, Translator.VirtualFolderEditor_NamedFoldersRule,
                found.Select(folder => (UIView)new WinoSettingsRow(folder.FolderName) { Value = folder.AccountName }).ToArray());
        }));
    }

#if DEBUG
    private void RegisterDebugCommands()
    {
        var vm = ViewModel;
        Task<string> OnUI(Func<string> action)
        {
            var result = string.Empty;
            return Dispatcher.ExecuteOnUIThread(() => result = action()).ContinueWith(_ => result);
        }
        UIKitDebugBridge.Register("vf-state", _ => OnUI(() =>
            $"new={vm.IsNew} name='{vm.Name}' icon={vm.SelectedIcon} text={vm.TextColorHex} bg={vm.BackgroundColorHex} all={vm.IsAllAccounts} " +
            $"accounts=[{string.Join(",", vm.Accounts.Where(a => a.IsChecked).Select(a => a.Name))}] kind={vm.SelectedSourceKind?.Value} named='{vm.FolderNameMatch}' " +
            $"conditions={vm.Conditions.Count} canSave={vm.CanSave} summary='{vm.SummaryText}'"));
        UIKitDebugBridge.Register("vf-preset", args => OnUI(() =>
        {
            var preset = vm.Presets.FirstOrDefault(p => p.Key.Equals(args.FirstOrDefault(), StringComparison.OrdinalIgnoreCase));
            if (preset is null) return "presets: " + string.Join(",", vm.Presets.Select(p => p.Key));
            vm.ApplyPreset(preset);
            return "applied " + preset.Key;
        }));
        UIKitDebugBridge.Register("vf-name", args => OnUI(() => { vm.Name = string.Join(' ', args); return "ok"; }));
        UIKitDebugBridge.Register("vf-kind", args => OnUI(() =>
        {
            var option = vm.SourceKindOptions.FirstOrDefault(o => o.Value.ToString().Equals(args.FirstOrDefault(), StringComparison.OrdinalIgnoreCase));
            if (option is null) return "no kind";
            vm.SelectedSourceKind = option;
            return "ok";
        }));
        UIKitDebugBridge.Register("vf-named", args => OnUI(() => { vm.FolderNameMatch = string.Join(' ', args); return "ok"; }));
        UIKitDebugBridge.Register("vf-allaccounts", args => OnUI(() => { vm.IsAllAccounts = args.FirstOrDefault() != "off"; return "ok"; }));
        UIKitDebugBridge.Register("vf-account", args => OnUI(() =>
        {
            var option = vm.Accounts.FirstOrDefault(a => a.Name.Equals(string.Join(' ', args), StringComparison.OrdinalIgnoreCase));
            if (option is null) return "no account";
            option.IsChecked = !option.IsChecked;
            return $"{option.Name}={option.IsChecked}";
        }));
        // "vf-tile N": a tap on account tile N (0 is All accounts); prints the selected tiles.
        UIKitDebugBridge.Register("vf-tile", args => OnUI(() =>
        {
            if (!int.TryParse(args.FirstOrDefault(), out var index) || index < 0 || index >= _accountChoices.Count) return "tiles: " + _accountChoices.Count;
            AccountTileTapped(_accountChoices[index].Option);
            return "selected=[" + string.Join(",", _accountChoices.Where(choice => choice.Tile.IsSelected).Select(choice => choice.Option?.Name ?? "All")) + $"] all={vm.IsAllAccounts}";
        }));
        UIKitDebugBridge.Register("vf-appearance", args => OnUI(() => { Run(vm.ChooseIconAndColorsAsync()); return "opened"; }));
        UIKitDebugBridge.Register("vf-matching", _ => OnUI(() => { Run(ShowMatchingFoldersAsync()); return "opened"; }));
        UIKitDebugBridge.Register("vf-save", _ => OnUI(() => { Run(vm.SaveAsync()); return "saving"; }));
        UIKitDebugBridge.Register("vf-delete", _ => OnUI(() => { Run(vm.DeleteAsync()); return "deleting"; }));
    }
#endif

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }
}
