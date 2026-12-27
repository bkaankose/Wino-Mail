using System.Globalization;
using AppKit;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels.Collections;

namespace Wino.Mail.MacOS.Rendering;

/// <summary>The Mac reply bubbles: the system's separator and accent colours and the reader header's date.</summary>
internal static class AppKitReplyBubbles
{
    /// <param name="pictures">The contact pictures; null shows initials only.</param>
    public static ReplyBubblePresenter Create(EngineMailMessageReader reader, IPreferencesService preferences, IDispatcher dispatcher, ReplyPictureLoader? pictures)
        => new(reader, new ReplyBubbleDesign
        {
            CreateSheet = style => AppKitFoldRowTemplate.CreateSheet(style, Resolve(NSAppearance.NameAqua), Resolve(NSAppearance.NameDarkAqua)),
            FormatDate = date => MailRowPresentation.FormatReaderDate(date, preferences.MailTimeFormatPreference),
            CreatePicture = StoredReplyPictures.Create,
            Pictures = pictures
        }, preferences, dispatcher);

    // A dynamic colour has a value only under an appearance, and the message can have the one the window does not.
    private static ReplyBubbleColors Resolve(Foundation.NSString appearanceName)
    {
        var colors = new ReplyBubbleColors("rgba(127, 127, 127, 0.3)", "#0a84ff");
        NSAppearance.GetAppearance(appearanceName)?.PerformAsCurrentDrawingAppearance(
            () => colors = new ReplyBubbleColors(Css(NSColor.Separator) ?? colors.Separator, Css(NSColor.ControlAccent) ?? colors.Accent));
        return colors;
    }

    private static string? Css(NSColor color)
    {
        if (color.UsingColorSpace(NSColorSpace.SRGBColorSpace) is not { } srgb) return null;
        srgb.GetRgba(out var red, out var green, out var blue, out var alpha);
        return string.Create(CultureInfo.InvariantCulture, $"rgba({red * 255:0}, {green * 255:0}, {blue * 255:0}, {(double)alpha:0.####})");
    }
}
