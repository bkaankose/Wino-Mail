#nullable enable
using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Mcp;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.ViewModels.Mcp;

/// <summary>One account with its switch: AI apps see only the accounts that are on.</summary>
public sealed partial class McpAccountItem(IMcpServerSettings settings, Guid accountId, string name, string address) : ObservableObject
{
    public string Name { get; } = name;

    public string Address { get; } = address;

    public bool IsShared
    {
        get => settings.IsAccountShared(accountId);
        set
        {
            if (settings.IsAccountShared(accountId) == value)
                return;

            settings.SetAccountShared(accountId, value);
            OnPropertyChanged();
        }
    }
}

public sealed class McpConnectedAppItem(McpConnectedApp app)
{
    public Guid Id { get; } = app.Id;

    public string Name { get; } = app.Name;

    public string RemoveAccessibleName { get; } = string.Format(CultureInfo.CurrentCulture, Translator.McpServer_RemoveAccessibleName, app.Name);
}

public sealed class McpRecentChangeItem(McpActivityEntry entry)
{
    public string Text { get; } = entry.Text;

    public string Detail { get; } = entry.Detail;

    public string Time { get; } = entry.At.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
}

/// <summary>
/// Settings, General, MCP Server. It writes <see cref="IMcpServerSettings"/>; the server follows those settings itself.
/// </summary>
public sealed partial class McpServerPageViewModel(
    IMessenger messenger,
    IMcpServerSettings settings,
    IMcpServerController controller,
    IAccountService accounts,
    IClipboardService clipboard,
    IMailDialogService dialogs) : CoreBaseViewModel(messenger), IRecipient<ProEntitlementChanged>
{
    public ObservableCollection<McpAccountItem> Accounts { get; } = [];

    public ObservableCollection<McpConnectedAppItem> Apps { get; } = [];

    public ObservableCollection<McpRecentChangeItem> RecentChanges { get; } = [];

    /// <summary>False until the plan is known, so the page never shows the wrong control for a moment.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlanMissing), nameof(CanConfigure))]
    public partial bool HasPlan { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlanMissing))]
    public partial bool IsPlanKnown { get; set; }

    public bool IsPlanMissing => IsPlanKnown && !HasPlan;

    public bool CanConfigure => HasPlan && IsEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorText { get; set; } = string.Empty;

    public bool HasError => ErrorText.Length > 0;

    [ObservableProperty]
    public partial bool HasNoApps { get; set; }

    [ObservableProperty]
    public partial bool HasNoRecentChanges { get; set; }

    public bool IsEnabled
    {
        get => settings.IsEnabled;
        set
        {
            if (settings.IsEnabled == value)
                return;

            settings.IsEnabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanConfigure));
        }
    }

    /// <summary>0 is read only, 1 is read and make changes: the order of the page's choices.</summary>
    public int AccessIndex
    {
        get => settings.Access == McpServerAccess.ReadAndChange ? 1 : 0;
        set
        {
            if (value < 0 || value == AccessIndex)
                return;

            settings.Access = value == 1 ? McpServerAccess.ReadAndChange : McpServerAccess.ReadOnly;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AccessDescription));
        }
    }

    public string AccessDescription => AccessIndex == 1 ? Translator.McpServer_Access_Change_Description : string.Empty;

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        controller.StatusChanged += OnStatusChanged;
        controller.RecentChangesChanged += OnRecentChangesChanged;
        ShowStatus();
        ShowApps();
        ShowRecentChanges();
        await Task.WhenAll(LoadPlanAsync(), LoadAccountsAsync());
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);
        controller.StatusChanged -= OnStatusChanged;
        controller.RecentChangesChanged -= OnRecentChangesChanged;
    }

    public void Receive(ProEntitlementChanged message) => _ = LoadPlanAsync();

    protected override void RegisterRecipients() => Messenger.Register<ProEntitlementChanged>(this);

    protected override void UnregisterRecipients() => Messenger.Unregister<ProEntitlementChanged>(this);

    [RelayCommand]
    private void GetPlus() => Messenger.Send(new SettingsRootNavigationRequested(WinoPage.WinoAccountManagementPage));

    [RelayCommand]
    private Task ConnectClaudeCodeAsync()
        => ConnectAsync(Translator.McpServer_Connect_ClaudeCode, controller.ConnectClaudeCodeAsync, Translator.McpServer_ClaudeCodeConnected,
            () => ConnectWithTextAsync(Translator.McpServer_Connect_ClaudeCode, Translator.McpServer_CommandCopied,
                key => $"claude mcp add --transport http --scope user wino {controller.Endpoint} --header \"Authorization: Bearer {key}\""));

    [RelayCommand]
    private Task ConnectChatGptAsync()
        => ConnectAsync(Translator.McpServer_Connect_ChatGpt, controller.ConnectCodexAsync, Translator.McpServer_ChatGptConnected,
            () => ConnectWithTextAsync(Translator.McpServer_Connect_ChatGpt, Translator.McpServer_SettingsCopied,
                key => $"[mcp_servers.wino]\nurl = \"{controller.Endpoint}\"\nhttp_headers = {{ Authorization = \"Bearer {key}\" }}\n"));

    [RelayCommand]
    private Task ConnectOtherAppAsync()
        => ConnectWithTextAsync(Translator.McpServer_Connect_Other, Translator.McpServer_SettingsCopied,
            key => $$"""
                {
                  "mcpServers": {
                    "wino": {
                      "type": "http",
                      "url": "{{controller.Endpoint}}",
                      "headers": { "Authorization": "Bearer {{key}}" }
                    }
                  }
                }
                """);

    [RelayCommand]
    private Task ConnectClaudeDesktopAsync()
        => ConnectAsync(Translator.McpServer_Connect_ClaudeDesktop, controller.ConnectClaudeDesktopAsync, Translator.McpServer_ClaudeDesktopOpens, () =>
        {
            Notify(Translator.McpServer_ClaudeDesktopMissing, InfoBarMessageType.Error);
            return Task.CompletedTask;
        });

    [RelayCommand]
    private void RemoveApp(McpConnectedAppItem item)
    {
        settings.RemoveApp(item.Id);
        ShowApps();
        Notify(string.Format(CultureInfo.CurrentCulture, Translator.McpServer_AppRemoved, item.Name), InfoBarMessageType.Success);
    }

    /// <summary>Adds Wino to an app without the user's help. The new key replaces the one that app had, in its settings and here.</summary>
    private async Task ConnectAsync(string name, Func<string, Task<bool>> connect, string message, Func<Task> connectByHand)
    {
        var known = settings.ConnectedApps.ToList();
        if (await connect(settings.AddApp(name)))
        {
            foreach (var app in known.Where(app => app.Name == name))
                settings.RemoveApp(app.Id);
            ShowApps();
            Notify(message, InfoBarMessageType.Success);
            return;
        }

        foreach (var app in settings.ConnectedApps.Where(app => known.All(old => old.Id != app.Id)).ToList())
            settings.RemoveApp(app.Id);
        await connectByHand();
    }

    /// <summary>Copies the settings for an app. When copying fails, the new key is taken back: nobody has it.</summary>
    private async Task ConnectWithTextAsync(string name, string message, Func<string, string> createText)
    {
        var known = settings.ConnectedApps.Select(static app => app.Id).ToHashSet();
        var result = await clipboard.CopyTextAsync(createText(settings.AddApp(name)));
        if (!result.IsSuccess)
        {
            foreach (var app in settings.ConnectedApps.Where(app => !known.Contains(app.Id)).ToList())
                settings.RemoveApp(app.Id);
            Notify(result.ErrorMessage ?? Translator.GeneralTitle_Error, InfoBarMessageType.Error);
            return;
        }

        ShowApps();
        Notify(message, InfoBarMessageType.Success);
    }

    private void Notify(string message, InfoBarMessageType type) => dialogs.InfoBarMessage(Translator.McpServer_Title, message, type);

    private async Task LoadPlanAsync()
    {
        var isInPlan = await controller.IsInPlanAsync();
        await ExecuteUIThread(() =>
        {
            HasPlan = isInPlan;
            IsPlanKnown = true;
        });
    }

    private async Task LoadAccountsAsync()
    {
        var items = (await accounts.GetAccountsAsync()).Select(account => new McpAccountItem(settings, account.Id, account.Name, account.Address)).ToList();
        await ExecuteUIThread(() =>
        {
            Accounts.Clear();
            foreach (var item in items)
                Accounts.Add(item);
        });
    }

    private void OnStatusChanged(object? sender, EventArgs e) => _ = ExecuteUIThread(ShowStatus);

    private void OnRecentChangesChanged(object? sender, EventArgs e) => _ = ExecuteUIThread(ShowRecentChanges);

    private void ShowStatus() => ErrorText = controller.Status == McpServerStatus.Failed ? controller.LastError ?? string.Empty : string.Empty;

    private void ShowApps()
    {
        Apps.Clear();
        foreach (var app in settings.ConnectedApps)
            Apps.Add(new McpConnectedAppItem(app));
        HasNoApps = Apps.Count == 0;
    }

    private void ShowRecentChanges()
    {
        RecentChanges.Clear();
        foreach (var entry in controller.RecentChanges.Take(20))
            RecentChanges.Add(new McpRecentChangeItem(entry));
        HasNoRecentChanges = RecentChanges.Count == 0;
    }
}
