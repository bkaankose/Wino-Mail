using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

// The account picker of the Sources card (Windows VirtualFolderEditorPage.xaml.cs): a wrapping grid of toggle tiles,
// "All accounts" first, then one tile per account with its picture, name and address like the sidebar account row.
// Picking "All accounts" clears the single accounts; picking an account turns "All accounts" off. The tiles only show
// the ViewModel's state, and toggles made while that state is applied are ignored.
internal sealed partial class VirtualFolderEditorPage
{
    private Gtk.FlowBox? _accountTiles;
    private SettingsBinder? _accountTileScope;
    private readonly List<(Gtk.ToggleButton Tile, VirtualFolderAccountOption? Option)> _tiles = [];
    private bool _applyingAccounts;

    private void BuildAccountTiles()
    {
        var group = Page.AddGroup(Translator.VirtualFolderEditor_Sources, Translator.VirtualFolderEditor_SourcesDescription);
        group.HidesWhenEmpty = false;
        var heading = Gtk.Label.New(Translator.VirtualFolderEditor_Accounts);
        heading.AddCssClass("heading");
        heading.SetXalign(0);
        heading.SetMarginBottom(8);
        var flow = _accountTiles = Gtk.FlowBox.New();
        flow.SetSelectionMode(Gtk.SelectionMode.None);
        flow.SetHomogeneous(true);
        flow.SetMinChildrenPerLine(1);
        flow.SetMaxChildrenPerLine(3);
        flow.SetColumnSpacing(8);
        flow.SetRowSpacing(8);
        flow.SetValign(Gtk.Align.Start);
        WinoA11y.Label(flow, Translator.VirtualFolderEditor_Accounts);
        group.Root.Add(heading);
        group.Root.Add(flow);
    }

    private void RebuildAccounts()
    {
        if (_accountTiles is not { } flow || IsReleased) return;
        _accountTileScope?.Scope.Dispose();
        flow.RemoveAll();
        _tiles.Clear();
        var scope = _accountTileScope = Settings.Child();
        AddTile(scope, flow, null);
        foreach (var option in ViewModel.Accounts.ToList())
        {
            AddTile(scope, flow, option);
            scope.Bind(option, nameof(option.IsChecked), static s => s.IsChecked, _ => ApplyAccountSelection());
        }
        ApplyAccountSelection();
    }

    private void AddTile(SettingsBinder scope, Gtk.FlowBox flow, VirtualFolderAccountOption? option)
    {
        var tile = Gtk.ToggleButton.New();
        tile.AddCssClass("wino-source-card");
        tile.AddCssClass("wino-account-tile");
        tile.SetHexpand(true);
        tile.SetSizeRequest(200, -1);

        var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        if (option is null)
        {
            var icon = WinoIcons.Label(WinoIconGlyph.People, 16);
            icon.AddCssClass("wino-account-tile-all");
            icon.SetSizeRequest(28, 28);
            icon.SetValign(Gtk.Align.Center);
            line.Append(icon);
        }
        else
        {
            var avatar = new WinoAccountIcon(28) { Account = MailAccountIconInfoFactory.Create(option.Account, _pictures) };
            avatar.Root.AccessibleRole = Gtk.AccessibleRole.Presentation;
            line.Append(avatar.Root);
        }

        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        text.SetValign(Gtk.Align.Center);
        text.SetHexpand(true);
        var name = Gtk.Label.New(option?.Name ?? Translator.VirtualFolderEditor_AllAccounts);
        name.SetXalign(0);
        name.SetEllipsize(Pango.EllipsizeMode.End);
        name.SetMaxWidthChars(1);
        name.SetHexpand(true);
        text.Append(name);
        var address = option is null || string.IsNullOrEmpty(option.Address) || option.Address == option.Name ? null : option.Address;
        if (address is not null)
        {
            var caption = Gtk.Label.New(address);
            caption.AddCssClass("caption");
            caption.AddCssClass("dim-label");
            caption.SetXalign(0);
            caption.SetEllipsize(Pango.EllipsizeMode.End);
            caption.SetMaxWidthChars(1);
            caption.SetHexpand(true);
            text.Append(caption);
        }
        line.Append(text);

        var check = WinoIcons.Label(WinoIconGlyph.Checkmark, 14);
        check.AddCssClass("wino-account-tile-check");
        check.SetValign(Gtk.Align.Center);
        check.AccessibleRole = Gtk.AccessibleRole.Presentation;
        line.Append(check);

        tile.SetChild(line);
        tile.SetTooltipText(address);
        WinoA11y.Label(tile, address is null ? name.GetText() : $"{name.GetText()}, {address}");
        scope.Own(GtkSignals.OnToggled(tile, () => TileToggled(option, tile.GetActive())));
        flow.Append(tile);
        // The tile is the focus stop, not the flow box's own child.
        if (tile.GetParent() is Gtk.FlowBoxChild child) child.SetFocusable(false);
        _tiles.Add((tile, option));
    }

    private void TileToggled(VirtualFolderAccountOption? option, bool active)
    {
        if (_applyingAccounts) return;
        _applyingAccounts = true;
        try
        {
            if (option is null && active)
            {
                ViewModel.IsAllAccounts = true;
                foreach (var account in ViewModel.Accounts) account.IsChecked = false;
            }
            else
            {
                // Keep the accounts that showed checked: under "All accounts" none did.
                var wasAll = ViewModel.IsAllAccounts;
                ViewModel.IsAllAccounts = false;
                if (wasAll)
                {
                    foreach (var account in ViewModel.Accounts) account.IsChecked = false;
                }
                if (option is not null) option.IsChecked = active;
            }
        }
        finally
        {
            _applyingAccounts = false;
        }
        ApplyAccountSelection();
    }

    /// <summary>Shows the ViewModel's account choice: "All accounts" alone, or the checked accounts.</summary>
    private void ApplyAccountSelection()
    {
        if (_applyingAccounts || IsReleased) return;
        _applyingAccounts = true;
        try
        {
            var all = ViewModel.IsAllAccounts;
            foreach (var (tile, option) in _tiles)
            {
                var selected = option is null ? all : !all && option.IsChecked;
                if (tile.GetActive() != selected) tile.SetActive(selected);
            }
        }
        finally
        {
            _applyingAccounts = false;
        }
    }

#if DEBUG
    internal string DebugAccountTiles()
        => string.Join(", ", _tiles.Select(static t => (t.Tile.GetActive() ? "*" : string.Empty) + (t.Option?.Name ?? "All accounts")));
#endif
}
