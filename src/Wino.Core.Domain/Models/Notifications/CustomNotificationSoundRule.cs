#nullable enable
using System.Text.Json.Serialization;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Notifications;

/// <summary>
/// One condition and the sound a received mail that meets it plays. A null <paramref name="Sound"/> means the user's
/// own file: <paramref name="SoundFileName"/> in the app's sound folder, shown as <paramref name="SoundFileTitle"/>.
/// </summary>
// The JSON names are one letter because Windows limits one stored setting to 8 KB.
public sealed record CustomNotificationSoundRule(
    [property: JsonPropertyName("c")] CustomNotificationSoundCondition Condition,
    [property: JsonPropertyName("v")] string Value,
    [property: JsonPropertyName("s")] NotificationSoundEvent? Sound = null,
    [property: JsonPropertyName("f")] string? SoundFileName = null,
    [property: JsonPropertyName("t")] string? SoundFileTitle = null);
