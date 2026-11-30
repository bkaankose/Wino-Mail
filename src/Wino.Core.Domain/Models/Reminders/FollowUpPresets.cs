#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Reminders;

public enum FollowUpPresetKind
{
    OneDay,
    ThreeDays,
    OneWeek
}

public sealed record FollowUpPreset(FollowUpPresetKind Kind, string Title, DateTime Local, int Days);

/// <summary>The waiting times "Remind me if no reply" offers in menus, the dialog and the composer.</summary>
public static class FollowUpPresets
{
    public static List<FollowUpPreset> For(DateTime nowLocal) =>
    [
        new(FollowUpPresetKind.OneDay, Translator.MailFollowUp_PresetOneDay, nowLocal.AddDays(1), 1),
        new(FollowUpPresetKind.ThreeDays, Translator.MailFollowUp_PresetThreeDays, nowLocal.AddDays(3), 3),
        new(FollowUpPresetKind.OneWeek, Translator.MailFollowUp_PresetOneWeek, nowLocal.AddDays(7), 7)
    ];
}
