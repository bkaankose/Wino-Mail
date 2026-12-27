using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;
using Wino.Mail.Controls.Core;

namespace Wino.Mail.Controls.ContactPicture;

/// <summary>
/// The picture and the initials <see cref="WinoContactPicture"/> shows for a contact, for a surface that is not XAML.
/// </summary>
public static class ContactPictureImages
{
    public static string GetInitials(string? name, string? address) => ContactVisual.GetInitials(name, address);

    public static Color GetBackgroundColor(string? name, string? address)
        => ContactVisual.GetBackgroundColor(string.IsNullOrWhiteSpace(name) ? address?.Trim().ToLowerInvariant() ?? string.Empty : name.Trim());

    /// <summary>The contact's picture as a small PNG, or null when only initials are shown.</summary>
    public static async Task<byte[]?> LoadPngAsync(IContactPicture contact, bool isGravatarEnabled, bool isFaviconEnabled, uint pixelSize, CancellationToken cancellationToken)
    {
        var path = await ResolvePathAsync(contact.LocalImagePath, contact.Address, null, isGravatarEnabled, isFaviconEnabled, cancellationToken).ConfigureAwait(false);
        if (path is null) return null;

        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        using var bitmap = await DecodeAsync(bytes, pixelSize).ConfigureAwait(false);
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();

        var png = new byte[stream.Size];
        stream.Seek(0);
        using var reader = new DataReader(stream);
        await reader.LoadAsync((uint)png.Length);
        reader.ReadBytes(png);
        return png;
    }

    /// <summary>The local picture, then the brand logo of <paramref name="message"/>, then Gravatar and the favicon.</summary>
    internal static async Task<string?> ResolvePathAsync(string? localImagePath, string? address, SenderMessageKey? message, bool isGravatarEnabled, bool isFaviconEnabled, CancellationToken cancellationToken)
    {
        if (File.Exists(localImagePath)) return localImagePath;
        if (string.IsNullOrWhiteSpace(address)) return null;

        if (message is not null && ContactThumbnailLoader.BrandLogoResolver is { } brandLogo &&
            await brandLogo(message, address, cancellationToken).ConfigureAwait(false) is { } logo && File.Exists(logo))
        {
            return logo;
        }

        return await ContactThumbnailLoader.ResolveAsync(address, isGravatarEnabled, isFaviconEnabled, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<SoftwareBitmap> DecodeAsync(byte[] bytes, uint targetSize)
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
}
