using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Services.Assistant;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.MacOS.Infrastructure.Mcp;

namespace Wino.Mail.MacOS;

/// <summary>
/// The MCP Server's window for requests of AI apps. It exists as soon as the services do, also when Wino starts in the
/// background, because the server refuses whatever needs an answer while nothing can ask the user.
/// </summary>
public sealed partial class AppDelegate
{
    private MacMcpApprovalService? _mcpApprovals;

    /// <summary>UI thread, after the menu bar icon exists, so the window can open under it.</summary>
    private void StartMcpApprovals()
    {
        if (_services is not { } services || _mcpApprovals is not null) return;
        try
        {
            // Wino Assistant sets the same host, but it only runs with Wino Intelligence.
            services.GetRequiredService<AgentPlanExecutor>().Host ??= new MacVoicePlanHost(this);
            _mcpApprovals = new MacMcpApprovalService(services,
                () => _statusItem is { IsVisible: true } item ? item.ButtonScreenFrame : null,
                () => _window is { } window && (window.IsVisible || window.IsMiniaturized));
#if DEBUG
            RegisterMcpDebugCommands();
#endif
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Failed to create the approval window for AI apps. Requests that need an answer are refused.");
        }
    }

    /// <summary>UI thread, while quitting.</summary>
    private void StopMcpApprovals()
    {
        _mcpApprovals?.Dispose();
        _mcpApprovals = null;
    }

#if DEBUG
    /// <summary>
    /// "mcp [accept|decline|close|edit|separate|attach|attach-file NAME|cancel-sheet|pin|snap NAME]" presses the control in the approval
    /// window and reports its state; "mcp-key" connects an app and writes its key to the bridge folder, not to the log.
    /// </summary>
    private void RegisterMcpDebugCommands()
    {
        MacDebugBridge.Register("mcp", async args =>
        {
            var result = Task.FromResult("no approval service");
            await _dispatcher.ExecuteOnUIThread(() => result = _mcpApprovals?.DebugAsync(args) ?? result);
            return await result;
        });
        MacDebugBridge.Register("mcp-key", async _ =>
        {
            var key = MacDebugBridge.Get<IMcpServerSettings>().AddApp("Debug bridge");
            await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "wino-debug", "mcp-key"), key);
            return $"written; server={MacDebugBridge.Get<IMcpServerController>().Status} {MacDebugBridge.Get<IMcpServerController>().LastError}";
        });
    }
#endif
}
