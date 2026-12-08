using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Views.Settings.Accounts;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// The editor's account picker (Windows VirtualFolderEditorPage account ItemsView and VirtualFolderAccountChoice): a
/// wrapping row of check tiles (chip-like: each as wide as its text, up to the full width), "All accounts" first with a generic icon, then one tile per account with its picture,
/// name and address like the account menu row. Picking "All accounts" clears the single accounts; picking an account
/// while "All accounts" is on turns it off. The tiles show the ViewModel's choice; taps made while that choice is being
/// applied are ignored.
/// </summary>
public sealed partial class VirtualFolderEditorPageFragment
{
    private WinoFlowView? _accountTiles;
    private readonly List<(VirtualFolderAccountOption? Option, VirtualFolderTile Tile)> _accountChoices = [];
    private bool _isApplyingAccountSelection;

    /// <summary>"Accounts" and the tiles.</summary>
    private View AccountsBlock()
    {
        var vm = VM;
        var label = Text(Translator.VirtualFolderEditor_Accounts, WinoTextStyle.BodyStrong, maxLines: 1);
        AndroidX.Core.View.ViewCompat.SetAccessibilityHeading(label, true);
        // Tiles keep their own width (like chips) and wrap to the next line when the line is full.
        _accountTiles = new WinoFlowView(Ctx)
        {
            Spacing = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_s),
            LineSpacing = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_s),
            ContentDescription = Translator.VirtualFolderEditor_Accounts
        };
        var block = Stack(Resource.Dimension.wino_space_s, label, _accountTiles);
        WinoTokens.Pad(block, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_m, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_m);
        Bind.Collection(vm.Accounts, RebuildAccounts);
        Bind.Bind(vm, nameof(vm.IsAllAccounts), s => s.IsAllAccounts, _ => ApplyAccountSelection());
        return block;
    }

    private void RebuildAccounts()
    {
        if (_accountTiles is null) return;
        _accountScope?.Dispose();
        _accountScope = new BindingScope();
        var rows = Bind.Child(_accountScope);
        _isApplyingAccountSelection = true;
        try
        {
            _accountTiles.RemoveAllViews();
            _accountChoices.Clear();
            AddAccountTile(null, rows);
            foreach (var option in VM.Accounts.ToList())
            {
                AddAccountTile(option, rows);
                rows.Bind(option, nameof(option.IsChecked), s => s.IsChecked, _ => ApplyAccountSelection());
            }
        }
        finally
        {
            _isApplyingAccountSelection = false;
        }
        ApplyAccountSelection();
    }

    private void AddAccountTile(VirtualFolderAccountOption? option, SettingsBinder rows)
    {
        var content = AccountSettingsParts.HRow(Ctx);
        int avatarSize = WinoTokens.Px(Ctx, Resource.Dimension.wino_vf_account_avatar);
        if (option is null)
        {
            var circle = new GradientDrawable();
            circle.SetShape(ShapeType.Oval);
            circle.SetColor(WinoColors.PrimaryContainer(Ctx));
            var icon = new FrameLayout(Ctx) { Background = circle, ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants };
            icon.AddView(AccountSettingsParts.Glyph(Ctx, WinoIconGlyph.People, Resource.Dimension.wino_glyph_s, WinoColors.OnPrimaryContainer(Ctx), colorful: false),
                new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));
            content.AddView(icon, new LinearLayout.LayoutParams(avatarSize, avatarSize));
        }
        else
        {
            var avatar = new WinoAccountIconView(Ctx) { Size = WinoTokens.Dp(Ctx, Resource.Dimension.wino_vf_account_avatar), DisplayName = option.Name };
            var pictures = MainApplication.Services?.GetService<IPictureStorageService>();
            avatar.Account = pictures is null
                ? MailAccountIconInfoFactory.CreateProviderFallback(option.Account.ProviderType, option.Account.SpecialImapProvider)
                : MailAccountIconInfoFactory.Create(option.Account, pictures);
            content.AddView(avatar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        }

        var name = option?.Name ?? Translator.VirtualFolderEditor_AllAccounts;
        var address = option?.Address ?? string.Empty;
        var texts = AccountSettingsParts.VColumn(Ctx);
        var title = Text(name, WinoTextStyle.Body, maxLines: 1);
        title.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        texts.AddView(title);
        if (option is not null && !string.IsNullOrWhiteSpace(address) && address != name)
        {
            var subtitle = Text(address, WinoTextStyle.Caption, maxLines: 1);
            subtitle.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
            subtitle.SetTextColor(WinoColors.SecondaryText(Ctx));
            texts.AddView(subtitle);
        }
        content.AddView(texts, AccountSettingsParts.RowItem(Ctx, weight: 1, marginStart: Resource.Dimension.wino_space_sm));

        var tile = new VirtualFolderTile(Ctx, content, checkable: true)
        {
            ContentDescription = option is null || string.IsNullOrEmpty(address) || address == name ? name : $"{name}, {address}"
        };
        rows.Views.Click(tile, () => AccountTileToggled(option));
        // Every tile is as tall as an account tile with its address, so the lines stay even.
        tile.SetMinimumHeight(WinoTokens.Px(Ctx, Resource.Dimension.wino_vf_account_tile_min_height));
        _accountTiles!.AddView(tile, new ViewGroup.MarginLayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        _accountChoices.Add((option, tile));
    }

    /// <summary>Shows the ViewModel's account choice: "All accounts" alone, or the checked accounts.</summary>
    private void ApplyAccountSelection()
    {
        if (_isApplyingAccountSelection) return;
        _isApplyingAccountSelection = true;
        try
        {
            bool all = VM.IsAllAccounts;
            foreach (var (option, tile) in _accountChoices)
                tile.IsChecked = option is null ? all : !all && option.IsChecked;
        }
        finally
        {
            _isApplyingAccountSelection = false;
        }
    }

    /// <summary>
    /// A tile was tapped (Windows AccountsSelectionChanged): "All accounts" on clears the single accounts, off leaves no
    /// account chosen; an account while "All accounts" is on becomes the only one, otherwise it toggles.
    /// </summary>
    private void AccountTileToggled(VirtualFolderAccountOption? tapped)
    {
        if (_isApplyingAccountSelection) return;
        var vm = VM;
        _isApplyingAccountSelection = true;
        try
        {
            if (tapped is null)
            {
                if (vm.IsAllAccounts)
                {
                    vm.IsAllAccounts = false;
                }
                else
                {
                    vm.IsAllAccounts = true;
                    foreach (var option in vm.Accounts) option.IsChecked = false;
                }
            }
            else if (vm.IsAllAccounts)
            {
                vm.IsAllAccounts = false;
                foreach (var option in vm.Accounts) option.IsChecked = ReferenceEquals(option, tapped);
            }
            else
            {
                tapped.IsChecked = !tapped.IsChecked;
            }
        }
        finally
        {
            _isApplyingAccountSelection = false;
        }
        ApplyAccountSelection();
    }
}
