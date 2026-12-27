using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.Rendering;

/// <summary>What the app knows about a reply's sender: the contact's name and an encoded picture, each null when there is none.</summary>
public sealed record ReplySender(string? Name, byte[]? Image);

/// <summary>
/// The contact pictures of the reply bubbles. A sender that is not known yet starts as initials; when
/// <paramref name="find"/> gives a name or a picture, <see cref="Changed"/> asks for the rows again.
/// </summary>
/// <param name="find">Finds the sender of a name and an address; called on a worker thread.</param>
/// <param name="create">The initials and the colour the head's own contact pictures use, with the image when there is one.</param>
public sealed class ReplyPictureLoader(Func<string, string, Task<ReplySender?>> find, Func<string?, string?, byte[]?, ReplyPicture> create, IDispatcher dispatcher)
{
    private const int MaxEntries = 200;
    private static readonly TimeSpan ChangeDelay = TimeSpan.FromMilliseconds(50);

    private readonly ConcurrentDictionary<(string Name, string Address), ReplyPicture> _pictures = new();
    private int _generation;
    private int _isChangeQueued;

    /// <summary>Raised on the UI thread, once for pictures that arrive together.</summary>
    public event Action? Changed;

    /// <summary>Called on the engine's worker thread or on the UI thread.</summary>
    public ReplyPicture Get(string? name, string? address)
    {
        var key = (name?.Trim() ?? string.Empty, address?.Trim().ToLowerInvariant() ?? string.Empty);

        if (_pictures.TryGetValue(key, out var known))
            return known;

        if (_pictures.Count >= MaxEntries)
            _pictures.Clear();

        var initials = create(key.Item1, key.Item2, null);

        if (_pictures.TryAdd(key, initials) && key.Item2.Length > 0)
        {
            var generation = Volatile.Read(ref _generation);
            _ = Task.Run(() => LoadAsync(key, generation));
        }

        return initials;
    }

    /// <summary>Forgets every picture, after a setting that decides where they come from changed.</summary>
    public void Reset()
    {
        Interlocked.Increment(ref _generation);
        _pictures.Clear();
    }

    private async Task LoadAsync((string Name, string Address) key, int generation)
    {
        try
        {
            if (await find(key.Name, key.Address).ConfigureAwait(false) is not { } sender)
                return;

            var name = string.IsNullOrWhiteSpace(sender.Name) ? key.Name : sender.Name.Trim();

            if (generation != Volatile.Read(ref _generation) || (sender.Image is null && string.Equals(name, key.Name, StringComparison.Ordinal)))
                return;

            _pictures[key] = create(name, key.Address, sender.Image);
            await QueueChangeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Finding the contact of a reply failed.");
        }
    }

    // Several pictures often arrive together: the bubbles are drawn again once for them.
    private async Task QueueChangeAsync()
    {
        if (Interlocked.Exchange(ref _isChangeQueued, 1) != 0)
            return;

        await Task.Delay(ChangeDelay).ConfigureAwait(false);
        await dispatcher.ExecuteOnUIThread(() =>
        {
            Volatile.Write(ref _isChangeQueued, 0);
            Changed?.Invoke();
        }).ConfigureAwait(false);
    }
}
