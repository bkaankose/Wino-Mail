using System;
using System.IO;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Core;
using Wino.Services;
using Wino.Tuval.Primitives;

namespace Wino.Mail.Rendering;

/// <summary>
/// The senders of replies for the heads whose contact pictures are the shared palette and the thumbnail service's files:
/// the contact's photo, the account's own picture, then Gravatar and the website's icon as the settings allow.
/// </summary>
public sealed class StoredReplyPictures(IContactService contacts, IPictureStorageService storage, AccountSenderPictureDirectory accountPictures, IThumbnailService thumbnails)
{
    private const long MaxImageBytes = 4 * 1024 * 1024;

    /// <param name="accountId">The account whose contacts are searched first.</param>
    public ReplyPictureLoader CreateLoader(Func<Guid?> accountId, IDispatcher dispatcher)
        => new((name, address) => FindAsync(accountId(), address), Create, dispatcher);

    /// <summary>The initials and the colour <c>WinoContactPicture</c> shows for the same person.</summary>
    public static ReplyPicture Create(string? name, string? address, byte[]? image)
    {
        var color = ContactPictureAppearance.PaletteColor(string.IsNullOrWhiteSpace(address) ? name : address);
        return new ReplyPicture(ContactPictureAppearance.Initials(string.IsNullOrWhiteSpace(name) ? address : name),
            new Rgba((byte)(color >> 16), (byte)(color >> 8), (byte)color, 255), image);
    }

    private async Task<ReplySender?> FindAsync(Guid? accountId, string address)
    {
        var contact = await contacts.GetContactByAddressAsync(accountId, address).ConfigureAwait(false);
        var path = (contact?.ContactPictureFileId is { } fileId ? storage.GetPicturePath(PictureKind.Contact, fileId) : null)
            ?? accountPictures.GetProfilePicturePath(address);
        byte[]? image = null;

        try
        {
            path ??= (await thumbnails.GetThumbnailAsync(address, awaitLoad: true).ConfigureAwait(false))?.FilePath;

            if (path is not null && new FileInfo(path) is { Exists: true, Length: > 0 and <= MaxImageBytes })
                image = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "A contact picture for a reply could not be read.");
        }

        return new ReplySender(contact?.Name, image);
    }
}
