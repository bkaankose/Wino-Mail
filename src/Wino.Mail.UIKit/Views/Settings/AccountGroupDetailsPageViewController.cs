using System.Windows.Input;
using CoreGraphics;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Extras;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Creates or edits an account group (Windows AccountGroupDetailsPage, Mac AccountGroupDetailsPageViewController): the
/// name beside a preview of the tinted icon, Combine folders, the color and icon grids, the ordered accounts In group
/// (reorder handles, Remove) and the Available accounts (Add, and the group they are in now), Delete for saved groups,
/// with Cancel and Save in the navigation bar. Save stays off until the group has a name and two accounts.
/// </summary>
public sealed class AccountGroupDetailsPageViewController(AccountGroupDetailsPageViewModel viewModel, IPictureStorageService pictures, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AccountGroupDetailsPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{


    public string? PageTitle => ViewModel.IsNewGroup || string.IsNullOrWhiteSpace(ViewModel.GroupName)
        ? Translator.AccountGroupDetailsPage_NewTitle
        : ViewModel.GroupName;

    private readonly List<WinoIconView> _iconChoices = [];

    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        Bind.Bind(vm, nameof(vm.IsNewGroup), s => s.IsNewGroup, _ => PageTitleChanged?.Invoke(this, EventArgs.Empty));
        Bind.Bind(vm, nameof(vm.GroupName), s => s.GroupName, _ => { if (!vm.IsNewGroup) PageTitleChanged?.Invoke(this, EventArgs.Empty); });

        BarButton(WinoIconGlyph.Save, Translator.Buttons_Save, vm.SaveCommand);

        var icon = SubPageRow(Translator.AccountGroupDetailsPage_IconHeader, null, BuildIconPage);
        Bind.Bind(vm, nameof(vm.SelectedIconGlyph), s => s.SelectedIconGlyph, glyph => icon.Value = glyph.ToString());
        var color = new WinoSettingsRow(string.Empty) { Detail = ColorGrid() };
        AddSection(null, null,
            Bind.TextRow(vm, Translator.AccountGroupDetailsPage_NamePlaceholder, nameof(vm.GroupName), s => s.GroupName, (s, value) => s.GroupName = value,
                Translator.AccountGroupDetailsPage_NamePlaceholder),
            icon,
            color);

        AddSection(null, Translator.Mobile_AccountGroup_Footer,
            Bind.SwitchRow(vm, Translator.AccountGroupDetailsPage_CombineFoldersHeader, nameof(vm.CombineFolders), s => s.CombineFolders, (s, value) => s.CombineFolders = value));

        var members = AddSection(Translator.Mobile_AccountGroup_InGroup, null);
        Bind.Collection(vm.MemberEntries, () => RebuildEntries(members, vm.MemberEntries, member: true));
        Bind.Bind(vm, nameof(vm.IsMemberMissing), s => s.IsMemberMissing, missing => members.Footer = missing ? Translator.AccountGroupDetailsPage_MemberRequired : null);

        var available = AddSection(Translator.Buttons_Add, null);
        Bind.Collection(vm.AvailableEntries, () => RebuildEntries(available, vm.AvailableEntries, member: false));

        var delete = AddSection(null, null, CommandRow(Translator.ToDoPage_DeleteGroup, vm.DeleteGroupCommand, destructive: true));
        Bind.Visible(delete, vm, nameof(vm.IsExistingGroup), s => s.IsExistingGroup);
    }

    /// <summary>The icon page: the glyph grid, the current icon checked.</summary>
    private void BuildIconPage()
    {
        AddSection(null, null, new WinoSettingsRow(string.Empty) { Detail = IconGrid() });
    }

    /// <summary>One row per member or available account: the address under the name, and Remove or Add at the trailing edge.</summary>
    private void RebuildEntries(WinoSettingsGroup group, IEnumerable<AccountGroupEntryViewModel> entries, bool member)
    {
        var list = entries.ToList();
        group.Clear();
        foreach (var entry in list)
        {
            var row = new WinoSettingsRow(entry.Title, new WinoAccountIconView(32) { Account = MailAccountIconInfoFactory.Create(entry.Account, pictures) })
            {
                Subtitle = !member && entry.IsInOtherGroup ? entry.OtherGroupText : entry.Description,
            };
            var action = new SettingsPillButton(member ? Translator.Buttons_Remove : Translator.Buttons_Add, WinoIconGlyph.None);
            WinoAccessibility.Label(action, member ? entry.RemoveAutomationName : entry.AddAutomationName);
            action.PrimaryActionTriggered += (_, _) => Execute(member ? ViewModel.RemoveMemberCommand : ViewModel.AddMemberCommand, entry);
            row.Trailing = action;
            group.Add(row);
        }
        group.Hidden = list.Count == 0;
    }

    private static WinoSurfaceView Surface(UIView content, double padding)
    {
        var surface = new WinoSurfaceView
        {
            Fill = WinoSettingsStyle.GroupFill,
            Stroke = WinoSettingsStyle.CardStroke,
            CornerRadius = WinoSettingsStyle.CardRadius,
            ClipsToBounds = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Fill(content, surface, padding, padding, padding, padding);
        return surface;
    }

    /// <summary>The group's icon in its color, then the name field.</summary>
    private UIView NameRow()
    {
        var vm = ViewModel;
        var preview = new WinoIconView(vm.SelectedIconGlyph, 22) { Colorful = false };
        WinoLayout.Size(preview, 28, 28);
        preview.IsAccessibilityElement = false;
        Bind.Bind(vm, nameof(vm.SelectedIconGlyph), s => s.SelectedIconGlyph, glyph => preview.Icon = glyph);
        Bind.Bind(vm, nameof(vm.SelectedColorKey), s => s.SelectedColorKey, key => preview.Tint = WinoStyle.AccountGroupColor(key) ?? WinoStyle.PrimaryText);

        var field = Bind.TextField(vm, nameof(vm.GroupName), s => s.GroupName, (s, value) => s.GroupName = value, Translator.AccountGroupDetailsPage_NamePlaceholder, 0);
        field.BorderStyle = UITextBorderStyle.None;
        field.ReturnKeyType = UIReturnKeyType.Done;
        field.AutocapitalizationType = UITextAutocapitalizationType.Words;
        field.ShouldReturn = textField => { textField.ResignFirstResponder(); return true; };
        WinoAccessibility.Label(field, Translator.AccountGroupDetailsPage_NameHeader);
        field.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        WinoLayout.Priorities(field, UILayoutConstraintAxis.Horizontal, 1, 250);

        var row = WinoLayout.HStack(12, preview, field);
        row.Alignment = UIStackViewAlignment.Center;
        var surface = new WinoSurfaceView
        {
            Fill = WinoSettingsStyle.GroupFill,
            Stroke = WinoSettingsStyle.CardStroke,
            CornerRadius = WinoSettingsStyle.CardRadius,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Fill(row, surface, 4, WinoSettingsStyle.CardPadding, 4, WinoSettingsStyle.CardPadding);
        return surface;
    }

    /// <summary>"Aa" in each group color, Default first (Windows AccountGroupColorTemplate).</summary>
    private UIView ColorGrid()
    {
        var vm = ViewModel;
        var grid = new ChoiceGrid();
        WinoAccessibility.Label(grid, Translator.AccountGroupDetailsPage_ColorHeader);
        foreach (var option in vm.ColorOptions)
        {
            var sample = WinoStyle.Label("Aa", WinoStyle.Fixed(16, UIFontWeight.Semibold), WinoStyle.AccountGroupColor(option.Key) ?? WinoStyle.PrimaryText);
            sample.IsAccessibilityElement = false;
            grid.AddChoice(sample, option.DisplayName, () => vm.SelectedColorOption = option);
        }
        Bind.Bind(vm, nameof(vm.SelectedColorOption), s => s.SelectedColorOption, selected => grid.SelectedIndex = selected is null ? -1 : Array.IndexOf(vm.ColorOptions, selected));
        return grid;
    }

    /// <summary>The group icons, tinted with the selected color (Windows AccountGroupIconTemplate).</summary>
    private UIView IconGrid()
    {
        var vm = ViewModel;
        var grid = new ChoiceGrid();
        WinoAccessibility.Label(grid, Translator.AccountGroupDetailsPage_IconHeader);
        foreach (var option in vm.IconOptions)
        {
            var glyph = new WinoIconView(option.Glyph, 20) { Colorful = false };
            WinoLayout.Size(glyph, 22, 22);
            glyph.IsAccessibilityElement = false;
            _iconChoices.Add(glyph);
            grid.AddChoice(glyph, option.DisplayName, () => vm.SelectedIconOption = option);
        }
        Bind.Bind(vm, nameof(vm.SelectedIconOption), s => s.SelectedIconOption, selected => grid.SelectedIndex = selected is null ? -1 : Array.IndexOf(vm.IconOptions, selected));
        Bind.Bind(vm, nameof(vm.SelectedColorKey), s => s.SelectedColorKey, key =>
        {
            var tint = WinoStyle.AccountGroupColor(key) ?? WinoStyle.PrimaryText;
            foreach (var choice in _iconChoices) choice.Tint = tint;
        });
        return grid;
    }

    /// <summary>Members reorder inside their own list; Add and Remove move rows between the two lists.</summary>
    private void Execute(ICommand command, object parameter)
    {
        try
        {
            if (command.CanExecute(parameter)) command.Execute(parameter);
        }
        catch (Exception exception) { ReportError(exception); }
    }

    /// <summary>
    /// A wrapping grid of 44pt choice tiles with single selection (the Windows GridView of the color and icon cards).
    /// With <c>preferredRows</c>, the tiles shrink (to 38pt at least) and the gaps tighten so they fit in that many rows
    /// when the width allows; a narrower grid wraps at full size.
    /// </summary>
    internal sealed class ChoiceGrid : UIView
    {
        private const double TileSize = 44;
        private const double MinimumTileSize = 38;
        private const double Spacing = 8;
        private const double TightSpacing = 3;
        private readonly int _preferredRows;
        private readonly List<ChoiceTile> _tiles = [];
        private (int Rows, double Tile) _laidOut = (-1, 0);

        public ChoiceGrid(int preferredRows = 0)
        {
            _preferredRows = preferredRows;
            TranslatesAutoresizingMaskIntoConstraints = false;
        }

        public void AddChoice(UIView content, string name, Action selected)
        {
            var tile = new ChoiceTile(content, name, selected);
            _tiles.Add(tile);
            AddSubview(tile);
            InvalidateIntrinsicContentSize();
            SetNeedsLayout();
        }

        public int SelectedIndex
        {
            set
            {
                for (int index = 0; index < _tiles.Count; index++) _tiles[index].IsSelected = index == value;
            }
        }

        /// <summary>The columns, tile size and least gap for <paramref name="width"/>.</summary>
        private (int Columns, double Tile, double Gap) Measure(double width)
        {
            int columns = Math.Max(1, (int)((Math.Max(TileSize, width) + Spacing) / (TileSize + Spacing)));
            if (_preferredRows > 0 && _tiles.Count > 0 && Rows(columns) > _preferredRows)
            {
                int wanted = (int)Math.Ceiling(_tiles.Count / (double)_preferredRows);
                double tile = Math.Min(TileSize, Math.Floor((width - (wanted - 1) * TightSpacing) / wanted));
                if (tile >= MinimumTileSize) return (wanted, tile, TightSpacing);
            }
            return (columns, TileSize, Spacing);
        }

        private int Rows(int columns) => Math.Max(1, (int)Math.Ceiling(_tiles.Count / (double)columns));

        public override CGSize IntrinsicContentSize
        {
            get
            {
                var (columns, tile, _) = Measure(Bounds.Width > 0 ? Bounds.Width : 6 * (TileSize + Spacing));
                var rows = Rows(columns);
                return new CGSize(NoIntrinsicMetric, (nfloat)(rows * tile + (rows - 1) * Spacing));
            }
        }

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();
            var (columns, tile, least) = Measure(Bounds.Width);
            // Spread the leftover width between the columns so the grid fills the surface edge to edge.
            var gap = columns > 1 ? Math.Max(least, (Bounds.Width - columns * tile) / (columns - 1)) : 0;
            for (int index = 0; index < _tiles.Count; index++)
            {
                int row = index / columns, column = index % columns;
                _tiles[index].Frame = new CGRect(column * (tile + gap), row * (tile + Spacing), tile, tile);
            }
            var laidOut = (Rows(columns), tile);
            if (laidOut == _laidOut) return;
            _laidOut = laidOut;
            InvalidateIntrinsicContentSize();
        }
    }

    private sealed class ChoiceTile : WinoPressableView
    {
        private readonly Action _selected;
        private bool _isSelected;

        public ChoiceTile(UIView content, string name, Action selected)
        {
            _selected = selected;
            // The grid places tiles by frame.
            TranslatesAutoresizingMaskIntoConstraints = true;
            CornerRadius = 8;
            AccessibilityLabel = name;
            AddSubview(content);
            content.TranslatesAutoresizingMaskIntoConstraints = false;
            NSLayoutConstraint.ActivateConstraints([content.CenterXAnchor.ConstraintEqualTo(CenterXAnchor), content.CenterYAnchor.ConstraintEqualTo(CenterYAnchor)]);
            Apply();
        }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                AccessibilityTraits = value ? AccessibilityTraits | UIAccessibilityTrait.Selected : AccessibilityTraits & ~UIAccessibilityTrait.Selected;
                Apply();
            }
        }

        protected override void OnActivated() => _selected();

        private void Apply()
        {
            Fill = _isSelected ? WinoSettingsStyle.SelectedFill : WinoSettingsStyle.SubtleFill;
            Stroke = _isSelected ? WinoStyle.Accent : WinoSettingsStyle.CardStroke;
            StrokeWidth = _isSelected ? 2 : 1;
        }
    }
}
