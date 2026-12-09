#nullable enable
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MimeStorage;
using Wino.Services.Models.MimeBackfill;

namespace Wino.Services;

/// <summary>
/// Keeps <see cref="MimeBackfillAccountState"/> in <c>&lt;MimeStorageFolderPath&gt;/&lt;accountId&gt;/backfill.json</c>,
/// next to the account's messages, so deleting the account's MIME store deletes it too. A write replaces the file
/// through a temporary file; an unreadable file counts as no state.
/// </summary>
public sealed class MimeBackfillStateStore
{
    public const string FileName = "backfill.json";

    private readonly ILogger _logger = Log.ForContext<MimeBackfillStateStore>();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();
    private readonly IApplicationConfiguration _configuration;

    public MimeBackfillStateStore(IApplicationConfiguration configuration)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    public string GetStatePath(Guid accountId)
        => Path.Combine(MimeStoragePaths.GetAccountDirectory(_configuration, accountId), FileName);

    public async Task<MimeBackfillAccountState> GetAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        var gate = _locks.GetOrAdd(accountId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await ReadAsync(GetStatePath(accountId), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public Task SaveAsync(Guid accountId, MimeBackfillAccountState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        return WriteUpdatedAsync(accountId, _ => state, cancellationToken);
    }

    public Task UpdateAsync(Guid accountId, Action<MimeBackfillAccountState> update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        return WriteUpdatedAsync(accountId, state =>
        {
            update(state);
            return state;
        }, cancellationToken);
    }

    private async Task WriteUpdatedAsync(Guid accountId, Func<MimeBackfillAccountState, MimeBackfillAccountState> update, CancellationToken cancellationToken)
    {
        var gate = _locks.GetOrAdd(accountId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var path = GetStatePath(accountId);
            var state = update(await ReadAsync(path, cancellationToken).ConfigureAwait(false));

            await WriteAsync(path, state, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warning(ex, "Could not save the background download state of account {AccountId}", accountId);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<MimeBackfillAccountState> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
            return new MimeBackfillAccountState();

        try
        {
            await using var stream = File.OpenRead(path);
            var state = await JsonSerializer.DeserializeAsync(stream, MimeBackfillStateJsonContext.Default.MimeBackfillAccountState, cancellationToken).ConfigureAwait(false);

            if (state == null || state.Version is not (MimeBackfillAccountState.FirstVersion or MimeBackfillAccountState.CurrentVersion))
                return new MimeBackfillAccountState();

            state.Skipped ??= [];

            if (state.Version == MimeBackfillAccountState.FirstVersion)
            {
                foreach (var skip in state.Skipped.Values)
                {
                    if (skip.Reason == MimeBackfillAccountState.UnreadableReason)
                        continue;

                    skip.IsPermanent = false;
                    skip.RetryAfterUtc ??= skip.LastAttemptUtc;
                }

                state.Version = MimeBackfillAccountState.CurrentVersion;
            }

            return state;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.Warning(ex, "The background download state {Path} is unreadable; it starts over", path);
            return new MimeBackfillAccountState();
        }
    }

    private static async Task WriteAsync(string path, MimeBackfillAccountState state, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temporaryPath = path + ".tmp";
        await using (var stream = File.Create(temporaryPath))
        {
            await JsonSerializer.SerializeAsync(stream, state, MimeBackfillStateJsonContext.Default.MimeBackfillAccountState, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temporaryPath, path, overwrite: true);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MimeBackfillAccountState))]
internal sealed partial class MimeBackfillStateJsonContext : JsonSerializerContext;
