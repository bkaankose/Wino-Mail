using Wino.Core.Domain.Interfaces;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels.Collections;

namespace Wino.Mail.Linux.Rendering;

/// <summary>The Linux reply bubbles: Adwaita cards in the app's accent colour with the reader header's date.</summary>
internal static class AdwaitaReplyBubbles
{
    /// <param name="pictures">The contact pictures; null shows initials only.</param>
    public static ReplyBubblePresenter Create(EngineMailMessageReader reader, LinuxEngineSystemSettings settings, IPreferencesService preferences,
        IDispatcher dispatcher, ReplyPictureLoader? pictures)
        => new(reader, new ReplyBubbleDesign
        {
            CreateSheet = style => AdwaitaFoldRowTemplate.CreateSheet(style, settings.AccentHex),
            FormatDate = date => MailRowPresentation.FormatReaderDate(date, preferences.MailTimeFormatPreference),
            CreatePicture = StoredReplyPictures.Create,
            Pictures = pictures
        }, preferences, dispatcher);
}
