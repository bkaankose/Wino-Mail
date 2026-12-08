using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

// The Sources and Conditions cards. Accounts, picked folders and conditions are rows rebuilt once per main-loop turn
// when their collections change, like the mail filter editor's WHEN block.
internal sealed partial class VirtualFolderEditorPage
{
    private WinoSettingsGroup? _sources;
    private WinoSettingsGroup? _conditions;
    private Adw.PreferencesRow? _accountsAnchor;
    private Adw.PreferencesRow? _pickedAnchor;
    private Adw.ButtonRow? _addCondition;
    private Adw.PreferencesRow? _noConditions;
    private SettingsBinder? _accountRows;
    private SettingsBinder? _pickedRows;
    private SettingsBinder? _conditionRows;
    private readonly List<Gtk.Widget> _accountWidgets = [];
    private readonly List<Gtk.Widget> _pickedWidgets = [];
    private readonly List<Gtk.Widget> _conditionWidgets = [];
    private readonly List<(Gtk.DropDown Field, Gtk.Entry Value, Gtk.DropDown Choice)> _conditionControls = [];
    private Gtk.Label? _hintText;
    private bool _focusNewCondition;

    private void BuildSources()
    {
        var vm = ViewModel;
        var sources = _sources = Page.AddGroup(Translator.VirtualFolderEditor_Sources, Translator.VirtualFolderEditor_SourcesDescription);
        sources.HidesWhenEmpty = false;

        var all = Settings.Switch(vm, Translator.VirtualFolderEditor_AllAccounts, null, WinoIconGlyph.PersonAccounts,
            nameof(vm.IsAllAccounts), static s => s.IsAllAccounts, static (s, v) => s.IsAllAccounts = v);
        sources.Add(all);
        _accountsAnchor = all;

        var folders = Settings.Choice<VirtualFolderEditorPageViewModel, VirtualFolderSourceKindOption>(vm, Translator.VirtualFolderEditor_Folders, null, WinoIconGlyph.Folder,
            static s => s.SourceKindOptions, static option => option.DisplayName,
            nameof(vm.SelectedSourceKind), static s => s.SelectedSourceKind, static (s, v) => s.SelectedSourceKind = v);
        sources.Add(folders);

        // The row and its entry are named "Folders named", so the entry is not a second "Folder name" next to the name field.
        var namedTitle = Translator.VirtualFolderEditor_SourceNamedFolders.TrimEnd('…', '.', ' ');
        var named = WinoSettingsRows.Action(namedTitle, null, WinoIconGlyph.Find);
        var namedEntry = WinoSettingsRows.Suffix(named, Settings.TextSuffix(vm, namedTitle, Translator.VirtualFolderEditor_FolderNameMatchPlaceholder,
            nameof(vm.FolderNameMatch), static s => s.FolderNameMatch, static (s, v) => s.FolderNameMatch = v, 18));
        namedEntry.SetHexpand(true);
        WinoSettingsRows.Suffix(named, BuildHintButton());
        Settings.Visible(named, vm, nameof(vm.IsNamedFolders), static s => s.IsNamedFolders);
        sources.Add(named);

        var subfolders = Settings.Switch(vm, Translator.VirtualFolderEditor_IncludeSubfolders, null, WinoIconGlyph.TextBulletListTree,
            nameof(vm.IncludeSubfolders), static s => s.IncludeSubfolders, static (s, v) => s.IncludeSubfolders = v);
        Settings.Visible(subfolders, vm, nameof(vm.IsNamedFolders), static s => s.IsNamedFolders);
        sources.Add(subfolders);

        // A button, not a button row: assistive technology can press a button, while a list row only activates by key.
        var choose = WinoSettingsRows.Action(Translator.VirtualFolderEditor_SourcePickedFolders.TrimEnd('…', '.', ' '), null, WinoIconGlyph.Folder);
        var chooseButton = WinoSettingsRows.Suffix(choose, Settings.Button(Translator.VirtualFolderEditor_ChooseFolders, () => Observe(ViewModel.PickFoldersAsync())));
        chooseButton.SetValign(Gtk.Align.Center);
        WinoA11y.Rename(chooseButton, Translator.VirtualFolderEditor_ChooseFolders);
        Settings.Visible(choose, vm, nameof(vm.IsPickedFolders), static s => s.IsPickedFolders);
        sources.Add(choose);
        var none = WinoSettingsRows.Custom(Caption(Translator.VirtualFolderEditor_NoPickedFolders), Translator.VirtualFolderEditor_NoPickedFolders);
        Settings.Bind(vm, nameof(vm.IsPickedFolders), static s => s.IsPickedFolders, _ => none.SetVisible(ViewModel.IsPickedFolders && ViewModel.HasNoPickedFolders));
        Settings.Bind(vm, nameof(vm.HasNoPickedFolders), static s => s.HasNoPickedFolders, _ => none.SetVisible(ViewModel.IsPickedFolders && ViewModel.HasNoPickedFolders));
        sources.Add(none);
        _pickedAnchor = none;

        var note = WinoSettingsRows.Custom(Caption(Translator.VirtualFolderEditor_AllFoldersNote), Translator.VirtualFolderEditor_AllFoldersNote);
        Settings.Visible(note, vm, nameof(vm.IsAllFoldersNoteVisible), static s => s.IsAllFoldersNoteVisible);
        sources.Add(note);

        sources.Add(Settings.Switch(vm, Translator.VirtualFolderEditor_IncludeJunkDeletedDrafts, null, WinoIconGlyph.SpecialFolderJunk,
            nameof(vm.IncludeJunkDeletedDrafts), static s => s.IncludeJunkDeletedDrafts, static (s, v) => s.IncludeJunkDeletedDrafts = v));

        Settings.Collection(vm.Accounts, RebuildAccounts);
        Settings.Collection(vm.PickedFolders, RebuildPicked);
        Settings.Bind(vm, nameof(vm.IsPickedFolders), static s => s.IsPickedFolders, _ => RebuildPicked());
    }

    /// <summary>The "?" beside "Folders named": which folders match now, and the matching rule.</summary>
    private Gtk.MenuButton BuildHintButton()
    {
        var hint = _hintText = Gtk.Label.New(Translator.VirtualFolderEditor_NamedFoldersRule);
        hint.SetWrap(true);
        hint.SetMaxWidthChars(40);
        hint.SetXalign(0);
        hint.SetMarginTop(8);
        hint.SetMarginBottom(8);
        hint.SetMarginStart(8);
        hint.SetMarginEnd(8);
        var popover = Gtk.Popover.New();
        popover.SetChild(hint);
        var button = Gtk.MenuButton.New();
        button.SetChild(WinoIcons.Label(WinoIconGlyph.QuestionCircle, 16));
        button.AddCssClass("flat");
        button.AddCssClass("circular");
        button.SetValign(Gtk.Align.Center);
        button.SetPopover(popover);
        button.SetTooltipText(Translator.VirtualFolderEditor_NamedFoldersHintButton);
        WinoA11y.Label(button, Translator.VirtualFolderEditor_NamedFoldersHintButton);
        Settings.Own(GtkSignals.OnNotify(button, "active", () =>
        {
            if (button.GetActive()) Observe(ShowMatchingFoldersAsync());
        }));
        return button;
    }

    private async Task ShowMatchingFoldersAsync()
    {
        await ViewModel.LoadMatchingFoldersAsync();
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (IsReleased || _hintText is null) return;
            var found = ViewModel.HasMatchingFolders
                ? Translator.VirtualFolderEditor_NamedFoldersFound + "\n" + string.Join("\n", ViewModel.MatchingFolders.Select(static folder => "• " + folder))
                : string.IsNullOrWhiteSpace(ViewModel.FolderNameMatch) ? string.Empty : Translator.VirtualFolderEditor_NamedFoldersNoneFound;
            _hintText.SetText(found.Length > 0 ? found + "\n\n" + Translator.VirtualFolderEditor_NamedFoldersRule : Translator.VirtualFolderEditor_NamedFoldersRule);
        });
    }

    private void RebuildAccounts()
    {
        if (_sources is null || _accountsAnchor is null || IsReleased) return;
        _accountRows?.Scope.Dispose();
        foreach (var widget in _accountWidgets) _sources.Remove(widget);
        _accountWidgets.Clear();
        var rows = _accountRows = Settings.Child();
        var after = _accountsAnchor;
        var all = _sources.Root;
        foreach (var option in ViewModel.Accounts.ToList())
        {
            var row = WinoSettingsRows.Action(option.Name, string.Equals(option.Name, option.Address, StringComparison.OrdinalIgnoreCase) ? null : option.Address);
            row.SetTitleLines(1);
            row.SetSubtitleLines(1);
            var check = Gtk.CheckButton.New();
            check.SetValign(Gtk.Align.Center);
            check.SetActive(option.IsChecked);
            WinoA11y.Label(check, option.Name);
            row.AddPrefix(check);
            row.SetActivatableWidget(check);
            rows.Own(GtkSignals.OnToggled(check, () =>
            {
                if (option.IsChecked != check.GetActive()) option.IsChecked = check.GetActive();
            }));
            rows.Bind(option, nameof(option.IsChecked), static s => s.IsChecked, value =>
            {
                if (check.GetActive() != value) check.SetActive(value);
            });
            rows.Enabled(row, ViewModel, nameof(ViewModel.IsAllAccounts), static s => !s.IsAllAccounts);
            InsertAfter(_sources, row, after, _accountWidgets);
            after = row;
        }
    }

    private void RebuildPicked()
    {
        if (_sources is null || _pickedAnchor is null || IsReleased) return;
        _pickedRows?.Scope.Dispose();
        foreach (var widget in _pickedWidgets) _sources.Remove(widget);
        _pickedWidgets.Clear();
        if (!ViewModel.IsPickedFolders) return;
        var rows = _pickedRows = Settings.Child();
        Adw.PreferencesRow after = _pickedAnchor;
        foreach (var item in ViewModel.PickedFolders.ToList())
        {
            var row = WinoSettingsRows.Action(item.FolderName, item.AccountName, WinoIconGlyph.Folder);
            row.SetTitleLines(1);
            var remove = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.Dismiss, string.Format(Translator.VirtualFolderEditor_RemovePickedFolder, item.DisplayText)));
            remove.SetTooltipText(string.Format(Translator.VirtualFolderEditor_RemovePickedFolder, item.FolderName));
            var picked = item;
            rows.Own(GtkSignals.OnClicked(remove, () => ViewModel.RemovePickedFolder(picked)));
            InsertAfter(_sources, row, after, _pickedWidgets);
            after = row;
        }
    }

    /// <summary>Adds <paramref name="row"/> right after <paramref name="after"/>: the rows that follow are taken out and appended again.</summary>
    private static void InsertAfter(WinoSettingsGroup group, Adw.PreferencesRow row, Gtk.Widget after, List<Gtk.Widget> added)
    {
        var tail = new List<Gtk.Widget>();
        var found = false;
        foreach (var existing in group.Rows.ToList())
        {
            if (found) tail.Add(existing);
            else if (ReferenceEquals(existing, after)) found = true;
        }
        foreach (var widget in tail) group.Remove(widget);
        group.Add(row);
        added.Add(row);
        foreach (var widget in tail) group.Add(widget);
    }

    private void BuildConditions()
    {
        var vm = ViewModel;
        var conditions = _conditions = Page.AddGroup(Translator.VirtualFolderEditor_Conditions);
        conditions.HidesWhenEmpty = false;
        conditions.HeaderSuffix = Settings.ChoiceSuffix(vm, Translator.VirtualFolderEditor_Match,
            (string[])[Translator.MailFilterEditor_MatchAll, Translator.MailFilterEditor_MatchAny],
            nameof(vm.SelectedMatchModeIndex), static s => s.SelectedMatchModeIndex, static (s, v) => s.SelectedMatchModeIndex = v);
        _noConditions = WinoSettingsRows.Custom(Caption(Translator.VirtualFolderEditor_NoConditions), Translator.VirtualFolderEditor_NoConditions);
        Settings.Visible(_noConditions, vm, nameof(vm.HasNoConditions), static s => s.HasNoConditions);
        conditions.Add(_noConditions);
        _addCondition = WinoSettingsRows.Button(Translator.VirtualFolderEditor_AddCondition);
        _addCondition.SetStartIconName("list-add-symbolic");
        Settings.Own(GtkSignals.Connect<Adw.ButtonRow>(h => _addCondition.OnActivated += h, h => _addCondition.OnActivated -= h, (_, _) =>
        {
            _focusNewCondition = true;
            ViewModel.AddCondition();
        }));
        conditions.Add(_addCondition);
        Settings.Collection(vm.Conditions, RebuildConditions);
    }

    private void RebuildConditions()
    {
        if (_conditions is null || _addCondition is null || IsReleased) return;
        _conditionRows?.Scope.Dispose();
        foreach (var widget in _conditionWidgets) _conditions.Remove(widget);
        _conditionWidgets.Clear();
        _conditionControls.Clear();
        _conditions.Remove(_addCondition);
        var rows = _conditionRows = Settings.Child();
        var items = ViewModel.Conditions.ToList();
        for (var index = 0; index < items.Count; index++)
        {
            var row = ConditionRow(rows, items[index], index);
            _conditions.Add(row);
            _conditionWidgets.Add(row);
        }
        _conditions.Add(_addCondition);
        if (_focusNewCondition && _conditionControls.Count > 0)
        {
            _focusNewCondition = false;
            var last = _conditionControls[^1];
            MainLoop.Post(() => (last.Value.GetVisible() ? (Gtk.Widget)last.Value : last.Field).GrabFocus());
        }
    }

    private Adw.PreferencesRow ConditionRow(SettingsBinder rows, MailFilterConditionEditorItem item, int index)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
        box.SetMarginTop(8);
        box.SetMarginBottom(8);
        box.SetMarginStart(12);
        box.SetMarginEnd(8);

        var conjunction = Gtk.Label.New(null);
        conjunction.AddCssClass("caption-heading");
        conjunction.AddCssClass("dim-label");
        conjunction.SetXalign(0);
        rows.Bind(item, nameof(item.ConjunctionText), static s => s.ConjunctionText, text => conjunction.SetText(text ?? string.Empty));
        rows.Visible(conjunction, item, nameof(item.ShowConjunction), static s => s.ShowConjunction);
        box.Append(conjunction);

        var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var tile = Adw.Bin.New();
        tile.SetValign(Gtk.Align.Center);
        rows.Bind(item, nameof(item.SelectedField), static s => s.SelectedField, field =>
            tile.SetChild(MailFilterPresentation.Tile(MailFilterDisplay.GetFieldGlyph(field?.Value), "accent")));
        line.Append(tile);

        var wrap = Adw.WrapBox.New();
        wrap.SetChildSpacing(6);
        wrap.SetLineSpacing(6);
        wrap.SetHexpand(true);
        var number = index + 1;
        var field = rows.ChoiceSuffix<MailFilterConditionEditorItem, MailFilterConditionFieldOption>(item, $"{Translator.VirtualFolderEditor_Conditions} {number}",
            static s => s.FieldOptions, static option => option.DisplayName ?? string.Empty,
            nameof(item.SelectedField), static s => s.SelectedField, static (s, v) => s.SelectedField = v);
        var op = rows.ChoiceSuffix<MailFilterConditionEditorItem, MailFilterConditionOperatorOption>(item, $"{Translator.VirtualFolderEditor_Match} {number}",
            static s => s.AvailableOperators, static option => option.DisplayName ?? string.Empty,
            nameof(item.SelectedOperator), static s => s.SelectedOperator, static (s, v) => s.SelectedOperator = v,
            itemsProperty: nameof(item.AvailableOperators));
        var value = rows.TextSuffix(item, item.SelectedField?.DisplayName ?? Translator.VirtualFolderEditor_Conditions, null,
            nameof(item.Value), static s => s.Value, static (s, v) => s.Value = v, 18);
        value.SetHexpand(true);
        rows.Visible(value, item, nameof(item.IsTextField), static s => s.IsTextField);
        rows.Bind(item, nameof(item.SelectedField), static s => s.SelectedField, selected =>
            WinoA11y.Label(value, $"{selected?.DisplayName ?? Translator.VirtualFolderEditor_Conditions} {number}"));
        var choice = rows.ChoiceSuffix<MailFilterConditionEditorItem, MailFilterValueChoiceOption>(item, $"{Translator.VirtualFolderEditor_Conditions} {number} {Translator.VirtualFolderEditor_Match}",
            static s => s.ChoiceOptions, static option => option.DisplayName ?? string.Empty,
            nameof(item.SelectedChoice), static s => s.SelectedChoice, static (s, v) => s.SelectedChoice = v,
            itemsProperty: nameof(item.ChoiceOptions));
        rows.Visible(choice, item, nameof(item.IsChoiceField), static s => s.IsChoiceField);
        wrap.Append(field);
        wrap.Append(op);
        wrap.Append(value);
        wrap.Append(choice);
        line.Append(wrap);

        var remove = WinoSettingsRows.GlyphButton(WinoIconGlyph.Delete, $"{Translator.VirtualFolderEditor_RemoveCondition} {number}");
        remove.SetTooltipText(Translator.VirtualFolderEditor_RemoveCondition);
        rows.Own(GtkSignals.OnClicked(remove, () => ViewModel.RemoveCondition(item)));
        line.Append(remove);
        box.Append(line);

        _conditionControls.Add((field, value, choice));
        return WinoSettingsRows.Custom(box, $"{Translator.VirtualFolderEditor_Conditions} {number}");
    }

    private static Gtk.Label Caption(string text)
    {
        var label = Gtk.Label.New(text);
        label.SetWrap(true);
        label.SetXalign(0);
        label.AddCssClass("dim-label");
        label.AddCssClass("caption");
        label.SetMarginTop(8);
        label.SetMarginBottom(8);
        label.SetMarginStart(12);
        label.SetMarginEnd(12);
        return label;
    }

#if DEBUG
    internal string DebugDescribe()
    {
        var vm = ViewModel;
        return $"name={vm.Name} icon={vm.SelectedIcon} text={vm.TextColorHex} bg={vm.BackgroundColorHex} all={vm.IsAllAccounts} "
            + $"accounts=[{string.Join(", ", vm.Accounts.Select(static a => (a.IsChecked ? "*" : string.Empty) + a.Name))}] kind={vm.SelectedSourceKind?.Value} "
            + $"named={vm.FolderNameMatch} picked={vm.PickedFolders.Count} conditions=[{string.Join(", ", vm.Conditions.Select(static c => $"{c.SelectedField?.Value} {c.SelectedOperator?.Value} {(c.IsChoiceField ? c.SelectedChoice?.Value : c.Value)}"))}] "
            + $"match={vm.MatchMode} canSave={vm.CanSave} summary={vm.SummaryText}";
    }

    internal bool DebugAccount(string name, bool isChecked)
    {
        if (ViewModel.Accounts.FirstOrDefault(option => string.Equals(option.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } option) return false;
        option.IsChecked = isChecked;
        return true;
    }

    internal void DebugAddCondition()
    {
        _focusNewCondition = true;
        ViewModel.AddCondition();
    }

    internal void DebugPreset(string key)
    {
        if (ViewModel.Presets.FirstOrDefault(preset => string.Equals(preset.Key, key, StringComparison.OrdinalIgnoreCase)) is { } preset) ViewModel.ApplyPreset(preset);
    }
#endif
}
