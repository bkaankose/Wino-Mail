#nullable enable
using Wino.Core.Domain;

namespace Wino.Mail.ViewModels.Data;

/// <summary>A local folder color: the chip background and the text drawn on it, from the mail category palette.</summary>
public sealed class FolderColorOption(string displayName, string backgroundColorHex, string textColorHex)
{
    public string DisplayName { get; } = displayName;

    public string BackgroundColorHex { get; } = backgroundColorHex;

    public string TextColorHex { get; } = textColorHex;

    /// <summary>Built on each call, so the names follow the current language.</summary>
    public static FolderColorOption[] CreateAll() =>
    [
        new(Translator.AccountGroupColor_Red, "#FEE2E2", "#991B1B"),
        new(Translator.AccountGroupColor_Orange, "#FFEDD5", "#9A3412"),
        new(Translator.AccountGroupColor_Amber, "#FEF3C7", "#92400E"),
        new(Translator.AccountGroupColor_Lime, "#ECFCCB", "#3F6212"),
        new(Translator.AccountGroupColor_Green, "#DCFCE7", "#166534"),
        new(Translator.AccountGroupColor_Teal, "#CCFBF1", "#115E59"),
        new(Translator.AccountGroupColor_Cyan, "#CFFAFE", "#155E75"),
        new(Translator.AccountGroupColor_Blue, "#DBEAFE", "#1D4ED8"),
        new(Translator.AccountGroupColor_Indigo, "#E0E7FF", "#4338CA"),
        new(Translator.AccountGroupColor_Violet, "#DDD6FE", "#5B21B6"),
        new(Translator.AccountGroupColor_Purple, "#F3E8FF", "#7E22CE"),
        new(Translator.AccountGroupColor_Pink, "#FCE7F3", "#9D174D")
    ];
}
