using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// The virtual folder editor (Settings › Virtual folders › New virtual folder or a folder's name, Windows
/// VirtualFolderEditorPage): "Start from" presets for a new folder, the name, "Icon and colors", Sources (accounts,
/// folders with the "Folders named" hint popover, Junk/Deleted/Drafts), Conditions (match mode and rows shared with
/// the mail filter editor), the summary sentence, then Delete, Cancel and Save. Navigation parameter:
/// <see cref="VirtualFolderEditorNavigationParameter"/>.
/// </summary>
public sealed class VirtualFolderEditorPageViewController(VirtualFolderEditorPageViewModel viewModel, IPictureStorageService pictures, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<VirtualFolderEditorPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private const double FieldWidth = 160;
    private const double OperatorWidth = 140;

    private readonly NSStackView _conditionRows = Rows();
    private readonly WrappingTileGrid _accountTiles = new();
    private readonly List<(VirtualFolderAccountTile Tile, VirtualFolderAccountOption? Option)> _accountChoices = [];
    // Turning "All accounts" or an account on changes the other choices; their change notifications are ignored meanwhile.
    private bool _isApplyingAccountSelection;
    private readonly NSStackView _pickedRows = Rows();
    private BindingScope? _conditionScope;
    private BindingScope? _accountScope;
    private BindingScope? _pickedScope;
    private bool _conditionsQueued;
    private bool _accountsQueued;
    private bool _pickedQueued;
    private NSTextField? _noConditions;
    private NSPopover? _hint;
    private string? _title;

    public string? PageTitle => _title;
    public string? PageDescription => Translator.VirtualFolders_PageDescription;
    public event EventHandler? PageTitleChanged;

    private static NSStackView Rows()
    {
        var stack = WinoLayout.VStack(WinoStyle.Space1);
        stack.Alignment = NSLayoutAttribute.Leading;
        return stack;
    }

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var presets = PresetGrid();
        Bind.Visible(Add(Section(Translator.VirtualFolderEditor_StartFrom)), vm, nameof(vm.IsEditing), s => s.IsNew);
        Bind.Visible(Add(presets), vm, nameof(vm.IsEditing), s => s.IsNew);

        var name = Bind.TextField(vm, nameof(vm.Name), s => s.Name, (s, v) => s.Name = v, Translator.VirtualFolderEditor_FolderNamePlaceholder, 280);
        WinoAccessibility.Label(name, Translator.VirtualFolderEditor_FolderName);
        Add(Card(Translator.VirtualFolderEditor_FolderName, null, WinoIconGlyph.Rename, name));

        Add(AppearanceCard());

        Add(Section(Translator.VirtualFolderEditor_Sources));
        Add(SourcesCard());

        Add(Section(Translator.VirtualFolderEditor_Conditions));
        Add(ConditionsCard());

        Add(SummaryStrip());

        var delete = Bind.Button(Translator.VirtualFolderEditor_Delete, () => Run(vm.DeleteAsync()), icon: WinoIconGlyph.Delete);
        Bind.Visible(delete, vm, nameof(vm.IsEditing), s => s.IsExisting);
        var cancel = Bind.Button(Translator.Buttons_Cancel, vm.Cancel);
        cancel.KeyEquivalent = "\u001b";
        var save = Bind.Button(Translator.Buttons_Save, () => Run(vm.SaveAsync()), primary: true, icon: WinoIconGlyph.Save);
        Bind.Enabled(save, vm, nameof(vm.CanSave), s => s.CanSave && !s.IsSaving);
        Bind.Bind(vm, nameof(vm.IsSaving), s => s.IsSaving, _ => save.Enabled = vm.CanSave && !vm.IsSaving);
        var buttons = WinoLayout.HStack(WinoStyle.Space2, delete, WinoLayout.Spacer(), cancel, save);
        buttons.EdgeInsets = new NSEdgeInsets(12, 0, 0, 0);
        Add(buttons);

        Bind.Collection(vm.Conditions, QueueConditions);
        Bind.Collection(vm.Accounts, QueueAccounts);
        Bind.Collection(vm.PickedFolders, QueuePicked);
#if DEBUG
        RegisterDebugCommand();
#endif
    }

#if DEBUG
    /// <summary>
    /// "vf-editor preset N | name TEXT | kind N | named TEXT | all on|off | account NAME on|off | appearance | hint | state | save":
    /// drives the open editor the way its controls do.
    /// </summary>
    private void RegisterDebugCommand() => MacDebugBridge.Register("vf-editor", async args =>
    {
        var vm = ViewModel;
        if (args.Length == 0) return "usage";
        var rest = string.Join(' ', args.Skip(1));
        string result = "ok";
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            switch (args[0])
            {
                case "preset": vm.ApplyPreset(vm.Presets[int.Parse(rest)]); break;
                case "name": vm.Name = rest; break;
                case "kind": vm.SelectedSourceKind = vm.SourceKindOptions[int.Parse(rest)]; break;
                case "named": vm.FolderNameMatch = rest; break;
                case "all": vm.IsAllAccounts = rest == "on"; break;
                case "account":
                    var parts = rest.Split(' ');
                    if (vm.Accounts.FirstOrDefault(option => option.Name.Contains(parts[0], StringComparison.OrdinalIgnoreCase)) is { } option) option.IsChecked = parts.Length < 2 || parts[1] == "on";
                    else result = "no account";
                    break;
                case "appearance": Run(vm.ChooseIconAndColorsAsync()); break;
                case "hint": Run(ShowHintAsync()); break;
                case "save": Run(vm.SaveAsync()); break;
                case "state":
                    result = $"name={vm.Name} icon={vm.SelectedIcon} text={vm.TextColorHex} bg={vm.BackgroundColorHex} all={vm.IsAllAccounts} kind={vm.SelectedSourceKind?.Value} named={vm.FolderNameMatch} conditions={vm.Conditions.Count} canSave={vm.CanSave} summary={vm.SummaryText}";
                    break;
                default: result = "unknown"; break;
            }
        });
        return result;
    });
#endif

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        // The base runs OnNavigatedTo, which loads the folder; the title follows once it is loaded.
        _title = Translator.VirtualFolderEditor_NewTitle;
        // The loaded name titles an existing folder once; typing a new name does not retitle the page.
        var titled = false;
        Bind.Bind(ViewModel, nameof(ViewModel.Name), s => s.Name, name =>
        {
            if (titled || !ViewModel.IsEditing || string.IsNullOrWhiteSpace(name)) return;
            titled = true;
            _title = name;
            PageTitleChanged?.Invoke(this, EventArgs.Empty);
        });
        return base.InitializeAsync(mode, parameter);
    }

    private static NSView Section(string text)
    {
        var label = WinoStyle.Label(text, WinoSettingsStyle.SectionTitle, WinoStyle.PrimaryText);
        var host = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(label, host, 10, 1, 2, 0);
        return host;
    }

    private static WinoSurfaceView Surface()
        => new()
        {
            Fill = WinoSettingsStyle.CardFill,
            Stroke = WinoSettingsStyle.CardStroke,
            StrokeWidth = 1,
            CornerRadius = WinoSettingsStyle.CardRadius,
            TranslatesAutoresizingMaskIntoConstraints = false
        };

    private static void FullWidth(NSStackView stack, NSView view)
    {
        view.TranslatesAutoresizingMaskIntoConstraints = false;
        stack.AddArrangedSubview(view);
        view.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor).Active = true;
    }

    private static void Clear(NSStackView stack)
    {
        foreach (var view in stack.ArrangedSubviews)
        {
            stack.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
        }
    }

    // ---- Start from

    /// <summary>The six presets as pressable tiles in rows of three: glyph, title and the one-line description.</summary>
    private NSView PresetGrid()
    {
        var vm = ViewModel;
        var grid = WinoLayout.VStack(WinoStyle.Space2);
        grid.Alignment = NSLayoutAttribute.Leading;
        foreach (var chunk in vm.Presets.Chunk(3))
        {
            var row = WinoLayout.HStack(WinoStyle.Space2);
            row.Distribution = NSStackViewDistribution.FillEqually;
            row.Alignment = NSLayoutAttribute.Top;
            foreach (var preset in chunk)
            {
                var tile = new MailFilterManagementOptionView(preset.Glyph, preset.Title, preset.Description);
                EventHandler apply = (_, _) => vm.ApplyPreset(preset);
                tile.Activated += apply;
                Bindings.Own(new ActionDisposable(() => tile.Activated -= apply));
                row.AddArrangedSubview(tile);
                // The tiles of a row share its height, so a two-line title does not make one tile taller.
                tile.HeightAnchor.ConstraintEqualTo(row.HeightAnchor).Active = true;
            }
            FullWidth(grid, row);
        }
        return grid;
    }

    // ---- Icon and colors

    private NSView AppearanceCard()
    {
        var vm = ViewModel;
        var (chip, icon) = VirtualFolderPresentation.Chip(vm.Glyph, vm.TextColorHex, vm.BackgroundColorHex, 28, 15);
        void Refresh() => VirtualFolderPresentation.Apply(chip, icon, vm.Glyph, vm.TextColorHex, vm.BackgroundColorHex);
        Bind.Bind(vm, nameof(vm.Glyph), s => s.Glyph, _ => Refresh());
        Bind.Bind(vm, nameof(vm.TextColorHex), s => s.TextColorHex, _ => Refresh());
        Bind.Bind(vm, nameof(vm.BackgroundColorHex), s => s.BackgroundColorHex, _ => Refresh());
        var change = Bind.Button(Translator.VirtualFolderEditor_Change, () => Run(vm.ChooseIconAndColorsAsync()));
        var content = WinoLayout.HStack(WinoStyle.Space2, chip, change);
        content.Alignment = NSLayoutAttribute.CenterY;
        var card = Card(Translator.VirtualFolderEditor_IconAndColors, vm.AppearanceStatusText, WinoIconGlyph.Color, content);
        Bind.Bind(vm, nameof(vm.AppearanceStatusText), s => s.AppearanceStatusText, text => card.Description = text);
        return card;
    }

    // ---- Sources

    private NSView SourcesCard()
    {
        var vm = ViewModel;
        var body = WinoLayout.VStack(WinoStyle.Space2);
        body.Alignment = NSLayoutAttribute.Leading;

        var description = WinoStyle.Label(Translator.VirtualFolderEditor_SourcesDescription, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        FullWidth(body, description);

        // Accounts (Windows VirtualFolderEditorPage): a wrapping set of toggle tiles, "All accounts" first, then every account.
        Bind.Bind(vm, nameof(vm.IsAllAccounts), s => s.IsAllAccounts, _ => ApplyAccountSelection());
        WinoAccessibility.Label(_accountTiles, Translator.VirtualFolderEditor_Accounts);
        var accountsTitle = WinoStyle.Label(Translator.VirtualFolderEditor_Accounts, WinoSettingsStyle.CardTitle, WinoStyle.PrimaryText);
        FullWidth(body, accountsTitle);
        FullWidth(body, _accountTiles);

        // Folders: the source kind, and for "Folders named…" the name, Include subfolders and the "?" hint.
        var kind = MailFilterEditorPageViewController.GlyphPopUp(Bind, vm, s => s.SourceKindOptions, null, option => option.DisplayName, _ => WinoIconGlyph.None,
            nameof(vm.SelectedSourceKind), s => s.SelectedSourceKind, (s, v) => s.SelectedSourceKind = v, 200);
        WinoAccessibility.Label(kind, Translator.VirtualFolderEditor_Folders);

        var nameMatch = Bind.TextField(vm, nameof(vm.FolderNameMatch), s => s.FolderNameMatch, (s, v) => s.FolderNameMatch = v, Translator.VirtualFolderEditor_FolderNameMatchPlaceholder, 200);
        WinoAccessibility.Label(nameMatch, Translator.VirtualFolderEditor_FolderNameMatchPlaceholder);
        var hint = Bind.Button("?", () => Run(ShowHintAsync()));
        hint.BezelStyle = NSBezelStyle.HelpButton;
        hint.Title = string.Empty;
        hint.ToolTip = Translator.VirtualFolderEditor_NamedFoldersHintButton;
        WinoAccessibility.Label(hint, Translator.VirtualFolderEditor_NamedFoldersHintButton);
        var subfolders = Bind.Checkbox(vm, Translator.VirtualFolderEditor_IncludeSubfolders, nameof(vm.IncludeSubfolders), s => s.IncludeSubfolders, (s, v) => s.IncludeSubfolders = v);
        var named = WinoLayout.HStack(WinoStyle.Space2, nameMatch, hint, subfolders);
        named.Alignment = NSLayoutAttribute.CenterY;
        Bind.Visible(named, vm, nameof(vm.IsNamedFolders), s => s.IsNamedFolders);

        var choose = Bind.Button(Translator.VirtualFolderEditor_ChooseFolders, () => Run(vm.PickFoldersAsync()), icon: WinoIconGlyph.Folder);
        var picked = WinoLayout.VStack(4, _pickedRows, choose);
        picked.Alignment = NSLayoutAttribute.Leading;
        Bind.Visible(picked, vm, nameof(vm.IsPickedFolders), s => s.IsPickedFolders);

        var note = WinoStyle.Label(Translator.VirtualFolderEditor_AllFoldersNote, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        Bind.Visible(note, vm, nameof(vm.IsAllFoldersNoteVisible), s => s.IsAllFoldersNoteVisible);

        var folders = WinoLayout.VStack(WinoStyle.Space2, kind, named, picked, note);
        folders.Alignment = NSLayoutAttribute.Leading;
        FullWidth(body, LabeledRow(Translator.VirtualFolderEditor_Folders, folders));

        // A single-line check box, like Include subfolders.
        body.AddArrangedSubview(Bind.Checkbox(vm, Translator.VirtualFolderEditor_IncludeJunkDeletedDrafts, nameof(vm.IncludeJunkDeletedDrafts),
            s => s.IncludeJunkDeletedDrafts, (s, v) => s.IncludeJunkDeletedDrafts = v));

        var card = Surface();
        WinoLayout.Fill(body, card, WinoSettingsStyle.CardVerticalPadding + 4, WinoSettingsStyle.CardPadding, WinoSettingsStyle.CardVerticalPadding + 4, WinoSettingsStyle.CardPadding);
        return card;
    }

    /// <summary>A caption above the row's controls, like the account tiles' caption.</summary>
    private static NSView LabeledRow(string caption, NSView content)
    {
        var label = WinoStyle.Label(caption, WinoSettingsStyle.CardTitle, WinoStyle.PrimaryText);
        var row = WinoLayout.VStack(WinoStyle.Space1, label, content);
        row.Alignment = NSLayoutAttribute.Leading;
        return row;
    }

    private void QueueAccounts()
    {
        if (_accountsQueued) return;
        _accountsQueued = true;
        BeginInvokeOnMainThread(() =>
        {
            _accountsQueued = false;
            if (Bindings.IsDisposed) return;
            _accountScope?.Dispose();
            _accountScope = Bindings.Own(new BindingScope());
            var rows = Bind.Child(_accountScope);
            _accountTiles.Clear();
            _accountChoices.Clear();
            AddAccountChoice(new VirtualFolderAccountTile(Translator.VirtualFolderEditor_AllAccounts, null, null), null);
            foreach (var option in ViewModel.Accounts.ToList())
            {
                AddAccountChoice(new VirtualFolderAccountTile(option.Name, option.Address, MailAccountIconInfoFactory.Create(option.Account, pictures)), option);
                rows.Bind(option, nameof(option.IsChecked), s => s.IsChecked, _ => ApplyAccountSelection());
            }
            ApplyAccountSelection();
        });
    }

    private void AddAccountChoice(VirtualFolderAccountTile tile, VirtualFolderAccountOption? option)
    {
        EventHandler toggled = (_, _) => AccountTileToggled(tile);
        tile.Activated += toggled;
        _accountScope?.Own(new ActionDisposable(() => tile.Activated -= toggled));
        _accountChoices.Add((tile, option));
        _accountTiles.Add(tile);
    }

    /// <summary>Shows the ViewModel's account choice: "All accounts" alone, or the checked accounts.</summary>
    private void ApplyAccountSelection()
    {
        if (_isApplyingAccountSelection) return;
        foreach (var (tile, option) in _accountChoices)
            tile.IsSelected = option is null ? ViewModel.IsAllAccounts : !ViewModel.IsAllAccounts && option.IsChecked;
    }

    /// <summary>
    /// Windows AccountsSelectionChanged: picking "All accounts" clears the single accounts; picking an account while
    /// "All accounts" is on turns it off. Turning the last choice off leaves nothing picked, which Save refuses.
    /// </summary>
    private void AccountTileToggled(VirtualFolderAccountTile toggled)
    {
        if (_isApplyingAccountSelection || _accountChoices.Count == 0) return;
        bool Selected((VirtualFolderAccountTile Tile, VirtualFolderAccountOption? Option) choice)
            => choice.Tile == toggled ? !choice.Tile.IsSelected : choice.Tile.IsSelected;

        var allSelected = Selected(_accountChoices[0]);
        var anyAccountSelected = _accountChoices.Skip(1).Any(Selected);
        var vm = ViewModel;
        _isApplyingAccountSelection = true;
        try
        {
            if (allSelected && (!vm.IsAllAccounts || !anyAccountSelected))
            {
                vm.IsAllAccounts = true;
                foreach (var option in vm.Accounts) option.IsChecked = false;
            }
            else
            {
                vm.IsAllAccounts = false;
                foreach (var (tile, option) in _accountChoices.Skip(1))
                    if (option is not null) option.IsChecked = Selected((tile, option));
            }
        }
        finally
        {
            _isApplyingAccountSelection = false;
        }
        ApplyAccountSelection();
    }

    private void QueuePicked()
    {
        if (_pickedQueued) return;
        _pickedQueued = true;
        BeginInvokeOnMainThread(() =>
        {
            _pickedQueued = false;
            if (Bindings.IsDisposed) return;
            _pickedScope?.Dispose();
            _pickedScope = Bindings.Own(new BindingScope());
            var rows = Bind.Child(_pickedScope);
            Clear(_pickedRows);
            if (ViewModel.PickedFolders.Count == 0)
                _pickedRows.AddArrangedSubview(WinoStyle.Label(Translator.VirtualFolderEditor_NoPickedFolders, WinoStyle.Caption, WinoStyle.SecondaryText));
            foreach (var item in ViewModel.PickedFolders.ToList())
            {
                var icon = new WinoIconView(WinoIconGlyph.Folder, 14, WinoStyle.SecondaryText) { Colorful = false };
                WinoLayout.Size(icon, 14, 14);
                var text = WinoStyle.Label(item.DisplayText, WinoSettingsStyle.CardDescription, WinoStyle.PrimaryText);
                var remove = rows.Button(string.Empty, () => ViewModel.RemovePickedFolder(item), icon: WinoIconGlyph.Dismiss);
                remove.ControlSize = NSControlSize.Small;
                var label = string.Format(Translator.VirtualFolderEditor_RemovePickedFolder, item.FolderName);
                remove.ToolTip = label;
                WinoAccessibility.Label(remove, label);
                var row = WinoLayout.HStack(6, icon, text, remove);
                row.Alignment = NSLayoutAttribute.CenterY;
                _pickedRows.AddArrangedSubview(row);
            }
        });
    }

    /// <summary>The "?" popover: the folders "Folders named…" finds now in the chosen accounts, and the matching rule.</summary>
    private async Task ShowHintAsync()
    {
        await ViewModel.LoadMatchingFoldersAsync();
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            _hint?.Close();
            var stack = WinoLayout.VStack(6);
            stack.Alignment = NSLayoutAttribute.Leading;
            stack.EdgeInsets = new NSEdgeInsets(14, 14, 14, 14);
            if (ViewModel.HasMatchingFolders)
            {
                stack.AddArrangedSubview(WinoStyle.Label(Translator.VirtualFolderEditor_NamedFoldersFound, WinoStyle.BodyStrong, WinoStyle.PrimaryText));
                foreach (var folder in ViewModel.MatchingFolders)
                    stack.AddArrangedSubview(WinoStyle.Label($"• {folder.FolderName} · {folder.AccountName}", WinoSettingsStyle.CardDescription, WinoStyle.PrimaryText));
            }
            else
            {
                stack.AddArrangedSubview(WinoStyle.Label(Translator.VirtualFolderEditor_NamedFoldersNoneFound, WinoSettingsStyle.CardDescription, WinoStyle.PrimaryText, 0));
            }
            var rule = WinoStyle.Label(Translator.VirtualFolderEditor_NamedFoldersRule, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
            rule.PreferredMaxLayoutWidth = 300;
            stack.AddArrangedSubview(rule);
            foreach (var view in stack.ArrangedSubviews) view.WidthAnchor.ConstraintLessThanOrEqualTo(300).Active = true;

            var controller = new NSViewController { View = stack };
            stack.LayoutSubtreeIfNeeded();
            controller.PreferredContentSize = new CGSize(328, stack.FittingSize.Height);
            _hint = new NSPopover { ContentViewController = controller, Behavior = NSPopoverBehavior.Transient, Animates = true };
            var anchor = FindHintButton(View);
            if (anchor is not null) _hint.Show(anchor.Bounds, anchor, NSRectEdge.MaxYEdge);
        });
    }

    private static NSButton? FindHintButton(NSView view)
    {
        if (view is NSButton { BezelStyle: NSBezelStyle.HelpButton } button) return button;
        foreach (var child in view.Subviews)
            if (FindHintButton(child) is { } found) return found;
        return null;
    }

    // ---- Conditions

    private NSView ConditionsCard()
    {
        var vm = ViewModel;
        var body = WinoLayout.VStack(WinoStyle.Space2);
        body.Alignment = NSLayoutAttribute.Leading;

        var match = Bind.Segmented(vm, [Translator.MailFilterEditor_MatchAll, Translator.MailFilterEditor_MatchAny],
            nameof(vm.SelectedMatchModeIndex), s => s.SelectedMatchModeIndex, (s, v) => s.SelectedMatchModeIndex = v);
        WinoAccessibility.Label(match, Translator.VirtualFolderEditor_Match);
        var matchLabel = WinoStyle.Label(Translator.VirtualFolderEditor_Match, WinoSettingsStyle.CardTitle, WinoStyle.PrimaryText);
        var matchRow = WinoLayout.HStack(WinoStyle.Space3, matchLabel, match);
        matchRow.Alignment = NSLayoutAttribute.CenterY;
        body.AddArrangedSubview(matchRow);

        _noConditions = WinoStyle.Label(Translator.VirtualFolderEditor_NoConditions, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        FullWidth(body, _noConditions);
        FullWidth(body, _conditionRows);

        var add = Bind.Button(Translator.VirtualFolderEditor_AddCondition, vm.AddCondition, icon: WinoIconGlyph.Add);
        body.AddArrangedSubview(add);

        var card = Surface();
        WinoLayout.Fill(body, card, WinoSettingsStyle.CardVerticalPadding + 4, WinoSettingsStyle.CardPadding, WinoSettingsStyle.CardVerticalPadding + 4, WinoSettingsStyle.CardPadding);
        return card;
    }

    private void QueueConditions()
    {
        if (_conditionsQueued) return;
        _conditionsQueued = true;
        BeginInvokeOnMainThread(() =>
        {
            _conditionsQueued = false;
            if (Bindings.IsDisposed) return;
            _conditionScope?.Dispose();
            _conditionScope = Bindings.Own(new BindingScope());
            var rows = Bind.Child(_conditionScope);
            Clear(_conditionRows);
            foreach (var item in ViewModel.Conditions.ToList())
                FullWidth(_conditionRows, ConditionRow(rows, item));
            if (_noConditions is not null) _noConditions.Hidden = ViewModel.Conditions.Count > 0;
        });
    }

    /// <summary>The mail filter editor's condition row: conjunction, field glyph, field and operator, value or choice, Remove.</summary>
    private NSView ConditionRow(SettingsBinder rows, MailFilterConditionEditorItem item)
    {
        var (tile, icon) = MailFilterPresentation.Tile(MailFilterDisplay.GetFieldGlyph(item.SelectedField?.Value), WinoStyle.Accent);
        rows.Bind(item, nameof(item.SelectedField), s => s.SelectedField, field => icon.Icon = MailFilterDisplay.GetFieldGlyph(field?.Value));

        var field = MailFilterEditorPageViewController.GlyphPopUp(rows, item, s => s.FieldOptions, null, option => option.DisplayName, _ => WinoIconGlyph.None,
            nameof(item.SelectedField), s => s.SelectedField, (s, v) => s.SelectedField = v, FieldWidth);
        WinoAccessibility.Label(field, Translator.VirtualFolderEditor_Conditions);

        var op = rows.PopUp(item, s => s.AvailableOperators, option => option.DisplayName, nameof(item.SelectedOperator),
            s => s.SelectedOperator, (s, v) => s.SelectedOperator = v, itemsProperty: nameof(item.AvailableOperators), width: 96);
        MailFilterEditorPageViewController.PreferWidth(op, OperatorWidth);

        var value = rows.TextField(item, nameof(item.Value), s => s.Value, (s, v) => s.Value = v, null, 0);
        value.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        value.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        var valueMin = value.WidthAnchor.ConstraintGreaterThanOrEqualTo(100);
        valueMin.Priority = 750;
        valueMin.Active = true;
        WinoAccessibility.Label(value, item.SelectedField?.DisplayName ?? Translator.VirtualFolderEditor_Conditions);
        rows.Visible(value, item, nameof(item.IsTextField), s => s.IsTextField);

        var choice = rows.PopUp(item, s => s.ChoiceOptions, option => option.DisplayName, nameof(item.SelectedChoice),
            s => s.SelectedChoice, (s, v) => s.SelectedChoice = v, itemsProperty: nameof(item.ChoiceOptions), width: 120);
        choice.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        rows.Visible(choice, item, nameof(item.IsChoiceField), s => s.IsChoiceField);

        var remove = rows.Button(string.Empty, () => ViewModel.RemoveCondition(item), icon: WinoIconGlyph.Delete);
        remove.ToolTip = Translator.VirtualFolderEditor_RemoveCondition;
        WinoAccessibility.Label(remove, Translator.VirtualFolderEditor_RemoveCondition);

        var line = WinoLayout.HStack(WinoStyle.Space2, tile, field, op, value, choice, remove);
        line.Alignment = NSLayoutAttribute.CenterY;

        var conjunction = rows.Label(item, nameof(item.ConjunctionText), s => s.ConjunctionText, NSFont.SystemFontOfSize(11, NSFontWeight.Bold), WinoStyle.SecondaryText);
        var conjunctionHost = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(conjunction, conjunctionHost, 4, 40, 4, 0);
        rows.Visible(conjunctionHost, item, nameof(item.ShowConjunction), s => s.ShowConjunction);

        var stack = WinoLayout.VStack(0, conjunctionHost, line);
        stack.Alignment = NSLayoutAttribute.Leading;
        line.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor).Active = true;
        conjunctionHost.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor).Active = true;
        return stack;
    }

    // ---- Summary

    private NSView SummaryStrip()
    {
        var vm = ViewModel;
        var icon = new WinoIconView(WinoIconGlyph.Info, 14, WinoStyle.Accent) { Colorful = false };
        WinoLayout.Size(icon, 14, 14);
        var text = Bind.Label(vm, nameof(vm.SummaryText), s => s.SummaryText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        text.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        var row = WinoLayout.HStack(10, icon, text);
        row.Alignment = NSLayoutAttribute.Top;
        var strip = new WinoSurfaceView { Fill = WinoSettingsStyle.SubtleFill, CornerRadius = WinoSettingsStyle.CardRadius, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(row, strip, 12, 14, 12, 14);
        var host = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(strip, host, 12, 0, 0, 0);
        Bind.Visible(host, vm, nameof(vm.SummaryText), s => !string.IsNullOrWhiteSpace(s.SummaryText));
        return host;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hint?.Close();
            _hint = null;
        }
        base.Dispose(disposing);
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }
}
