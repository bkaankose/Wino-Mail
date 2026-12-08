using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Wino.Core.Domain.Models.WhatsNew;

/// <summary>One feature card in the What's New window.</summary>
public class WhatsNewFeature
{
    /// <summary>
    /// File name of the illustration under Assets\WhatsNew, e.g. "colorful-icon-style.png". After loading, macOS
    /// and Linux point it at their own picture ("macos/colorful-icon-style.png") when the release has one.
    /// </summary>
    [JsonPropertyName("image")]
    public string Image { get; set; } = string.Empty;

    /// <summary>Optional animated GIF of the same scene. Only Windows plays it; the other apps keep showing <see cref="Image"/>.</summary>
    [JsonPropertyName("animation")]
    public string Animation { get; set; } = string.Empty;

    /// <summary>
    /// Desktop platforms that have the feature ("windows", "macos", "linux"). Empty means every platform,
    /// which is how every file written before per-platform pictures reads.
    /// </summary>
    [JsonPropertyName("platforms")]
    public List<string> Platforms { get; set; } = [];

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonIgnore]
    public string ImageUri
    {
        get
        {
            var file = string.IsNullOrWhiteSpace(Animation) ? Image : Animation;
            return string.IsNullOrWhiteSpace(file) ? string.Empty : $"ms-appx:///Assets/WhatsNew/{file}";
        }
    }

    [JsonIgnore]
    public string AccessibilityName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Title))
                return Description ?? string.Empty;

            if (string.IsNullOrWhiteSpace(Description))
                return Title;

            return $"{Title}. {Description}";
        }
    }
}
