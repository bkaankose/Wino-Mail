#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Services;

/// <summary>What one MIME download ended with; <see cref="Error"/> is the provider's exception for a failure.</summary>
public readonly record struct MimeDownloadOutcome(MimeDownloadResult Result, Exception? Error = null);

/// <summary>
/// The one gate every MIME download passes. Two downloads of the same message share one request, and the background
/// download waits while a person waits for a message.
/// </summary>
/// <remarks>
/// A caller that joins a download started by someone else gets that download's outcome when it stored the message or
/// found it gone. When the other caller cancels it or refused the message for its size, and for an on-demand caller
/// when it failed, the joining caller downloads directly, so an on-demand download never fails because of another one.
/// </remarks>
public sealed class MimeDownloadCoordinator
{
    private static readonly TimeSpan OnDemandQuietPeriod = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan IdlePollInterval = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<(Guid AccountId, Guid FileId), Lazy<Task<MimeDownloadOutcome>>> _inFlight = new();
    private readonly TimeProvider _timeProvider;
    private int _onDemandActive;
    private long _lastOnDemandEndTicks;

    public MimeDownloadCoordinator(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Raised when the downloads of an account must stop, for example when its synchronizer is destroyed.</summary>
    public event EventHandler<Guid>? AccountDownloadsCancelled;

    public bool IsOnDemandActive => Volatile.Read(ref _onDemandActive) > 0;

    public void CancelAccount(Guid accountId) => AccountDownloadsCancelled?.Invoke(this, accountId);

    public async Task<MimeDownloadOutcome> RunAsync(Guid accountId, Guid fileId, MimeDownloadPriority priority,
        Func<CancellationToken, Task<MimeDownloadOutcome>> download, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(download);

        var isOnDemand = priority == MimeDownloadPriority.OnDemand;

        if (isOnDemand)
            Interlocked.Increment(ref _onDemandActive);

        try
        {
            var key = (accountId, fileId);
            var created = new Lazy<Task<MimeDownloadOutcome>>(() => download(cancellationToken), LazyThreadSafetyMode.ExecutionAndPublication);
            var entry = _inFlight.GetOrAdd(key, created);

            if (ReferenceEquals(entry, created))
            {
                try
                {
                    return await entry.Value.ConfigureAwait(false);
                }
                finally
                {
                    _inFlight.TryRemove(new KeyValuePair<(Guid, Guid), Lazy<Task<MimeDownloadOutcome>>>(key, entry));
                }
            }

            try
            {
                var shared = await entry.Value.WaitAsync(cancellationToken).ConfigureAwait(false);

                if (shared.Result is MimeDownloadResult.Downloaded or MimeDownloadResult.AlreadyPresent or MimeDownloadResult.NotFound)
                    return shared;

                if (!isOnDemand && shared.Result != MimeDownloadResult.TooLarge)
                    return shared;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }

            return await download(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (isOnDemand)
            {
                Interlocked.Exchange(ref _lastOnDemandEndTicks, _timeProvider.GetUtcNow().UtcTicks);
                Interlocked.Decrement(ref _onDemandActive);
            }
        }
    }

    /// <summary>Completes once no on-demand download has run for five seconds.</summary>
    public async Task WaitForOnDemandIdleAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!IsOnDemandActive)
            {
                var lastEnd = new DateTimeOffset(Interlocked.Read(ref _lastOnDemandEndTicks), TimeSpan.Zero);
                var quietFor = _timeProvider.GetUtcNow() - lastEnd;

                if (quietFor >= OnDemandQuietPeriod)
                    return;

                await Task.Delay(OnDemandQuietPeriod - quietFor, _timeProvider, cancellationToken).ConfigureAwait(false);
                continue;
            }

            await Task.Delay(IdlePollInterval, _timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }
}
