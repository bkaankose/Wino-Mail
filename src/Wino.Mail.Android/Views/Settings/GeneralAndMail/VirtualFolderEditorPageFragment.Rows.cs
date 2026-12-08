using Android.Views;
using Android.Widget;
using Google.Android.Material.Button;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Android.Views.Settings.Accounts;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// Sources and Conditions of the virtual folder editor. Condition rows follow the mail filter editor's rows (two lines at
/// phone width: the field tile, field dropdown and Remove, then the operator with a value field or a choice dropdown).
/// </summary>
public sealed partial class VirtualFolderEditorPageFragment
{
    private LinearLayout? _conditionRows;
    private LinearLayout? _accountRows;
    private LinearLayout? _pickedRows;
    private BindingScope? _conditionScope;
    private BindingScope? _accountScope;
    private BindingScope? _pickedScope;
    private bool _conditionsQueued;

    /// <summary>
    /// Sources: All accounts (the account checks show while it is off), the Folders choice with the folder name, Include
    /// subfolders and the "?" hint for "Folders named", or the chosen folders for "Pick folders", then Include Junk,
    /// Deleted and Drafts.
    /// </summary>
    private WinoSettingsGroup SourcesGroup()
    {
        var vm = VM;
        var group = new WinoSettingsGroup(Ctx, Translator.VirtualFolderEditor_Sources, Translator.VirtualFolderEditor_SourcesDescription);

        group.Add(Card(Translator.VirtualFolderEditor_AllAccounts, null, WinoIconGlyph.People,
            Bind.Switch(vm, nameof(vm.IsAllAccounts), s => s.IsAllAccounts, (s, v) => s.IsAllAccounts = v, Translator.VirtualFolderEditor_AllAccounts)));
        _accountRows = AccountSettingsParts.VColumn(Ctx);
        WinoTokens.Pad(_accountRows, Resource.Dimension.wino_space_m, 0, Resource.Dimension.wino_space_m, 0);
        _accountRows.ContentDescription = Translator.VirtualFolderEditor_Accounts;
        group.AddFlush(_accountRows);
        Bind.Visible(_accountRows, vm, nameof(vm.IsAllAccounts), s => !s.IsAllAccounts);
        Bind.Collection(vm.Accounts, RebuildAccounts);

        var kind = Bind.PopUp(vm, s => s.SourceKindOptions, option => option.DisplayName, nameof(vm.SelectedSourceKind), s => s.SelectedSourceKind, (s, v) => s.SelectedSourceKind = v);
        kind.ContentDescription = Translator.VirtualFolderEditor_Folders;
        group.Add(Card(Translator.VirtualFolderEditor_Folders, null, WinoIconGlyph.Folder, kind));

        // Folders named…: the name, Include subfolders and the "?" hint.
        var folderName = Bind.TextField(vm, nameof(vm.FolderNameMatch), s => s.FolderNameMatch, (s, v) => s.FolderNameMatch = v, Translator.VirtualFolderEditor_FolderNameMatchPlaceholder);
        folderName.ContentDescription = Translator.VirtualFolderEditor_FolderNameMatchPlaceholder;
        var hint = AccountSettingsParts.GlyphButton(Ctx, WinoIconGlyph.Info, Translator.VirtualFolderEditor_NamedFoldersHintButton);
        Bind.Views.Click(hint, () => AccountSettingsParts.Run(ShowMatchingFoldersAsync(), ReportError));
        AndroidX.Core.View.ViewCompat.SetTooltipText(hint, Translator.VirtualFolderEditor_NamedFoldersHintButton);
        var nameLine = AccountSettingsParts.HRow(Ctx);
        nameLine.AddView(folderName, AccountSettingsParts.RowItem(Ctx, weight: 1));
        nameLine.AddView(hint, AccountSettingsParts.RowItem(Ctx, marginStart: Resource.Dimension.wino_space_s));
        var subfolders = Bind.Checkbox(vm, Translator.VirtualFolderEditor_IncludeSubfolders, nameof(vm.IncludeSubfolders), s => s.IncludeSubfolders, (s, v) => s.IncludeSubfolders = v);
        var named = Stack(Resource.Dimension.wino_space_2xs, nameLine, subfolders);
        WinoTokens.Pad(named, Resource.Dimension.wino_space_l, 0, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_s);
        group.AddFlush(named);
        Bind.Visible(named, vm, nameof(vm.IsNamedFolders), s => s.IsNamedFolders);

        // Pick folders…: the chosen folders with Remove, and Choose folders.
        _pickedRows = AccountSettingsParts.VColumn(Ctx);
        var noPicked = Caption(Translator.VirtualFolderEditor_NoPickedFolders);
        Bind.Visible(noPicked, vm, nameof(vm.HasNoPickedFolders), s => s.HasNoPickedFolders);
        var choose = Bind.Button(Translator.VirtualFolderEditor_ChooseFolders, () => AccountSettingsParts.Run(vm.PickFoldersAsync(), ReportError), icon: WinoIconGlyph.Add);
        var picked = Stack(Resource.Dimension.wino_space_2xs, _pickedRows, noPicked, Row(choose));
        WinoTokens.Pad(picked, Resource.Dimension.wino_space_l, 0, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_s);
        group.AddFlush(picked);
        Bind.Visible(picked, vm, nameof(vm.IsPickedFolders), s => s.IsPickedFolders);
        Bind.Collection(vm.PickedFolders, RebuildPicked);

        var allNote = Caption(Translator.VirtualFolderEditor_AllFoldersNote);
        WinoTokens.Pad(allNote, Resource.Dimension.wino_space_l, 0, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_s);
        group.AddFlush(allNote);
        Bind.Visible(allNote, vm, nameof(vm.IsAllFoldersNoteVisible), s => s.IsAllFoldersNoteVisible);

        group.Add(Card(Translator.VirtualFolderEditor_IncludeJunkDeletedDrafts, null, WinoIconGlyph.Delete,
            Bind.Switch(vm, nameof(vm.IncludeJunkDeletedDrafts), s => s.IncludeJunkDeletedDrafts, (s, v) => s.IncludeJunkDeletedDrafts = v,
                Translator.VirtualFolderEditor_IncludeJunkDeletedDrafts)));
        return group;
    }

    private void RebuildAccounts()
    {
        if (_accountRows is null) return;
        _accountScope?.Dispose();
        _accountScope = new BindingScope();
        var rows = Bind.Child(_accountScope);
        _accountRows.RemoveAllViews();
        foreach (var account in VM.Accounts.ToList())
        {
            var check = rows.Checkbox(account, string.IsNullOrWhiteSpace(account.Address) || account.Address == account.Name ? account.Name : $"{account.Name} · {account.Address}",
                nameof(account.IsChecked), s => s.IsChecked, (s, v) => s.IsChecked = v);
            check.SetMinHeight(WinoTokens.Px(Ctx, Resource.Dimension.wino_size_touch_large));
            _accountRows.AddView(check, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
    }

    private void RebuildPicked()
    {
        if (_pickedRows is null) return;
        _pickedScope?.Dispose();
        _pickedScope = new BindingScope();
        var rows = Bind.Child(_pickedScope);
        _pickedRows.RemoveAllViews();
        foreach (var item in VM.PickedFolders.ToList())
        {
            var line = AccountSettingsParts.HRow(Ctx);
            line.AddView(AccountSettingsParts.Glyph(Ctx, WinoIconGlyph.Folder, Resource.Dimension.wino_glyph_m, WinoColors.SecondaryText(Ctx)));
            line.AddView(Text(item.DisplayText, WinoTextStyle.Body, maxLines: 1), AccountSettingsParts.RowItem(Ctx, weight: 1, marginStart: Resource.Dimension.wino_space_s));
            var remove = AccountSettingsParts.GlyphButton(Ctx, WinoIconGlyph.Dismiss, string.Format(Translator.VirtualFolderEditor_RemovePickedFolder, item.DisplayText));
            rows.Views.Click(remove, () => VM.RemovePickedFolder(item));
            line.AddView(remove);
            _pickedRows.AddView(line, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
    }

    /// <summary>Conditions: Match all or any, the condition rows, the empty text and Add condition.</summary>
    private WinoSettingsGroup ConditionsGroup()
    {
        var vm = VM;
        var group = new WinoSettingsGroup(Ctx, Translator.VirtualFolderEditor_Conditions);
        var match = Bind.Segmented(vm, [Translator.MailFilterEditor_MatchAll, Translator.MailFilterEditor_MatchAny],
            nameof(vm.SelectedMatchModeIndex), s => s.SelectedMatchModeIndex, (s, v) => s.SelectedMatchModeIndex = v);
        match.ContentDescription = Translator.VirtualFolderEditor_Match;
        group.Add(match);

        _conditionRows = AccountSettingsParts.VColumn(Ctx);
        WinoTokens.Pad(_conditionRows, Resource.Dimension.wino_space_m, 0, Resource.Dimension.wino_space_m, 0);
        group.AddFlush(_conditionRows);

        var empty = Caption(Translator.VirtualFolderEditor_NoConditions);
        WinoTokens.Pad(empty, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_s, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_s);
        group.AddFlush(empty);
        Bind.Visible(empty, vm, nameof(vm.HasNoConditions), s => s.HasNoConditions);

        var add = Bind.Button(Translator.VirtualFolderEditor_AddCondition, vm.AddCondition, icon: WinoIconGlyph.Add);
        group.Add(Row(add));

        Bind.Collection(vm.Conditions, QueueConditionsRebuild);
        return group;
    }

    /// <summary>Coalesces collection changes into one rebuild after the current event (a menu may still be dispatching).</summary>
    private void QueueConditionsRebuild()
    {
        if (_conditionsQueued) return;
        _conditionsQueued = true;
        Page.Post(() =>
        {
            _conditionsQueued = false;
            if (!Bindings.IsDisposed) RebuildConditions();
        });
    }

    private void RebuildConditions()
    {
        if (_conditionRows is null) return;
        _conditionScope?.Dispose();
        _conditionScope = new BindingScope();
        var rows = Bind.Child(_conditionScope);
        _conditionRows.RemoveAllViews();
        foreach (var item in VM.Conditions.ToList()) AccountSettingsParts.AddStretched(_conditionRows, ConditionRow(rows, item), Resource.Dimension.wino_space_s);
    }

    /// <summary>The start inset of a row's second line: the tile width plus its gap, so it lines up with the dropdown.</summary>
    private int DetailIndent()
        => WinoTokens.Px(Ctx, Resource.Dimension.wino_size_swatch_large) + WinoTokens.Px(Ctx, Resource.Dimension.wino_space_s);

    /// <summary>The conjunction (AND / OR from the second row on), the field tile, dropdown and Remove, then the operator and value.</summary>
    private View ConditionRow(SettingsBinder rows, MailFilterConditionEditorItem item)
    {
        var (tile, icon) = AccountSettingsParts.Tile(Ctx, MailFilterDisplay.GetFieldGlyph(item.SelectedField?.Value), WinoColors.Accent(Ctx));
        rows.Bind(item, nameof(item.SelectedField), s => s.SelectedField, field => icon.Icon = MailFilterDisplay.GetFieldGlyph(field?.Value));

        var field = rows.PopUp(item, s => s.FieldOptions, option => option.DisplayName, nameof(item.SelectedField), s => s.SelectedField, (s, v) => s.SelectedField = v);
        field.ContentDescription = Translator.VirtualFolderEditor_Conditions;

        var op = rows.PopUp(item, s => s.AvailableOperators, option => option.DisplayName, nameof(item.SelectedOperator),
            s => s.SelectedOperator, (s, v) => s.SelectedOperator = v, itemsProperty: nameof(item.AvailableOperators));

        var value = rows.TextField(item, nameof(item.Value), s => s.Value, (s, v) => s.Value = v);
        value.ContentDescription = item.SelectedField?.DisplayName ?? Translator.VirtualFolderEditor_Conditions;
        rows.Visible(value, item, nameof(item.IsTextField), s => s.IsTextField);

        var choice = rows.PopUp(item, s => s.ChoiceOptions, option => option.DisplayName, nameof(item.SelectedChoice),
            s => s.SelectedChoice, (s, v) => s.SelectedChoice = v, itemsProperty: nameof(item.ChoiceOptions));
        rows.Visible(choice, item, nameof(item.IsChoiceField), s => s.IsChoiceField);

        MaterialButton remove = AccountSettingsParts.GlyphButton(Ctx, WinoIconGlyph.Delete, Translator.VirtualFolderEditor_RemoveCondition);
        rows.Views.Click(remove, () => VM.RemoveCondition(item));

        var line = AccountSettingsParts.HRow(Ctx);
        line.AddView(tile);
        line.AddView(field, AccountSettingsParts.RowItem(Ctx, weight: 1, marginStart: Resource.Dimension.wino_space_s));
        line.AddView(remove, AccountSettingsParts.RowItem(Ctx, marginStart: Resource.Dimension.wino_space_2xs));

        var detail = AccountSettingsParts.HRow(Ctx);
        detail.AddView(op);
        detail.AddView(value, AccountSettingsParts.RowItem(Ctx, weight: 1, marginStart: Resource.Dimension.wino_space_s));
        detail.AddView(choice, AccountSettingsParts.RowItem(Ctx, weight: 1, marginStart: Resource.Dimension.wino_space_s));
        detail.SetPaddingRelative(DetailIndent(), 0, 0, 0);

        var conjunction = rows.Label(item, nameof(item.ConjunctionText), s => s.ConjunctionText, WinoTextStyle.CaptionStrong);
        conjunction.SetTextColor(WinoColors.TertiaryText(Ctx));
        var gap = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_2xs);
        conjunction.SetPaddingRelative(DetailIndent(), gap, 0, gap);
        rows.Visible(conjunction, item, nameof(item.ShowConjunction), s => s.ShowConjunction);

        return Stack(Resource.Dimension.wino_space_2xs, conjunction, line, detail);
    }
}
