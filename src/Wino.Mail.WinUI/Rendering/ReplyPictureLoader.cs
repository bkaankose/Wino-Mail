using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.ContactPicture;
using Wino.Mail.Controls.Core;
using Wino.Mail.Rendering;
using Wino.Mail.WinUI.Helpers;
using Wino.Tuval.Primitives;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>
/// The contact pictures of the reply bubbles: the picture, initials and colour the reader header shows for the same
/// person. A picture that is not known yet starts as initials and is reported through <paramref name="changed"/>.
/// </summary>
internal sealed class ReplyPictureLoader(IContactService contactService, IPreferencesService preferencesService, DispatcherQueue dispatcherQueue, Func<Guid?> accountId, Action changed)
{
    private const int MaxEntries = 200;
    private const uint PicturePixelSize = 96;

    private readonly ConcurrentDictionary<(string Name, string Address), ReplyPicture> _pictures = new();
    private int _generation;
    private int _isChangeQueued;

    /// <summary>Called on the engine's worker thread or on the UI thread.</summary>
    public ReplyPicture Get(string? name, string? address)
    {
        var key = (name?.Trim() ?? string.Empty, address?.Trim().ToLowerInvariant() ?? string.Empty);

        if (_pictures.TryGetValue(key, out var known))
            return known;

        if (_pictures.Count >= MaxEntries)
            _pictures.Clear();

        var initials = Create(key.Item1, key.Item2, default);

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
            var contact = await contactService.GetContactByAddressAsync(accountId(), key.Address).ConfigureAwait(false);

            if (XamlHelpers.GetContactPicture(contact, key.Name, key.Address) is not IContactPicture identity)
                return;

            var isLookupAllowed = preferencesService.IsShowSenderPicturesEnabled;
            byte[]? image = null;

            try
            {
                image = await ContactPictureImages.LoadPngAsync(identity,
                    isLookupAllowed && preferencesService.IsGravatarEnabled,
                    isLookupAllowed && preferencesService.IsFaviconEnabled,
                    PicturePixelSize, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "A contact picture for a reply could not be read.");
            }

            if (generation != Volatile.Read(ref _generation) || (image is null && string.Equals(identity.Name?.Trim(), key.Name, StringComparison.Ordinal)))
                return;

            _pictures[key] = Create(identity.Name, key.Address, image);
            QueueChange();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Finding the contact of a reply failed.");
        }
    }

    // Several pictures often arrive together: the bubbles are drawn again once for them.
    private void QueueChange()
    {
        if (Interlocked.Exchange(ref _isChangeQueued, 1) != 0)
            return;

        dispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            Volatile.Write(ref _isChangeQueued, 0);
            changed();
        });
    }

    internal static ReplyPicture Create(string? name, string? address, byte[]? image)
    {
        var color = ContactPictureImages.GetBackgroundColor(name, address);
        return new ReplyPicture(ContactPictureImages.GetInitials(name, address), new Rgba(color.R, color.G, color.B, 255), image);
    }
}
