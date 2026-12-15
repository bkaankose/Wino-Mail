using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Wino.Mail.Controls.Core;

namespace Wino.Mail.Controls.ContactPicture;

/// <summary>
/// PersonPicture that resolves a contact avatar with Local picture -> Brand logo -> Gravatar -> Favicon -> Initials
/// priority. Bound identities (<see cref="IContactPicture"/>) are immutable; the
/// picture is resolved exactly once per identity and never re-reacts to property
/// changes. Safe under aggressive ListView container recycling: recycling both
/// cancels the in-flight load and changes the identity key, and an async result
/// is applied only after re-validating that identity on the UI thread.
/// </summary>
public sealed partial class WinoContactPicture : PersonPicture
{
    // Named ContactPicture (not Contact) because PersonPicture already exposes a
    // Contact property of type Windows.ApplicationModel.Contacts.Contact.
    public static readonly DependencyProperty ContactPictureProperty = DependencyProperty.Register(
        nameof(ContactPicture),
        typeof(object),
        typeof(WinoContactPicture),
        new PropertyMetadata(null, static (d, e) => ((WinoContactPicture)d).OnContactChanged(e.NewValue)));

    public static readonly DependencyProperty IsGravatarEnabledProperty = DependencyProperty.Register(
        nameof(IsGravatarEnabled),
        typeof(bool),
        typeof(WinoContactPicture),
        new PropertyMetadata(true));

    public static readonly DependencyProperty IsFaviconEnabledProperty = DependencyProperty.Register(
        nameof(IsFaviconEnabled),
        typeof(bool),
        typeof(WinoContactPicture),
        new PropertyMetadata(true));

    // All of this state is read and mutated exclusively on the UI thread, which
    // is what makes the identity re-check in ApplyImage race-free without locks.
    private CancellationTokenSource? _loadCancellation;
    private string? _identityKey;
    private string? _appliedImageKey;
    private string? _normalizedAddress;
    private string? _localImagePath;
    private SenderMessageKey? _message;

    // Decoded pictures of recently shown identities, so a list rebuilt for another folder shows a known sender's
    // picture in the same frame instead of initials followed by the picture. XAML image sources belong to the
    // thread that made them, hence one cache per UI thread.
    private const int DecodedCacheCapacity = 256;
    [ThreadStatic] private static Dictionary<string, LinkedListNode<(string Key, ImageSource Source)>>? _decodedIndex;
    [ThreadStatic] private static LinkedList<(string Key, ImageSource Source)>? _decodedOrder;

    public WinoContactPicture()
    {
        DefaultStyleKey = typeof(PersonPicture);
        IsTabStop = false;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// The contact to display. Expected to implement <see cref="IContactPicture"/>;
    /// registered as object so no custom interface marshaling crosses the WinRT
    /// dependency property boundary.
    /// </summary>
    public object? ContactPicture
    {
        get => GetValue(ContactPictureProperty);
        set => SetValue(ContactPictureProperty, value);
    }

    /// <summary>
    /// Whether Gravatar lookup is attempted for the contact address. Read once
    /// when a load starts; runtime changes do not retrigger resolution.
    /// </summary>
    public bool IsGravatarEnabled
    {
        get => (bool)GetValue(IsGravatarEnabledProperty);
        set => SetValue(IsGravatarEnabledProperty, value);
    }

    /// <summary>
    /// Whether favicon lookup is attempted for the address domain. Read once
    /// when a load starts; runtime changes do not retrigger resolution.
    /// </summary>
    public bool IsFaviconEnabled
    {
        get => (bool)GetValue(IsFaviconEnabledProperty);
        set => SetValue(IsFaviconEnabledProperty, value);
    }

    private void OnContactChanged(object? newValue)
    {
        var contact = newValue as IContactPicture;
        var name = contact?.Name?.Trim() ?? string.Empty;
        var address = contact?.Address?.Trim().ToLowerInvariant() ?? string.Empty;
        var localImagePath = contact?.LocalImagePath;
        var message = address.Length > 0 && ContactThumbnailLoader.BrandLogoResolver is not null ? contact?.Message : null;

        var contactKey = address.Length > 0
            ? "addr:" + address
            : name.Length > 0 ? "name:" + name : null;
        var newKey = contactKey is null
            ? null
            : localImagePath is null ? contactKey : $"{contactKey}|image:{localImagePath}";
        if (newKey is not null && message is not null)
            newKey = $"{newKey}|message:{message.AccountId:N}:{message.FileId:N}";

        // Same identity re-bound (e.g. container reused for the same item after a
        // projection rebuild): keep whatever is already applied, no work at all.
        if (string.Equals(newKey, _identityKey, StringComparison.Ordinal)) return;

        CancelPendingLoad();
        _identityKey = newKey;
        _appliedImageKey = null;
        _normalizedAddress = address.Length > 0 ? address : null;
        _localImagePath = string.IsNullOrWhiteSpace(localImagePath) ? null : localImagePath;
        _message = message;

        if (newKey is not null && TryGetDecoded(newKey) is { } decoded)
        {
            ShowPicture(decoded);
            _appliedImageKey = newKey;
            return;
        }

        ProfilePicture = null;

        if (newKey is null)
        {
            Initials = string.Empty;
            Background = new SolidColorBrush(Colors.Transparent);
            return;
        }

        // Initials placeholder is applied synchronously so a freshly recycled row
        // is never blank. The generated background belongs to initials mode only.
        Initials = ContactVisual.GetInitials(name, address);
        Background = new SolidColorBrush(ContactVisual.GetBackgroundColor(name.Length > 0 ? name : address));
        Foreground = new SolidColorBrush(Colors.White);

        if (!IsLoaded || !HasSomethingToLoad()) return;

        StartLoad();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // The container was unloaded mid-fetch and reattached for the same item;
        // Contact did not change, so OnContactChanged will not re-fire. Resume.
        if (_identityKey is not null &&
            !string.Equals(_appliedImageKey, _identityKey, StringComparison.Ordinal) &&
            _loadCancellation is null &&
            HasSomethingToLoad())
        {
            StartLoad();
        }
    }

    private bool HasSomethingToLoad()
        => _localImagePath is not null ||
           (_normalizedAddress is not null && (_message is not null || IsGravatarEnabled || IsFaviconEnabled));

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // Cancel only. ListView raises Unloaded on containers it later reuses,
        // so applied picture and identity state must survive.
        CancelPendingLoad();
    }

    private void CancelPendingLoad()
    {
        if (_loadCancellation is null) return;

        _loadCancellation.Cancel();
        _loadCancellation.Dispose();
        _loadCancellation = null;
    }

    private void StartLoad()
    {
        var request = new LoadRequest(
            _identityKey!,
            _normalizedAddress,
            _localImagePath,
            _message,
            IsGravatarEnabled,
            IsFaviconEnabled,
            (uint)Math.Ceiling(ContactThumbnailLoader.AvatarPixelSize * Math.Max(1d, XamlRoot?.RasterizationScale ?? 1d)));

        _loadCancellation = new CancellationTokenSource();
        _ = LoadAsync(request, _loadCancellation.Token);
    }

    private async Task LoadAsync(LoadRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var imagePath = request.LocalImagePath;

            if ((imagePath is null || !File.Exists(imagePath)) &&
                request.Address is not null &&
                request.Message is not null &&
                ContactThumbnailLoader.BrandLogoResolver is { } brandLogo)
            {
                imagePath = await brandLogo(request.Message, request.Address, cancellationToken).ConfigureAwait(false);
            }

            if (imagePath is null || !File.Exists(imagePath))
            {
                imagePath = request.Address is null
                    ? null
                    : await ContactThumbnailLoader.ResolveAsync(
                        request.Address,
                        request.IsGravatarEnabled,
                        request.IsFaviconEnabled,
                        cancellationToken).ConfigureAwait(false);
            }

            // Null means no brand logo, Gravatar or favicon: the initials placeholder is final.
            if (imagePath is null) return;

            var bytes = await File.ReadAllBytesAsync(imagePath, cancellationToken).ConfigureAwait(false);
            var bitmap = await DecodeAsync(bytes, request.DecodePixelSize).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            DispatcherQueue.TryEnqueue(() => _ = ApplyImageAsync(request, bitmap, cancellationToken));
        }
        catch (OperationCanceledException)
        {
            // Expected when the container recycles or unloads mid-load.
        }
        catch
        {
            // Any IO/decode failure leaves the initials placeholder in place.
        }
    }

    private static async Task<SoftwareBitmap> DecodeAsync(byte[] bytes, uint targetSize)
    {
        using var stream = new MemoryStream(bytes);
        var decoder = await BitmapDecoder.CreateAsync(stream.AsRandomAccessStream());

        var width = decoder.OrientedPixelWidth;
        var height = decoder.OrientedPixelHeight;
        var transform = new BitmapTransform { InterpolationMode = BitmapInterpolationMode.Fant };
        var shortSide = Math.Min(width, height);
        if (shortSide > targetSize && shortSide > 0)
        {
            var scale = (double)targetSize / shortSide;
            transform.ScaledWidth = Math.Max(1u, (uint)Math.Round(width * scale));
            transform.ScaledHeight = Math.Max(1u, (uint)Math.Round(height * scale));
        }

        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
    }

    private async Task ApplyImageAsync(LoadRequest request, SoftwareBitmap bitmap, CancellationToken cancellationToken)
    {
        try
        {
            // The initials stay until the picture is fully decoded and uploaded, so the circle never shows empty.
            // The bitmap is not disposed here: the image source may still read it after SetBitmapAsync returns.
            var source = new SoftwareBitmapSource();
            await source.SetBitmapAsync(bitmap);
            Remember(request.IdentityKey, source);

            // Both guards run on the UI thread, the only thread mutating this state:
            // a stale chain from a recycled identity fails one of the two checks.
            if (cancellationToken.IsCancellationRequested) return;
            if (!string.Equals(request.IdentityKey, _identityKey, StringComparison.Ordinal)) return;

            ShowPicture(source);
            _appliedImageKey = request.IdentityKey;
        }
        catch
        {
            // Undecodable cache payload; initials placeholder remains.
        }
    }

    private void ShowPicture(ImageSource source)
    {
        Initials = string.Empty;
        Background = new SolidColorBrush(Colors.Transparent);
        ProfilePicture = source;
    }

    private static ImageSource? TryGetDecoded(string key)
    {
        if (_decodedIndex is null || _decodedOrder is null || !_decodedIndex.TryGetValue(key, out var node))
            return null;

        _decodedOrder.Remove(node);
        _decodedOrder.AddFirst(node);
        return node.Value.Source;
    }

    private static void Remember(string key, ImageSource source)
    {
        _decodedIndex ??= new Dictionary<string, LinkedListNode<(string Key, ImageSource Source)>>(StringComparer.Ordinal);
        _decodedOrder ??= new LinkedList<(string Key, ImageSource Source)>();

        if (_decodedIndex.TryGetValue(key, out var existing))
            _decodedOrder.Remove(existing);

        _decodedIndex[key] = _decodedOrder.AddFirst((key, source));

        while (_decodedOrder.Count > DecodedCacheCapacity && _decodedOrder.Last is { } last)
        {
            _decodedOrder.RemoveLast();
            _decodedIndex.Remove(last.Value.Key);
        }
    }

    /// <summary>
    /// Everything the async load chain needs, snapshotted on the UI thread at
    /// load start — dependency properties are never read off-thread.
    /// </summary>
    private sealed record LoadRequest(
        string IdentityKey,
        string? Address,
        string? LocalImagePath,
        SenderMessageKey? Message,
        bool IsGravatarEnabled,
        bool IsFaviconEnabled,
        uint DecodePixelSize);
}
