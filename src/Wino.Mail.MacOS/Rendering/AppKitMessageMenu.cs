using AppKit;
using Wino.Tuval.AppKit;

namespace Wino.Mail.MacOS.Rendering;

/// <summary>The context menu of a message in the reader or the composer.</summary>
internal static class AppKitMessageMenu
{
    /// <summary>
    /// An empty menu in the message's own light or dark appearance. The system's menu is glass that takes in what is behind
    /// it: in the app's appearance over a message with the other one, it turns grey and its text is hard to read.
    /// </summary>
    public static NSMenu Create(MailView view)
    {
        var canvas = view.Composer?.GetFrame().CanvasColor ?? view.Reader?.GetFrame().CanvasColor;
        return new NSMenu
        {
            AutoEnablesItems = false,
            Appearance = canvas is { A: > 0 } color
                ? NSAppearance.GetAppearance((color.R * 0.299) + (color.G * 0.587) + (color.B * 0.114) < 128 ? NSAppearance.NameDarkAqua : NSAppearance.NameAqua)
                : view.EffectiveAppearance
        };
    }
}
