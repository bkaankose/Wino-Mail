#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Mcp;

namespace Wino.Core.Services.Mcp;

/// <summary>One running tool call: its input, the app that made it, and the question it has for the user, if any.</summary>
internal sealed class McpCall(McpConnectedApp app, McpToolArgs args, bool isRepeatedAfterFix, McpApprovalQueue approvals, IAppLockService? appLock, CancellationToken ct)
{
    private readonly TaskCompletionSource _askedUser = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile string? _waitingDetail;

    public McpConnectedApp App => app;

    public McpToolArgs Args => args;

    /// <summary>The app got needs_fix for exactly this input before and sends it again: show the user the warnings instead.</summary>
    public bool IsRepeatedAfterFix => isRepeatedAfterFix;

    public CancellationToken Ct => ct;

    /// <summary>What the call waits for the user to do right now, for the AI app; null while Wino itself is busy.</summary>
    public string? WaitingDetail => _waitingDetail;

    public bool HasAskedUser => _askedUser.Task.IsCompleted;

    public Task<McpApprovalAnswer> AskAsync(McpApprovalRequest request, string? waitingDetail = null)
        => WaitForUserAsync(
            () => approvals.AskAsync(request with { NeedsUnlock = appLock?.IsLocked == true }, ct),
            waitingDetail ?? "Wino shows this to the user for approval. Call again with the same input to get the answer.");

    /// <summary>Waits for an answer of the user. Several calls can wait for the same question.</summary>
    public async Task<McpApprovalAnswer> WaitForUserAsync(Func<Task<McpApprovalAnswer>> question, string waitingDetail)
    {
        if (!approvals.IsAttended)
            throw new McpInputException("Wino cannot ask the user now. Ask the user to open Wino, then try again.");

        _askedUser.TrySetResult();
        _waitingDetail = waitingDetail;
        try
        {
            return await question().ConfigureAwait(false);
        }
        finally
        {
            _waitingDetail = null;
        }
    }
}
