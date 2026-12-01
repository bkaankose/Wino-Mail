using UIKit;
using Wino.Core.Domain;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// The Settings sheet's chrome, installed by its pages (the sheet's navigation controller belongs to the shell host):
/// a plain page surface (the theme wallpaper never shows behind Settings), translucent bars, and a Done button on the
/// stack's first page that closes Settings through the shared router.
/// </summary>
public static class SettingsSheetChrome
{
    private const int ChromeTag = 0x5E771;

    /// <summary>Closes the Settings sheet and releases its pages (set when services are ready).</summary>
    public static Func<Task>? Close { get; set; }

    public static void Install(UINavigationController? navigation)
    {
        if (navigation?.View is not { } root) return;

        if (root.Tag != ChromeTag)
        {
            root.Tag = ChromeTag;
            root.BackgroundColor = WinoSettingsStyle.PageFill;

            var scrolled = new UINavigationBarAppearance();
            scrolled.ConfigureWithDefaultBackground();
            var edge = new UINavigationBarAppearance();
            edge.ConfigureWithTransparentBackground();
            navigation.NavigationBar.StandardAppearance = scrolled;
            navigation.NavigationBar.ScrollEdgeAppearance = edge;
            navigation.NavigationBar.CompactAppearance = scrolled;
        }

        if (navigation.ViewControllers is { Length: > 0 } pages && pages[0].NavigationItem is { } first && first.LeftBarButtonItem is null)
        {
            var done = new UIBarButtonItem(UIBarButtonSystemItem.Close, (_, _) => _ = CloseAsync());
            done.AccessibilityLabel = Translator.Buttons_Done;
            first.LeftBarButtonItem = done;
        }
    }

    private static async Task CloseAsync()
    {
        try
        {
            if (Close is { } close) await close();
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Could not close Settings.");
        }
    }
}
