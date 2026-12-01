using System.Security.Cryptography.X509Certificates;
using System.Windows.Input;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Aliases of one account (design/pages.js "aliases"): one row per alias with "Primary" on its second line and the
/// actions menu at the trailing edge (copy, set primary, delete), the reply-to row, and Add and Sync in the bar.
/// </summary>
public sealed class AliasManagementPageViewController(AliasManagementPageViewModel viewModel, IClipboardService clipboard, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AliasManagementPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private readonly WinoSettingsGroup _aliases = new(null, Translator.Mobile_Aliases_Footer);
    private readonly WinoSettingsGroup _empty = new(null, Translator.Mobile_Aliases_Empty);
    private BindingScope? _rowScope;

    public string? PageTitle => Translator.SettingsManageAliases_Title;
    /// <summary>The title is fixed.</summary>
    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;
        BarButton(WinoIconGlyph.Add, Translator.Buttons_AddNewAlias, vm.AddNewAliasCommand);
        var sync = BarButton(WinoIconGlyph.Sync, Translator.Buttons_SyncAliases, vm.SyncAliasesCommand);
        Bind.Bind(vm, nameof(vm.CanSynchronizeAliases), s => s.CanSynchronizeAliases, visible => SetBarItemVisible(sync, visible));

        var error = Banner(WinoSettingsBannerTone.Warning, null);
        Bind.Bind(vm, nameof(vm.SynchronizationError), s => s.SynchronizationError, text => error.Message = string.IsNullOrEmpty(text) ? null : text);

        var loading = AddSection(null, null, new WinoSettingsRow(Translator.AccountAlias_Loading));
        Bind.Visible(loading, vm, nameof(vm.IsLoading), s => s.IsLoading);

        Add(_aliases);
        Bind.Bind(vm, nameof(vm.AccountAliases), s => s.AliasItems, Rebuild);

        Add(_empty);
        Bind.Visible(_empty, vm, nameof(vm.IsEmptyStateVisible), s => s.IsEmptyStateVisible);

        AddSection(null, null, InfoRow(Translator.AccountAlias_ReplyTo_Title, null));
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeAsync(mode, parameter);

    private void Rebuild(IReadOnlyList<AliasManagementItem>? items)
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        _aliases.Clear();

        foreach (var item in items ?? [])
        {
            var row = new WinoSettingsRow(item.AliasAddress)
            {
                Subtitle = item.IsPrimary ? Translator.Mobile_Aliases_Primary : null,
                Trailing = ActionsButton(item),
            };
            _aliases.Add(row);
        }
        _aliases.Hidden = _aliases.RowCount == 0;
    }

    /// <summary>A 44pt glyph button whose menu holds Copy address, Set primary and Delete (the Mac row buttons).</summary>
    private UIButton ActionsButton(AliasManagementItem item)
    {
        var elements = new List<UIMenuElement>
        {
            UIAction.Create(Translator.AccountAlias_CopyAddressAction, WinoIcons.Image(WinoIconGlyph.Copy, 17), null, _ => Run(CopyAddressAsync(item.AliasAddress)))
        };
        if (item.CanSetPrimary)
            elements.Add(UIAction.Create(Translator.AccountAlias_SetPrimaryAction, WinoIcons.Image(WinoIconGlyph.Star, 17), null, _ => Execute(ViewModel.SetAliasPrimaryCommand, item.Alias)));
        if (item.CanDelete)
        {
            var delete = UIAction.Create(Translator.AccountAlias_DeleteAction, WinoIcons.Image(WinoIconGlyph.Delete, 17, WinoStyle.Critical), null, _ => Execute(ViewModel.DeleteAliasCommand, item.Alias));
            delete.Attributes = UIMenuElementAttributes.Destructive;
            elements.Add(delete);
        }

        var button = new UIButton
        {
            ShowsMenuAsPrimaryAction = true,
            Menu = UIMenu.Create([.. elements]),
            TranslatesAutoresizingMaskIntoConstraints = false,
        };
        button.SetImage(WinoIcons.Image(WinoIconGlyph.More, 20, WinoStyle.SecondaryText), UIControlState.Normal);
        WinoAccessibility.Label(button, $"{Translator.More}, {item.AliasAddress}");
        WinoLayout.Size(button, WinoStyle.MinimumHitTarget, WinoStyle.MinimumHitTarget);
        return button;
    }

    private async Task CopyAddressAsync(string address)
        => (await clipboard.CopyTextAsync(address)).ThrowIfNotSucceeded();

    private void Execute(ICommand command, object? parameter)
    {
        try
        {
            if (command.CanExecute(parameter)) command.Execute(parameter);
        }
        catch (Exception exception) { ReportError(exception); }
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }
}
