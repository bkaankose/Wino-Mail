using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.ContactPicture;
using Wino.Mail.Controls.Core;
using Wino.Mail.Rendering;
using Wino.Mail.WinUI.Controls;
using Wino.Mail.WinUI.Helpers;
using Wino.Tuval.Primitives;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>The Windows reply bubbles: the theme's colours, the reader header's date and the app's contact pictures.</summary>
internal static class FluentReplyBubbles
{
    private const uint PicturePixelSize = 96;

    /// <param name="accountId">The account whose contacts are searched first; null shows initials only.</param>
    public static ReplyBubblePresenter Create(EngineMailMessageReader reader, ReplyBubblePalette palette, IPreferencesService preferencesService, IContactService? contactService, Func<Guid?>? accountId)
    {
        var dispatcher = new QueueDispatcher(palette.DispatcherQueue);
        var presenter = new ReplyBubblePresenter(reader, new ReplyBubbleDesign
        {
            CreateSheet = style => FluentFoldRowTemplate.CreateSheet(style, palette.GetLightColors(), palette.GetDarkColors()),
            FormatDate = date => XamlHelpers.GetCreationDateString(date, preferencesService.MailTimeFormatPreference),
            CreatePicture = CreatePicture,
            Pictures = contactService is not null && accountId is not null
                ? new ReplyPictureLoader((name, address) => FindAsync(contactService, preferencesService, accountId(), name, address), CreatePicture, dispatcher)
                : null
        }, preferencesService, dispatcher);

        palette.Loaded += (_, _) => presenter.Apply();
        palette.ActualThemeChanged += (_, _) => presenter.Apply();
        presenter.Apply();
        return presenter;
    }

    private static ReplyPicture CreatePicture(string? name, string? address, byte[]? image)
    {
        var color = ContactPictureImages.GetBackgroundColor(name, address);
        return new ReplyPicture(ContactPictureImages.GetInitials(name, address), new Rgba(color.R, color.G, color.B, 255), image);
    }

    private static async Task<ReplySender?> FindAsync(IContactService contactService, IPreferencesService preferencesService, Guid? accountId, string name, string address)
    {
        var contact = await contactService.GetContactByAddressAsync(accountId, address).ConfigureAwait(false);

        if (XamlHelpers.GetContactPicture(contact, name, address) is not IContactPicture identity)
            return null;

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

        return new ReplySender(identity.Name, image);
    }

    private sealed class QueueDispatcher(DispatcherQueue queue) : IDispatcher
    {
        public Task ExecuteOnUIThread(Action action)
        {
            queue.TryEnqueue(DispatcherQueuePriority.Low, () => action());
            return Task.CompletedTask;
        }
    }
}
