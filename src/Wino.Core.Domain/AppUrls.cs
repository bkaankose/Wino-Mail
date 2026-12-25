namespace Wino.Core.Domain;

public static class AppUrls
{
    public const string Website = "https://www.winomail.app";
    public const string Discord = "https://discord.gg/windows-apps-hub-714581497222398064";
    public const string GitHub = "https://github.com/bkaankose/Wino-Mail/";
    public const string ProductHunt = "https://www.producthunt.com/products/wino-mail";
    public const string PrivacyPolicy = "https://www.winomail.app/support/privacy";
    /// <summary>Apple's standard EULA, which App Store builds use as their Terms of Use (guideline 3.1.2).</summary>
    public const string AppleStandardEula = "https://www.apple.com/legal/internet-services/itunes/dev/stdeula/";

    /// <summary>The privacy policy without site chrome, for the acceptance surfaces inside the apps (dialogs and sheets).</summary>
    public const string PrivacyPolicyEmbedded = "https://www.winomail.app/privacy/plain";
    /// <summary>Website page that deletes the Wino Account after sign-in (App Store guideline 5.1.1(v)).</summary>
    public const string WinoAccountDeletion = "https://www.winomail.app/account/delete";
    public const string SupportEmailAddress = "support@winomail.app";
    public const string SupportEmail = "mailto:" + SupportEmailAddress;
    public const string Paypal = "https://paypal.me/bkaankose?country.x=PL&locale.x=en_US";
}
