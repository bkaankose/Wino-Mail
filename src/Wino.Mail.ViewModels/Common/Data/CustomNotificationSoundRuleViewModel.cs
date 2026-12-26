#nullable enable
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Notifications;

namespace Wino.Mail.ViewModels.Common.Data;

/// <summary>A row of the Custom notifications page.</summary>
public sealed partial class CustomNotificationSoundRuleViewModel(CustomNotificationSoundRule rule)
{
    public CustomNotificationSoundRule Rule { get; } = rule;

    public string ConditionText { get; } = string.Format(
        rule.Condition == CustomNotificationSoundCondition.Sender
            ? Translator.NotificationSettings_Mail_Custom_SenderSummary
            : Translator.NotificationSettings_Mail_Custom_SubjectSummary,
        rule.Value);

    public string SoundText { get; } = rule.Sound is { } sound
        ? NotificationSoundOption.GetDisplayText(sound)
        : rule.SoundFileTitle ?? string.Empty;

    public string AutomationName => string.Format(Translator.Accessibility_ItemAction, ConditionText, SoundText);
    public string EditAutomationName => string.Format(Translator.Accessibility_ItemAction, Translator.Buttons_Edit, ConditionText);
    public string DeleteAutomationName => string.Format(Translator.Accessibility_ItemAction, Translator.Buttons_Delete, ConditionText);

    public override string ToString() => AutomationName;
}
