#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Mcp;

namespace Wino.Core.Services.Mcp;

public sealed class McpApprovalQueue : IMcpApprovalQueue
{
    private sealed record Entry(McpApprovalRequest Request, TaskCompletionSource<McpApprovalAnswer> Answer);

    private readonly object _gate = new();
    private readonly List<Entry> _entries = [];

    public event EventHandler? CurrentChanged;

    public bool IsAttended { get; set; }

    public Func<bool> IsAppWindowOpen { get; set; } = static () => true;

    public McpApprovalRequest? Current
    {
        get
        {
            lock (_gate)
                return _entries.FirstOrDefault()?.Request;
        }
    }

    /// <summary>Waits for the user's answer. Cancelling takes the question away again.</summary>
    internal async Task<McpApprovalAnswer> AskAsync(McpApprovalRequest request, CancellationToken ct)
    {
        var entry = new Entry(request, new TaskCompletionSource<McpApprovalAnswer>(TaskCreationOptions.RunContinuationsAsynchronously));
        bool isFirst;
        lock (_gate)
        {
            _entries.Add(entry);
            isFirst = _entries.Count == 1;
        }

        if (isFirst)
            CurrentChanged?.Invoke(this, EventArgs.Empty);

        await using var registration = ct.Register(() =>
        {
            Remove(request.Id);
            entry.Answer.TrySetCanceled(ct);
        }).ConfigureAwait(false);

        return await entry.Answer.Task.ConfigureAwait(false);
    }

    public void Answer(Guid requestId, McpApprovalAnswer answer) => Remove(requestId)?.Answer.TrySetResult(answer);

    private Entry? Remove(Guid requestId)
    {
        Entry? entry;
        bool wasCurrent;
        lock (_gate)
        {
            var index = _entries.FindIndex(item => item.Request.Id == requestId);
            if (index < 0)
                return null;

            entry = _entries[index];
            wasCurrent = index == 0;
            _entries.RemoveAt(index);
        }

        if (wasCurrent)
            CurrentChanged?.Invoke(this, EventArgs.Empty);
        return entry;
    }
}
