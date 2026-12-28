using System.Globalization;
using AppKit;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels.Collections;

namespace Wino.Mail.MacOS.Rendering;

/// <summary>
/// The Mac reply bubbles: the system's separator and accent colours, the reader's font and the reader header's date, or a
/// shorter one in a narrow reader. They open and close as the system's disclosure boxes do.
/// </summary>
internal static class AppKitReplyBubbles
{
    /// <param name="pictures">The contact pictures; null shows initials only.</param>
    public static ReplyBubblePresenter Create(EngineMailMessageReader reader, IPreferencesService preferences, IDispatcher dispatcher, ReplyPictureLoader? pictures)
        => new(reader, new ReplyBubbleDesign
        {
            CreateSheet = style => AppKitFoldRowTemplate.CreateSheet(style, Resolve(NSAppearance.NameAqua), Resolve(NSAppearance.NameDarkAqua), preferences.ReaderFont),
            HasDisclosureTriangle = true,
            TrimsReplies = true,
            Motion = TimeSpan.FromSeconds(0.2),
            FormatDate = date => MailRowPresentation.FormatReaderDate(date, preferences.MailTimeFormatPreference),
            FormatShortDate = date => MailRowPresentation.FormatShortReaderDate(date, preferences.MailTimeFormatPreference),
            UsesShortDate = static (style, width) => width < style switch
            {
                ConversationReplyStyle.CompactGroup => 640,
                ConversationReplyStyle.OneLine => 440,
                _ => 300
            },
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
