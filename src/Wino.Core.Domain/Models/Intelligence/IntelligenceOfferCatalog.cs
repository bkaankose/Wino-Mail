#nullable enable
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Intelligence;

public enum IntelligenceFeature
{
    Assistant,
    SmartLabelsAndBriefing,
    Writing,
}

/// <summary>One feature of the Wino Intelligence subscription as the settings page lists it.</summary>
public sealed record IntelligencePerk(IntelligenceFeature Feature, WinoIconGlyph Icon, string Title, string Description);

/// <summary>
/// The features one monthly allowance covers. There are no per-feature numbers: every feature spends the same allowance.
/// </summary>
public static class IntelligenceOfferCatalog
{
    public static IntelligencePerk[] CreatePerks() =>
    [
        new(IntelligenceFeature.Assistant, WinoIconGlyph.Microphone,
            Translator.WinoIntelligence_Voice_Title,
            Translator.WinoIntelligence_Feature_Assistant_Description),
        new(IntelligenceFeature.SmartLabelsAndBriefing, WinoIconGlyph.Tag,
            Translator.WinoIntelligence_Feature_Labels_Title,
            Translator.WinoIntelligence_Feature_Labels_Description),
        new(IntelligenceFeature.Writing, WinoIconGlyph.Translate,
            Translator.WinoIntelligence_Languages_Title,
            Translator.WinoIntelligence_Feature_Writing_Description),
    ];
}
