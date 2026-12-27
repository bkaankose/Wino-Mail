using System.Collections.ObjectModel;
using System.Windows.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.Mcp;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Settings › General › MCP Server (Windows McpServerPage): the switch or Get Plus, what AI apps may do, the accounts
/// they see, the connected apps with "Connect an app", and the changes they made since Wino started.
/// </summary>
internal sealed class McpServerPage(McpServerPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<McpServerPageViewModel>(viewModel, services), ISettingsPageTitleSource
{
    private Gtk.Button? _connect;

#if DEBUG
    internal static McpServerPage? DebugCurrent { get; private set; }

    internal McpServerPageViewModel DebugViewModel => ViewModel;

    internal void DebugOpenConnectMenu() => ShowConnectMenu();
#endif

    public string? PageTitle => Translator.McpServer_Title;

    public string? PageDescription => Translator.McpServer_Description;

    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var error = new WinoInfoBar(WinoInfoBarSeverity.Error) { IsClosable = false };
        Settings.Own(error);
        var errorGroup = Adw.PreferencesGroup.New();
        errorGroup.Add(error.Root);
        Settings.Bind(vm, nameof(vm.ErrorText), static s => s.ErrorText, value => error.Message = value);
        Settings.Visible(errorGroup, vm, nameof(vm.HasError), static s => s.HasError);

        AddGroup(null, EnableRow());
        Page.Page.Add(errorGroup);

        // A combo row cuts its value off next to a subtitle, so the choice is a drop-down with its own width.
        var access = WinoSettingsRows.Action(Translator.McpServer_Access_Title, null, WinoIconGlyph.Shield);
        var choice = WinoSettingsRows.Suffix(access, Settings.ChoiceSuffix(vm, Translator.McpServer_Access_Title,
            [Translator.McpServer_Access_Read, Translator.McpServer_Access_Change],
            nameof(vm.AccessIndex), static s => s.AccessIndex, static (s, value) => s.AccessIndex = value));
        access.SetActivatableWidget(choice);
        Settings.Subtitle(access, vm, nameof(vm.AccessDescription), static s => s.AccessDescription);

        AddGroup(null, WhenConfigurable(access), WhenConfigurable(AccountsRow()));
        AddGroup(null, WhenConfigurable(AppsRow()), WhenConfigurable(RecentChangesRow()));
#if DEBUG
        DebugCurrent = this;
#endif
    }

#if DEBUG
    protected override Task DeactivateAsync()
    {
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
        return base.DeactivateAsync();
    }
#endif

    private TWidget WhenConfigurable<TWidget>(TWidget widget) where TWidget : Gtk.Widget
        => Settings.Enabled(widget, ViewModel, nameof(ViewModel.CanConfigure), static s => s.CanConfigure);

    private Adw.ActionRow EnableRow()
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(Translator.McpServer_Enable_Title, Translator.McpServer_Enable_Description, WinoIconGlyph.Link);
        var toggle = Settings.SwitchSuffix(vm, Translator.McpServer_Enable_Title, nameof(vm.IsEnabled), static s => s.IsEnabled, static (s, value) => s.IsEnabled = value);
        WinoSettingsRows.Suffix(row, Settings.Visible(toggle, vm, nameof(vm.HasPlan), static s => s.HasPlan));
        row.SetActivatableWidget(toggle);
        var plus = Settings.Button(Translator.McpServer_GetPlus, vm.GetPlusCommand, suggested: true);
        WinoSettingsRows.Suffix(row, Settings.Visible(plus, vm, nameof(vm.IsPlanMissing), static s => s.IsPlanMissing));
        return row;
    }

    private Adw.ExpanderRow AccountsRow()
    {
        var root = WinoSettingsRows.Expander(Translator.McpServer_Accounts_Title, null, WinoIconGlyph.Mail, true);
        Items(root, ViewModel.Accounts, static (binder, account) =>
        {
            var row = WinoSettingsRows.Action(account.Name, account.Address);
            var toggle = binder.SwitchSuffix(account, $"{account.Name}, {account.Address}", nameof(account.IsShared), static a => a.IsShared, static (a, value) => a.IsShared = value);
            WinoSettingsRows.Suffix(row, toggle);
            row.SetActivatableWidget(toggle);
            return row;
        });
        return root;
    }

    private Adw.ExpanderRow AppsRow()
    {
        var vm = ViewModel;
        var root = WinoSettingsRows.Expander(Translator.McpServer_Apps_Title, null, WinoIconGlyph.Desktop, true);

        var connect = _connect = Settings.Button(Translator.McpServer_Connect, ShowConnectMenu, icon: WinoIconGlyph.Add);
        WinoA11y.HasPopup(connect);
        WinoSettingsRows.Suffix(root, connect);

        root.AddRow(EmptyRow(Translator.McpServer_Apps_Empty, nameof(vm.HasNoApps), static s => s.HasNoApps));
        Items(root, vm.Apps, (binder, app) =>
        {
            var row = WinoSettingsRows.Action(app.Name);
            var remove = binder.Button(Translator.McpServer_Remove, vm.RemoveAppCommand, () => app);
            WinoA11y.Rename(remove, app.RemoveAccessibleName);
            WinoSettingsRows.Suffix(row, remove);
            return row;
        });
        return root;
    }

    private Adw.ExpanderRow RecentChangesRow()
    {
        var vm = ViewModel;
        var root = WinoSettingsRows.Expander(Translator.McpServer_RecentChanges_Title, null, WinoIconGlyph.History, false);
        root.AddRow(EmptyRow(Translator.McpServer_RecentChanges_Empty, nameof(vm.HasNoRecentChanges), static s => s.HasNoRecentChanges));
        Items(root, vm.RecentChanges, static (_, change) =>
        {
            var row = WinoSettingsRows.Action(change.Text, change.Detail);
            var time = Gtk.Label.New(change.Time);
            time.AddCssClass("dim-label");
            WinoSettingsRows.Suffix(row, time);
            return row;
        });
        return root;
    }

    private Adw.PreferencesRow EmptyRow(string text, string property, Func<McpServerPageViewModel, bool> read)
        => Settings.Visible(WinoSettingsRows.Custom(WinoSettingsRows.Caption(text), text), ViewModel, property, read);

    private void Items<TItem>(Adw.ExpanderRow root, ObservableCollection<TItem> items, Func<SettingsBinder, TItem, Adw.ActionRow> create)
    {
        var rows = new List<Adw.ActionRow>();
        SettingsBinder? shown = null;
        Settings.Collection(items, () =>
        {
            shown?.Scope.Dispose();
            foreach (var row in rows) root.Remove(row);
            rows.Clear();
            var binder = shown = Settings.Child();
            foreach (var item in items.ToList())
            {
                var row = create(binder, item);
                rows.Add(row);
                root.AddRow(row);
            }
        });
    }

    private void ShowConnectMenu()
    {
        if (IsReleased || _connect is not { } anchor) return;
        var vm = ViewModel;
        var menu = WinoMenus.Create()
            .Item(Translator.McpServer_Connect_ClaudeDesktop, () => Execute(vm.ConnectClaudeDesktopCommand))
            .Item(Translator.McpServer_Connect_ClaudeCode, () => Execute(vm.ConnectClaudeCodeCommand))
            .Item(Translator.McpServer_Connect_ChatGpt, () => Execute(vm.ConnectChatGptCommand))
            .Separator()
            .Item(Translator.McpServer_Connect_Other, () => Execute(vm.ConnectOtherAppCommand));
        ContextMenu.Show(anchor, menu.Build());
    }

    private static void Execute(ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }
}
