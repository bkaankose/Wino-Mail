#nullable enable
using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Wino.Agent.Runtime.Ports;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Agents;
using Wino.Core.Services.Assistant;
using Wino.Services.Interfaces;

namespace Wino.Core.Services.Agents;

/// <summary>
/// Starts the MCP server when the setting is on and stops it when the setting goes off or the app quits. While it is
/// off this object holds only its settings subscription: the listener, the tools and the activity list exist only
/// while the server runs.
/// </summary>
public sealed class AgentServerController : IAgentServerController
{
    private const int ActivityLimit = 50;
    private static readonly ILogger Logger = Log.ForContext<AgentServerController>();

    private readonly IServiceProvider _services;
    private readonly IAgentServerSettings _settings;
    private readonly IPlatformCapabilities _capabilities;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _activityGate = new();
    private McpHttpServer? _server;
    private int _port;
    private string? _token;
    private List<AgentActivityEntry>? _activity;
    private bool _subscribed;

    public AgentServerController(IServiceProvider services, IAgentServerSettings settings, IPlatformCapabilities capabilities)
    {
        _services = services;
        _settings = settings;
        _capabilities = capabilities;
    }

    public AgentServerStatus Status { get; private set; }

    public string? Endpoint { get; private set; }

    public string? LastError { get; private set; }

    public IReadOnlyList<AgentActivityEntry> RecentActivity
    {
        get
        {
            lock (_activityGate)
                return _activity is null ? [] : _activity.ToArray();
        }
    }

    public event EventHandler? StatusChanged;

    public event EventHandler? ActivityChanged;

    public async Task ApplyAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_subscribed)
            {
                _settings.Changed += SettingsChanged;
                if (_services.GetService<IApplicationRuntime>() is { } runtime)
                    runtime.StateChanged += RuntimeStateChanged;
                _subscribed = true;
            }

            var wanted = _capabilities.AgentServer && _settings.IsEnabled;
            if (!wanted)
            {
                await StopCoreAsync().ConfigureAwait(false);
                SetStatus(AgentServerStatus.Off, null, null);
                return;
            }

            if (_server is not null && _port == _settings.Port)
                return;

            await StopCoreAsync().ConfigureAwait(false);
            StartCore();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void StartCore()
    {
        var port = _settings.Port;
        _token = _settings.GetOrCreateToken();
        lock (_activityGate)
            _activity = [];

        var tools = new AgentMcpTools(
            _settings,
            _services.GetRequiredService<IAccountService>(),
            _services.GetRequiredService<IMailService>(),
            _services.GetRequiredService<IAgentDomainQueries>(),
            _services.GetRequiredService<AgentPlanExecutor>(),
            _services.GetService<IAppLockService>(),
            Record);
        var version = typeof(AgentServerController).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        var server = new McpHttpServer(port, () => _token ?? string.Empty, new McpProtocol(tools, version));

        try
        {
            server.Start();
        }
        catch (SocketException ex)
        {
            Logger.Warning(ex, "The MCP server could not listen on port {Port}.", port);
            _ = server.DisposeAsync().AsTask();
            lock (_activityGate)
                _activity = null;
            SetStatus(AgentServerStatus.Failed, null, string.Format(System.Globalization.CultureInfo.CurrentCulture, Translator.AgentServer_PortInUse, port));
            return;
        }

        _server = server;
        _port = port;
        Logger.Information("The MCP server started on port {Port}.", port);
        SetStatus(AgentServerStatus.Running, server.Endpoint, null);
    }

    private async Task StopCoreAsync()
    {
        if (_server is not { } server)
            return;

        _server = null;
        _token = null;
        await server.DisposeAsync().ConfigureAwait(false);
        lock (_activityGate)
            _activity = null;
        Logger.Information("The MCP server stopped.");
        ActivityChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Record(AgentActivityEntry entry)
    {
        lock (_activityGate)
        {
            if (_activity is null)
                return;
            _activity.Insert(0, entry);
            if (_activity.Count > ActivityLimit)
                _activity.RemoveAt(_activity.Count - 1);
        }

        ActivityChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SettingsChanged(object? sender, string name)
    {
        if (name == "Token")
        {
            if (_server is not null)
                _token = _settings.GetOrCreateToken();
            return;
        }

        if (name is nameof(IAgentServerSettings.IsEnabled) or nameof(IAgentServerSettings.Port))
            _ = ApplyLoggedAsync();
    }

    private void RuntimeStateChanged(object? sender, ApplicationRuntimeState state)
    {
        if (state is ApplicationRuntimeState.Stopping or ApplicationRuntimeState.Stopped)
            _ = StopOnQuitAsync();
    }

    private async Task StopOnQuitAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
            SetStatus(AgentServerStatus.Off, null, null);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ApplyLoggedAsync()
    {
        try
        {
            await ApplyAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Could not apply the MCP server setting.");
        }
    }

    private void SetStatus(AgentServerStatus status, string? endpoint, string? error)
    {
        if (Status == status && Endpoint == endpoint && LastError == error)
            return;

        Status = status;
        Endpoint = endpoint;
        LastError = error;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
