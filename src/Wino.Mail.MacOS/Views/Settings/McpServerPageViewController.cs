using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Mcp;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings › General › MCP Server (Windows McpServerPage): the switch or Get Plus, what AI apps can do, the accounts
/// they see, the connected apps with the Connect menu, and what they changed since Wino started.
/// </summary>
public sealed class McpServerPageViewController(McpServerPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<McpServerPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var toggle = Bind.Switch(vm, nameof(vm.IsEnabled), s => s.IsEnabled, (s, v) => s.IsEnabled = v, Translator.McpServer_Enable_Title);
        Bind.Visible(toggle, vm, nameof(vm.HasPlan), s => s.HasPlan);
        var getPlus = Bind.Button(Translator.McpServer_GetPlus, vm.GetPlusCommand, primary: true);
        Bind.Visible(getPlus, vm, nameof(vm.IsPlanMissing), s => s.IsPlanMissing);
        Add(Card(Translator.McpServer_Enable_Title, Translator.McpServer_Enable_Description, WinoIconGlyph.Link, Row(getPlus, toggle)));

        var error = InfoBar(WinoInfoBarSeverity.Error, null, null);
        Bind.Bind(vm, nameof(vm.ErrorText), s => s.ErrorText, text =>
        {
            error.Message = text;
            error.Hidden = string.IsNullOrEmpty(text);
        });
        Add(error);

        var access = Bind.PopUp(vm, [Translator.McpServer_Access_Read, Translator.McpServer_Access_Change], nameof(vm.AccessIndex), s => s.AccessIndex, (s, v) => s.AccessIndex = v);
        WinoAccessibility.Label(access, Translator.McpServer_Access_Title);
        var accessCard = Card(Translator.McpServer_Access_Title, null, WinoIconGlyph.Shield, access);
        Bind.Bind(vm, nameof(vm.AccessDescription), s => s.AccessDescription, text => accessCard.Description = text.Length == 0 ? null : text);
        Bind.Enabled(Add(accessCard), vm, nameof(vm.CanConfigure), s => s.CanConfigure);

        AddList(Translator.McpServer_Accounts_Title, WinoIconGlyph.Mail, null, true, vm.Accounts, null, (rows, account) =>
        {
            var shared = rows.Switch(account, nameof(account.IsShared), s => s.IsShared, (s, v) => s.IsShared = v, account.Name);
            return Card(account.Name, account.Address, content: shared);
        });

        AddList(Translator.McpServer_Apps_Title, WinoIconGlyph.Desktop, ConnectMenu(), true, vm.Apps, Translator.McpServer_Apps_Empty, (rows, app) =>
        {
            var remove = rows.Button(Translator.McpServer_Remove, vm.RemoveAppCommand, () => app);
            WinoAccessibility.Label(remove, app.RemoveAccessibleName);
            return Card(app.Name, null, content: remove);
        });

        AddList(Translator.McpServer_RecentChanges_Title, WinoIconGlyph.History, null, false, vm.RecentChanges, Translator.McpServer_RecentChanges_Empty,
            (_, change) => Card(change.Text, change.Detail, content: Caption(change.Time)));
    }

    /// <summary>An expander with one row per item, or <paramref name="empty"/> when there is none.</summary>
    private void AddList<T>(string title, WinoIconGlyph icon, NSView? content, bool isExpanded, System.Collections.ObjectModel.ObservableCollection<T> items,
        string? empty, Func<SettingsBinder, T, NSView> createRow)
    {
        var vm = ViewModel;
        var expander = Add(new WinoSettingsExpander(title, null, icon, content, isExpanded));
        BindingScope? scope = null;
        Bind.Collection(items, () =>
        {
            scope?.Dispose();
            scope = Bindings.Own(new BindingScope());
            var rows = Bind.Child(scope);
            expander.Clear();
            foreach (var item in items) expander.Add(createRow(rows, item));
            if (items.Count == 0 && empty is not null) expander.Add(Caption(empty));
            expander.IsEnabled = vm.CanConfigure;
        });
        Bind.Enabled(expander, vm, nameof(vm.CanConfigure), s => s.CanConfigure);
    }

    private NSPopUpButton ConnectMenu()
    {
        var vm = ViewModel;
        System.Windows.Input.ICommand[] commands = [vm.ConnectClaudeDesktopCommand, vm.ConnectClaudeCodeCommand, vm.ConnectChatGptCommand, vm.ConnectOtherAppCommand];
        var menu = new NSPopUpButton { PullsDown = true, TranslatesAutoresizingMaskIntoConstraints = false };
        // The first item of a pull-down button is its title.
        menu.AddItems([Translator.McpServer_Connect, Translator.McpServer_Connect_ClaudeDesktop, Translator.McpServer_Connect_ClaudeCode,
            Translator.McpServer_Connect_ChatGpt, Translator.McpServer_Connect_Other]);
        Bind.OnActivated(menu, () =>
        {
            var index = (int)menu.IndexOfSelectedItem - 1;
            if (index >= 0 && commands[index].CanExecute(null)) commands[index].Execute(null);
        });
        return menu;
    }
}
