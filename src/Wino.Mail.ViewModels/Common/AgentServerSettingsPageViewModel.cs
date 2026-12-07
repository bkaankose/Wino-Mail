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
using Wino.Core.Domain.Models.Navigation;

namespace Wino.Mail.ViewModels.Common;

/// <summary>One line of the MCP activity list.</summary>
public sealed class AgentActivityRow(string time, string client, string tool, bool succeeded, string summary)
{
    public string Time { get; } = time;
    public string Client { get; } = client;
    public string Tool { get; } = tool;
    public bool Succeeded { get; } = succeeded;
    public string Summary { get; } = summary;
    public string Line { get; } = succeeded ? $"{client} · {tool}" : $"{client} · {tool} · {Translator.AgentServerSettings_ActivityFailed}";
}

/// <summary>
/// Settings › General › MCP / CLI. Writes <see cref="IAgentServerSettings"/>; the server follows those settings by
/// itself, so this page never starts or stops it directly.
/// </summary>
public partial class AgentServerSettingsPageViewModel : CoreBaseViewModel
{
    private readonly IAgentServerSettings _settings;
    private readonly IAgentServerController _controller;
    private readonly IClipboardService _clipboard;
    private readonly IMailDialogService _dialogs;

    public AgentServerSettingsPageViewModel(
        IMessenger messenger,
        IAgentServerSettings settings,
        IAgentServerController controller,
        IClipboardService clipboard,
        IMailDialogService dialogs) : base(messenger)
    {
        _settings = settings;
        _controller = controller;
        _clipboard = clipboard;
        _dialogs = dialogs;
    }

    public ObservableCollection<AgentActivityRow> Activity { get; } = [];

    public bool IsEnabled
    {
        get => _settings.IsEnabled;
        set
        {
            if (_settings.IsEnabled == value) return;
            _settings.IsEnabled = value;
            OnPropertyChanged();
            RefreshStatus();
        }
    }

    /// <summary>0 is read only, 1 is read and organize; the order of the page's radio buttons.</summary>
    public int AccessIndex
    {
        get => _settings.Access == AgentServerAccess.Organize ? 1 : 0;
        set
        {
            var access = value == 1 ? AgentServerAccess.Organize : AgentServerAccess.ReadOnly;
            if (value < 0 || _settings.Access == access) return;
            _settings.Access = access;
            if (access == AgentServerAccess.ReadOnly && _settings.IsSendingAllowed)
                _settings.IsSendingAllowed = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanAllowSending));
            OnPropertyChanged(nameof(IsSendingAllowed));
        }
    }

    public bool CanAllowSending => _settings.Access == AgentServerAccess.Organize;

    public bool IsSendingAllowed
    {
        get => _settings.IsSendingAllowed;
        set
        {
            if (_settings.IsSendingAllowed == value || (value && !CanAllowSending)) return;
            _settings.IsSendingAllowed = value;
            OnPropertyChanged();
        }
    }

    public double Port
    {
        get => _settings.Port;
        set
        {
            if (double.IsNaN(value)) return;
            var port = (int)Math.Round(value);
            if (port is < 1024 or > 65535 || _settings.Port == port) return;
            _settings.Port = port;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Address));
        }
    }

    public string Address => $"http://127.0.0.1:{_settings.Port}/mcp";

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ErrorText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial bool HasNoActivity { get; set; } = true;

    public override void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        _controller.StatusChanged += ControllerStatusChanged;
        _controller.ActivityChanged += ControllerActivityChanged;
        RefreshStatus();
        RefreshActivity();
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);
        _controller.StatusChanged -= ControllerStatusChanged;
        _controller.ActivityChanged -= ControllerActivityChanged;
    }

    [RelayCommand]
    private Task CopyTokenAsync() => CopyAsync(_settings.GetOrCreateToken());

    [RelayCommand]
    private Task CopyClaudeCodeCommandAsync()
        => CopyAsync($"claude mcp add --transport http wino {Address} --header \"Authorization: Bearer {_settings.GetOrCreateToken()}\"");

    [RelayCommand]
    private Task CopyJsonConfigurationAsync()
        => CopyAsync($$$$$"""{"mcpServers":{"wino":{"type":"http","url":"{{{{{Address}}}}}","headers":{"Authorization":"Bearer {{{{{_settings.GetOrCreateToken()}}}}}"}}}}""");

    [RelayCommand]
    private Task RegenerateTokenAsync() => CopyAsync(_settings.RegenerateToken());

    private async Task CopyAsync(string text)
    {
        var result = await _clipboard.CopyTextAsync(text);
        if (result.IsSuccess)
            _dialogs.InfoBarMessage(Translator.Buttons_Copy, Translator.AgentServerSettings_Copied, InfoBarMessageType.Success);
        else
            _dialogs.InfoBarMessage(Translator.GeneralTitle_Error, result.ErrorMessage ?? Translator.GeneralTitle_Error, InfoBarMessageType.Error);
    }

    private void ControllerStatusChanged(object? sender, EventArgs e) => _ = ExecuteUIThread(RefreshStatus);

    private void ControllerActivityChanged(object? sender, EventArgs e) => _ = ExecuteUIThread(RefreshActivity);

    private void RefreshStatus()
    {
        IsRunning = _controller.Status == AgentServerStatus.Running;
        StatusText = IsRunning ? Translator.AgentServerSettings_StatusRunning : Translator.AgentServerSettings_StatusOff;
        ErrorText = _controller.Status == AgentServerStatus.Failed ? _controller.LastError ?? string.Empty : string.Empty;
        HasError = ErrorText.Length > 0;
    }

    private void RefreshActivity()
    {
        Activity.Clear();
        foreach (var entry in _controller.RecentActivity.Take(20))
            Activity.Add(new AgentActivityRow(entry.At.ToLocalTime().ToString("t", CultureInfo.CurrentCulture), entry.Client, entry.Tool, entry.Succeeded, entry.Summary));
        HasNoActivity = Activity.Count == 0;
    }
}
