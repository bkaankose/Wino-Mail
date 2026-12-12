#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>One effective managed switch of an organization state.</summary>
public sealed record OrganizationManagedSetting(string Key, bool IsOn);

/// <summary>The API's group policy setting keys, plus <see cref="AppLockBlock"/> for the "Block until set" level.</summary>
public static class OrganizationManagedSettingKeys
{
    public const string AiDisabled = "aiDisabled";
    public const string RequireAppLock = "requireAppLock";
    public const string AppLockBlock = "appLockBlock";
    public const string BlockRemoteContent = "blockRemoteContent";
    public const string ConfirmLinks = "confirmLinks";
    public const string StripLinkTracking = "stripLinkTracking";
    public const string AttachmentSafety = "attachmentSafety";
    public const string ShowSenderAddress = "showSenderAddress";
    public const string HideNotificationContent = "hideNotificationContent";
    public const string TagExternalSenders = "tagExternalSenders";
    public const string ConfirmExternalRecipients = "confirmExternalRecipients";
    public const string RestrictAccountDomains = "restrictAccountDomains";
    public const string BlockCloudBackup = "blockCloudBackup";
    public const string BlockPushRelay = "blockPushRelay";
    public const string BlockReadReceipts = "blockReadReceipts";
    public const string BlockSenderPictureLookups = "blockSenderPictureLookups";
    public const string BlockExecutableAttachments = "blockExecutableAttachments";
    public const string SafetyTips = "safetyTips";
    public const string RequireUndoSend = "requireUndoSend";
    public const string ConfirmLargeSends = "confirmLargeSends";
}

/// <summary>
/// Short display names for <see cref="OrganizationManagedSettingKeys"/>, read inside "Turned on: {0}." and
/// "Turned off: {0}.". A name says what the setting does, never its state, so the notice can't read as a double
/// negative.
/// </summary>
public static class OrganizationPolicyNames
{
    public static string For(string key) => key switch
    {
        OrganizationManagedSettingKeys.AiDisabled => Translator.Business_PolicyName_AiDisabled,
        OrganizationManagedSettingKeys.RequireAppLock => Translator.Business_PolicyName_RequireAppLock,
        OrganizationManagedSettingKeys.AppLockBlock => Translator.Business_PolicyName_AppLockBlock,
        OrganizationManagedSettingKeys.BlockRemoteContent => Translator.Business_PolicyName_RemoteContent,
        OrganizationManagedSettingKeys.ConfirmLinks => Translator.Business_Managed_ConfirmLinks,
        OrganizationManagedSettingKeys.StripLinkTracking => Translator.Business_Managed_StripLinkTracking,
        OrganizationManagedSettingKeys.AttachmentSafety => Translator.Business_Managed_AttachmentSafety,
        OrganizationManagedSettingKeys.ShowSenderAddress => Translator.Business_Managed_ShowSenderAddress,
        OrganizationManagedSettingKeys.HideNotificationContent => Translator.Business_PolicyName_HideNotificationContent,
        OrganizationManagedSettingKeys.TagExternalSenders => Translator.Business_Managed_ExternalSenders,
        OrganizationManagedSettingKeys.ConfirmExternalRecipients => Translator.Business_Managed_ExternalRecipients,
        OrganizationManagedSettingKeys.RestrictAccountDomains => Translator.Business_PolicyName_AccountDomains,
        OrganizationManagedSettingKeys.BlockCloudBackup => Translator.Business_PolicyName_Backup,
        OrganizationManagedSettingKeys.BlockPushRelay => Translator.Business_PolicyName_PushRelay,
        OrganizationManagedSettingKeys.BlockReadReceipts => Translator.Business_PolicyName_ReadReceipts,
        OrganizationManagedSettingKeys.BlockSenderPictureLookups => Translator.Business_PolicyName_SenderPictures,
        OrganizationManagedSettingKeys.BlockExecutableAttachments => Translator.Business_PolicyName_ExecutableAttachments,
        OrganizationManagedSettingKeys.SafetyTips => Translator.Business_PolicyName_SafetyTips,
        OrganizationManagedSettingKeys.RequireUndoSend => Translator.Business_PolicyName_UndoSend,
        OrganizationManagedSettingKeys.ConfirmLargeSends => Translator.Business_PolicyName_LargeSends,
        _ => key
    };

    /// <summary>Up to <paramref name="limit"/> names joined with commas, then "and N more".</summary>
    public static string Join(IReadOnlyList<string> keys, int limit = 3)
    {
        if (keys.Count == 0)
            return string.Empty;

        var shown = string.Join(", ", keys.Take(limit).Select(For));
        return keys.Count > limit ? string.Format(Translator.Business_PolicyChanged_More, shown, keys.Count - limit) : shown;
    }

    /// <summary>"Turned on: …. Turned off: …." for a change; empty when nothing is named.</summary>
    /// <remarks>
    /// <see cref="OrganizationManagedSettingKeys.AiDisabled"/> is named "Wino Intelligence", the switch admins see on
    /// the website, so it is listed on the opposite side: the organization turning it on turns Wino Intelligence off.
    /// </remarks>
    public static string Describe(OrganizationPolicyChange change, int limit = 3)
    {
        var turnedOn = new List<string>();
        var turnedOff = new List<string>();
        foreach (var key in change.TurnedOnKeys ?? [])
            (IsInverted(key) ? turnedOff : turnedOn).Add(key);
        foreach (var key in change.TurnedOffKeys ?? [])
            (IsInverted(key) ? turnedOn : turnedOff).Add(key);

        var parts = new List<string>(2);
        if (turnedOn.Count > 0)
            parts.Add(string.Format(Translator.Business_PolicyChanged_TurnedOn, Join(turnedOn, limit)));
        if (turnedOff.Count > 0)
            parts.Add(string.Format(Translator.Business_PolicyChanged_TurnedOff, Join(turnedOff, limit)));

        return string.Join(" ", parts);
    }

    private static bool IsInverted(string key) => key == OrganizationManagedSettingKeys.AiDisabled;
}
