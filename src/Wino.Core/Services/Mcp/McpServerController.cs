#nullable enable
using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Mcp;

namespace Wino.Core.Services.Mcp;

/// <summary>
/// Owns the MCP server for the life of the app: it listens only while the user turned it on, the platform supports it
/// and the plan has it.
/// </summary>
public sealed class McpServerController : IMcpServerController, IRecipient<ProEntitlementChanged>, IDisposable
{
    public const int DefaultPort = 42819;
    private const int MaximumRecentChanges = 50;
    private static readonly ILogger Logger = Log.ForContext<McpServerController>();

    private readonly IMcpServerSettings _settings;
    private readonly IPlatformCapabilities _capabilities;
    private readonly IApplicationRuntime _runtime;
    private readonly IWinoBillingService _billing;
    private readonly McpApprovalQueue _approvals;
    private readonly Func<McpToolServices> _toolServices;
    private readonly string _version;
    private readonly string _temporaryFolder;
    private readonly int _port;
    private readonly SemaphoreSlim _applyGate = new(1, 1);
    private readonly object _changesGate = new();
    private readonly List<McpActivityEntry> _changes = [];
    private McpHttpServer? _server;
    private CancellationTokenSource? _serverLife;

    public McpServerController(
        IMcpServerSettings settings,
        IPlatformCapabilities capabilities,
        IApplicationRuntime runtime,
        IWinoBillingService billing,
        IMessenger messenger,
        McpApprovalQueue approvals,
        Func<McpToolServices> toolServices,
        string version,
        string temporaryFolder,
        int port = DefaultPort)
    {
        _settings = settings;
        _capabilities = capabilities;
        _runtime = runtime;
        _billing = billing;
        _approvals = approvals;
        _toolServices = toolServices;
        _version = version;
        _temporaryFolder = temporaryFolder;
        _port = port;
        _settings.Changed += OnSettingsChanged;
        _runtime.StateChanged += OnRuntimeStateChanged;
        messenger.Register<ProEntitlementChanged>(this);
    }

    public McpServerStatus Status { get; private set; }

    public string Endpoint => McpHttpServer.AddressOf(_port);

    public string? LastError { get; private set; }

    public IReadOnlyList<McpActivityEntry> RecentChanges
    {
        get
        {
            lock (_changesGate)
                return _changes.ToArray();
        }
    }

    public event EventHandler? StatusChanged;

    public event EventHandler? RecentChangesChanged;

    public async Task ApplyAsync()
    {
        await _applyGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var isWanted = _settings.IsEnabled && _capabilities.McpServer && !IsStopping
                           && await IsInPlanAsync().ConfigureAwait(false);
            if (isWanted && _server is null)
                Start();
            else if (!isWanted && _server is not null)
                await StopAsync().ConfigureAwait(false);
            else if (!isWanted && Status == McpServerStatus.Failed)
                Report(McpServerStatus.Off, null);
        }
        finally
        {
            _applyGate.Release();
        }
    }

    public async Task<bool> IsInPlanAsync()
    {
#if DEBUG
        // Debug builds skip the plan, as they do for the local AI models, so the server can be tested without an entitled account.
        return await Task.FromResult(true).ConfigureAwait(false);
#else
        return (await _billing.GetPlanAsync().ConfigureAwait(false)).Plan != WinoPlan.Free;
#endif
    }

    public async Task<bool> ConnectClaudeDesktopAsync(string key)
        => await AiAppConnector.OpenInClaudeDesktopAsync(await ClaudeDesktopExtension.CreateAsync(_temporaryFolder, Endpoint, key, _version).ConfigureAwait(false)).ConfigureAwait(false);

    public Task<bool> ConnectClaudeCodeAsync(string key) => AiAppConnector.AddToClaudeCodeAsync(Endpoint, key);

    public Task<bool> ConnectCodexAsync(string key) => AiAppConnector.AddToCodexAsync(Endpoint, key);

    public void Receive(ProEntitlementChanged message) => _ = ApplySafelyAsync();

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        _runtime.StateChanged -= OnRuntimeStateChanged;
        _serverLife?.Cancel();
        _applyGate.Dispose();
    }

    private bool IsStopping => _runtime.State is ApplicationRuntimeState.Stopping or ApplicationRuntimeState.Stopped;

    private void Start()
    {
        var life = new CancellationTokenSource();
        try
        {
            var tools = new McpTools(_toolServices(), _approvals, AddChange, life.Token);
            var server = new McpHttpServer(_port, _settings.FindApp, new McpEndpoint(tools, _version));
            server.Start();
            _server = server;
            _serverLife = life;
            Report(McpServerStatus.Running, null);
            Logger.Information("The MCP server listens on {Endpoint}.", Endpoint);
        }
        catch (Exception ex)
        {
            life.Cancel();
            life.Dispose();
            Logger.Error(ex, "The MCP server could not start.");
            Report(McpServerStatus.Failed, ex is SocketException ? Translator.McpServer_PortInUse : Translator.McpServer_StartFailed);
        }
    }

    private async Task StopAsync()
    {
        var server = _server;
        _server = null;
        _serverLife?.Cancel();
        if (server is not null)
            await server.DisposeAsync().ConfigureAwait(false);
        _serverLife?.Dispose();
        _serverLife = null;
        Report(McpServerStatus.Off, null);
        Logger.Information("The MCP server stopped.");
    }

    private void Report(McpServerStatus status, string? error)
    {
        Status = status;
        LastError = error;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void AddChange(string text, string detail)
    {
        lock (_changesGate)
        {
            _changes.Insert(0, new McpActivityEntry(DateTimeOffset.Now, text, detail));
            if (_changes.Count > MaximumRecentChanges)
                _changes.RemoveAt(_changes.Count - 1);
        }

        RecentChangesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnSettingsChanged(object? sender, string name)
    {
        if (name == nameof(IMcpServerSettings.IsEnabled))
            _ = ApplySafelyAsync();
    }

    private void OnRuntimeStateChanged(object? sender, ApplicationRuntimeState state)
    {
        if (IsStopping)
            _ = ApplySafelyAsync();
    }

    private async Task ApplySafelyAsync()
    {
        try
        {
            await ApplyAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "The MCP server could not follow its settings.");
        }
    }
}
