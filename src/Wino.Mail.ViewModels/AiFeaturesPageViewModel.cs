#nullable enable
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.DeviceAi;
using Wino.Mail.ViewModels.Mcp;

namespace Wino.Mail.ViewModels;

/// <summary>Settings, General, AI Features: on-device AI and the MCP server on one page.</summary>
public sealed partial class AiFeaturesPageViewModel(
    IMessenger messenger,
    IPlatformCapabilities capabilities,
    OnDeviceAiSettingsViewModel onDeviceAi,
    McpServerSettingsViewModel mcpServer) : CoreBaseViewModel(messenger)
{
    public OnDeviceAiSettingsViewModel OnDeviceAi { get; } = onDeviceAi;

    public McpServerSettingsViewModel McpServer { get; } = mcpServer;

    public bool IsOnDeviceAiAvailable => capabilities.LocalAi || capabilities.DeviceTextModel;

    public bool IsMcpServerAvailable => capabilities.McpServer;

    public override void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);

        if (IsOnDeviceAiAvailable)
            OnDeviceAi.OnNavigatedTo(mode, parameters);

        if (IsMcpServerAvailable)
            McpServer.OnNavigatedTo(mode, parameters);
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);
        OnDeviceAi.OnNavigatedFrom(mode, parameters);
        McpServer.OnNavigatedFrom(mode, parameters);
    }

    protected override void OnDispatcherAssigned()
    {
        OnDeviceAi.Dispatcher = Dispatcher;
        McpServer.Dispatcher = Dispatcher;
    }
}
