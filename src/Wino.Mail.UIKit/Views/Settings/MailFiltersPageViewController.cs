using CoreGraphics;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Mail filters of one account (Mac MailFiltersPageViewController, Windows MailFiltersPage): New filter and Refresh
/// provider rules as navigation bar buttons, the Gmail and provider-connect info bars, then the rules grouped as "Wino on this device" and the
/// provider's rules. Each card shows the rule's natural-language summary and a meta line (manager · source folder ·
/// status) with the enable switch; Move up, Move down, Edit, Duplicate and Delete sit in a 44pt button row under the
/// text at phone width. Navigation parameter: the account id.
/// </summary>
public sealed class MailFiltersPageViewController(MailFiltersPageViewModel viewModel, IFolderService folderService, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<MailFiltersPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private readonly WinoSettingsGroup _localGroup = new();
    private readonly WinoSettingsGroup _providerGroup = new();
    private IReadOnlyDictionary<string, string> _folderNames = new Dictionary<string, string>();
    private UIView? _footer;
    private BindingScope? _rowScope;
    private bool _rebuildQueued;

    public string? PageTitle => Translator.MailFilters_Title;
    /// <summary>The title is fixed.</summary>
    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var create = BarButton(WinoIconGlyph.Add, Translator.MailFilters_NewFilter, vm.CreateFilter);
        create.AccessibilityHint = Translator.MailFilters_NewFilterDescription;
        var refresh = BarButton(WinoIconGlyph.ArrowClockwise, Translator.MailFilters_Refresh, () => Run(vm.LoadAsync(vm.Account?.Id ?? Guid.Empty)));
        var spinner = new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium) { HidesWhenStopped = true };
        var busy = BarItem(spinner, Translator.MailFilters_Refresh);
        void UpdateRefresh()
        {
            var connected = vm.IsProviderFiltersConnectedVisible;
            SetBarItemVisible(refresh, connected && !vm.IsBusy);
            SetBarItemVisible(busy, connected && vm.IsBusy);
            if (vm.IsBusy) spinner.StartAnimating(); else spinner.StopAnimating();
        }
        Bind.Bind(vm, nameof(vm.IsProviderFiltersConnectedVisible), s => s.IsProviderFiltersConnectedVisible, _ => UpdateRefresh());
        Bind.Bind(vm, nameof(vm.IsBusy), s => s.IsBusy, _ => UpdateRefresh());
        UpdateRefresh();

        var gmail = Banner(WinoSettingsBannerTone.Info, Translator.MailFilters_GmailProviderUnavailableDescription);
        Bind.Visible(gmail, vm, nameof(vm.IsGmailAccount), s => s.IsGmailAccount);

        var connect = Banner(WinoSettingsBannerTone.Info, vm.ProviderFiltersConnectDescription);
        Bind.Bind(vm, nameof(vm.ProviderFiltersConnectDescription), s => s.ProviderFiltersConnectDescription, text => connect.Message = text);
        Bind.Visible(connect, vm, nameof(vm.IsProviderFiltersConnectVisible), s => s.IsProviderFiltersConnectVisible);

        var empty = AddSection(null, null, new WinoSettingsRow(Translator.Mobile_Filters_Empty));
        Bind.Visible(empty, vm, nameof(vm.IsEmpty), s => s.IsEmpty);

        _localGroup.Title = Translator.Mobile_Filters_OnDevice;
        _localGroup.Footer = Translator.Mobile_Filters_Footer;
        _providerGroup.Title = Translator.Mobile_Filters_OutlookRules;
        Add(_localGroup);
        Add(_providerGroup);

        var refreshRow = ActionRowFor(Translator.Mobile_Filters_RefreshRules, () => Run(vm.LoadAsync(vm.Account?.Id ?? Guid.Empty)));
        var footer = AddSection(null, null, refreshRow);
        Bind.Visible(footer, vm, nameof(vm.IsProviderFiltersConnectedVisible), s => s.IsProviderFiltersConnectedVisible);
        _footer = footer;

        Bind.Collection(vm.Filters, QueueRebuild);
        Bind.Bind(vm, nameof(vm.Account), s => s.Account, _ => QueueRebuild());
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        await base.InitializeAsync(mode, parameter);
        var accountId = parameter switch
        {
            Guid guid => guid,
            string text when Guid.TryParse(text, out var parsed) => parsed,
            _ => Guid.Empty
        };
        if (accountId != Guid.Empty) await LoadFolderNamesAsync(accountId);
        await ViewModel.LoadAsync(parameter);
    }

    /// <summary>Folder names by remote id, so Move actions in the summaries name their destination.</summary>
    private async Task LoadFolderNamesAsync(Guid accountId)
    {
        try
        {
            var folders = await folderService.GetFoldersAsync(accountId).ConfigureAwait(false);
            _folderNames = folders
                .Where(folder => !string.IsNullOrWhiteSpace(folder.RemoteFolderId))
                .GroupBy(folder => folder.RemoteFolderId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().ResolvedDisplayName, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception exception) { ReportError(exception); }
    }

    /// <summary>MailFilters_EmptyTitle / EmptyDescription with the Filter glyph; the bar's "+" creates the first filter.</summary>
    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        BeginInvokeOnMainThread(() =>
        {
            _rebuildQueued = false;
            Rebuild();
        });
    }

    private void Rebuild()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_rowScope);
        _localGroup.Clear();
        _providerGroup.Clear();
        var filters = ViewModel.Filters.ToList();
        var local = filters.Where(filter => !filter.IsProviderManaged).ToList();
        var provider = filters.Where(filter => filter.IsProviderManaged).ToList();
        for (int index = 0; index < local.Count; index++) _localGroup.Add(FilterRow(rows, local[index], index, local.Count));
        for (int index = 0; index < provider.Count; index++) _providerGroup.Add(FilterRow(rows, provider[index], index, provider.Count));
        _localGroup.Hidden = local.Count == 0;
        _providerGroup.Hidden = provider.Count == 0;
    }

    private string ProviderName() => ViewModel.Account?.ProviderType == MailProviderType.Outlook ? "Outlook" : "Gmail";

    /// <summary>
    /// One rule card: the Devices / Cloud glyph, name, summary and the meta line (critical with a warning glyph when the
    /// rule needs attention) beside the switch, then the five 44pt icon buttons.
    /// </summary>
    /// <summary>A filter: its name, the pattern as the second line, and On or Off as its value. A tap opens the editor; a long press moves, duplicates or deletes it.</summary>
    private WinoSettingsRow FilterRow(SettingsBinder rows, MailFilterListItemViewModel item, int index, int count)
    {
        var filter = item.Filter;
        var row = new WinoSettingsRow(filter.Name ?? string.Empty)
        {
            Subtitle = MailFilterDisplay.GetSummary(filter, _folderNames, item.Summary),
            Accessory = WinoSettingsAccessory.Chevron,
            Activates = item.CanEdit,
            IsRowEnabled = item.CanEdit,
        };
        row.Value = filter.IsEnabled ? Translator.Mobile_Settings_Value_On : Translator.Mobile_Settings_Value_Off;
        row.Activated += (_, _) => ViewModel.EditFilter(item);
        var menu = new FilterMenuDelegate(
            canMoveUp: item.CanReorder && index > 0,
            canMoveDown: item.CanReorder && index < count - 1,
            moveUp: () => Run(ViewModel.MoveFilterAsync(item, -1)),
            moveDown: () => Run(ViewModel.MoveFilterAsync(item, 1)),
            duplicate: () => ViewModel.DuplicateFilter(item),
            delete: () => Run(ViewModel.DeleteFilterAsync(item)),
            titles: (Translator.MailFilters_MoveUp, Translator.MailFilters_MoveDown, Translator.MailFilters_Duplicate, Translator.Buttons_Delete));
        row.AddInteraction(new UIContextMenuInteraction(menu));
        return row;
    }

    /// <summary>The long-press menu of a filter row.</summary>
    private sealed class FilterMenuDelegate(bool canMoveUp, bool canMoveDown, Action moveUp, Action moveDown, Action duplicate, Action delete,
        (string Up, string Down, string Duplicate, string Delete) titles) : UIContextMenuInteractionDelegate
    {
        public override UIContextMenuConfiguration? GetConfigurationForMenu(UIContextMenuInteraction interaction, CGPoint location)
            => UIContextMenuConfiguration.Create(null, null, _ =>
            {
                var elements = new List<UIMenuElement>();
                if (canMoveUp) elements.Add(UIAction.Create(titles.Up, WinoIcons.Image(WinoIconGlyph.ChevronUp, 17), null, _ => moveUp()));
                if (canMoveDown) elements.Add(UIAction.Create(titles.Down, WinoIcons.Image(WinoIconGlyph.ChevronDown, 17), null, _ => moveDown()));
                elements.Add(UIAction.Create(titles.Duplicate, WinoIcons.Image(WinoIconGlyph.Copy, 17), null, _ => duplicate()));
                var deleteAction = UIAction.Create(titles.Delete, WinoIcons.Image(WinoIconGlyph.Delete, 17, WinoStyle.Critical), null, _ => delete());
                deleteAction.Attributes = UIMenuElementAttributes.Destructive;
                elements.Add(deleteAction);
                return UIMenu.Create([.. elements]);
            });
    }

    private static string ActionLabel(string action, string name) => string.IsNullOrEmpty(name) ? action : $"{action}: {name}";

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }
}
