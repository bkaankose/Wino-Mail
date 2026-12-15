using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.Onboarding;

/// <summary>
/// The review step's account name headline: a borderless 28 px entry with a dashed underline that turns solid accent
/// while focused and red with the <c>error</c> class, and the shake that marks a refused name. Named colours only.
/// </summary>
internal static class AccountNameTitleStyle
{
    public const string Entry = "wino-account-name-title";
    public const string ColorDot = "wino-account-name-color-dot";
    public const string ColorDotEmpty = "wino-account-name-color-dot-empty";
    public const string ShakeA = "wino-account-name-shake-a";
    public const string ShakeB = "wino-account-name-shake-b";
    public const uint ShakeMilliseconds = 420;

    // Two classes with the same keyframes under different names: swapping them restarts the animation.
    private const string Css = """
        entry.wino-account-name-title, entry.wino-account-name-title:focus-within {
          background: none; box-shadow: none; outline: none; border-radius: 0;
          min-height: 48px; padding: 0 4px 2px 4px;
          font-size: 28px; font-weight: 600;
          border-bottom: 2px dashed alpha(currentColor, 0.4);
        }
        entry.wino-account-name-title:focus-within { border-bottom: 2px solid @accent_bg_color; }
        entry.wino-account-name-title.error, entry.wino-account-name-title.error:focus-within { color: @error_color; border-bottom: 2px solid @error_color; }
        entry.wino-account-name-title.error > text > placeholder { color: alpha(@error_color, 0.8); }
        .wino-account-name-color-dot { min-width: 18px; min-height: 18px; border-radius: 999px; box-shadow: inset 0 0 0 1px alpha(currentColor, 0.15); }
        .wino-account-name-color-dot.wino-account-name-color-dot-empty { box-shadow: inset 0 0 0 1.5px alpha(currentColor, 0.6); }
        @keyframes wino-account-name-shake-a {
          0% { transform: translateX(0); } 14.3% { transform: translateX(-12px); } 28.6% { transform: translateX(12px); }
          42.9% { transform: translateX(-9px); } 57.1% { transform: translateX(9px); } 71.4% { transform: translateX(-5px); }
          85.7% { transform: translateX(5px); } 100% { transform: translateX(0); }
        }
        @keyframes wino-account-name-shake-b {
          0% { transform: translateX(0); } 14.3% { transform: translateX(-12px); } 28.6% { transform: translateX(12px); }
          42.9% { transform: translateX(-9px); } 57.1% { transform: translateX(9px); } 71.4% { transform: translateX(-5px); }
          85.7% { transform: translateX(5px); } 100% { transform: translateX(0); }
        }
        .wino-account-name-shake-a { animation: wino-account-name-shake-a 420ms linear 1; }
        .wino-account-name-shake-b { animation: wino-account-name-shake-b 420ms linear 1; }
        """;

    private static Gtk.CssProvider? _provider;

    public static void Ensure()
    {
        if (_provider is not null || Gdk.Display.GetDefault() is not { } display) return;
        var provider = Gtk.CssProvider.New();
        provider.LoadFromString(Css);
        Gtk.StyleContext.AddProviderForDisplay(display, provider, WinoStyle.ApplicationPriority);
        _provider = provider;
    }
}
