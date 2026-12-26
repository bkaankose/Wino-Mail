#nullable enable
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Notifications;

/// <summary>
/// A rule while the user edits it. A null <paramref name="Sound"/> means the file at <paramref name="SoundFilePath"/>,
/// which is copied into the app only when the rule is saved.
/// </summary>
public sealed record CustomNotificationSoundDraft(
    CustomNotificationSoundCondition Condition,
    string Value,
    NotificationSoundEvent? Sound,
    string? SoundFilePath = null,
    string? SoundFileTitle = null);
