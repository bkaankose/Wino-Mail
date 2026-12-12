using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Organizations;
using Wino.Core.Domain.Models.Reader;
using Wino.Core.Domain.Models.Tasks;
using Wino.Core.Domain.Messaging.Client.Shell;

namespace Wino.Services;

public partial class PreferencesService : ObservableObject, IPreferencesService
{
    private const string LegacyRenderImagesKey = "RenderImages";

    private readonly IConfigurationService _configurationService;
    private readonly IMessenger _messenger;
    private readonly IOrganizationPolicyProvider _organizationPolicy;

    public PreferencesService(IConfigurationService configurationService, IMessenger messenger, IOrganizationPolicyProvider organizationPolicy, IAppLockService appLockService = null)
    {
        _configurationService = configurationService;
        _messenger = messenger;
        _organizationPolicy = organizationPolicy;
        _appLockService = appLockService;
    }

    private readonly IAppLockService _appLockService;

    /// <summary>Wino Business "Block until set": notifications name nothing until the required app lock is set.</summary>
    private bool IsAppLockSetupPending
        => Organization.IsAppLockBlocking && _appLockService is { IsSupported: true, IsEnabled: false };

    // A Wino Business policy overrides what these getters return without touching the stored choice, so leaving the
    // organization restores it. No change notification is raised by the getters: the policy changes on a background
    // thread, and pages that show these values refresh on OrganizationStateChangedMessage instead. The data controls
    // that background services react to (relay, read receipts, sender pictures) are announced by
    // RefreshManagedPreferences, which the shell calls on the UI thread.
    private bool IsRemoteContentManaged => _organizationPolicy.Current.BlockRemoteContent;
    private OrganizationState Organization => _organizationPolicy.Current;

    public bool IsSyncMethodManaged => Organization.BlockPushRelay;

    public bool IsReadReceiptManaged => Organization.BlockReadReceipts;

    public bool AreSenderPictureLookupsBlocked => Organization.BlockSenderPictureLookups;

    public bool AreExecutableAttachmentsBlocked => Organization.BlockExecutableAttachments;

    private (bool Relay, bool ReadReceipts, bool SenderPictures) _appliedDataControls;

    public void RefreshManagedPreferences()
    {
        var organization = Organization;
        var current = (organization.BlockPushRelay, organization.BlockReadReceipts, organization.BlockSenderPictureLookups);
        var previous = _appliedDataControls;
        if (current == previous)
            return;

        _appliedDataControls = current;

        if (current.Item1 != previous.Relay)
            OnPropertyChanged(nameof(SyncMethod));
        if (current.Item2 != previous.ReadReceipts)
            OnPropertyChanged(nameof(ReadReceiptResponseMode));
        if (current.Item3 != previous.SenderPictures)
        {
            OnPropertyChanged(nameof(IsGravatarEnabled));
            OnPropertyChanged(nameof(IsFaviconEnabled));
        }
    }

    public event EventHandler<string>? PreferenceChanged;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        var propertyName = e.PropertyName ?? string.Empty;

        PreferenceChanged?.Invoke(this, propertyName);
        _messenger.Send(new PreferenceChangedMessage(propertyName));
    }

    private void SaveProperty(string propertyName, object? value) => _configurationService.Set(propertyName, value ?? string.Empty);

    private void SetPropertyAndSave(string propertyName, object? value)
    {
        _configurationService.Set(propertyName, value ?? string.Empty);

        OnPropertyChanged(propertyName);
    }

    /// <summary>
    /// Reads an enum preference, falling back when the stored value is not a member. Stored values
    /// survive renames and reorderings badly, so never trust them blindly.
    /// </summary>
    private TEnum GetDefinedEnum<TEnum>(string propertyName, TEnum fallback) where TEnum : struct, Enum
        => GetDefinedValue(_configurationService.Get(propertyName, fallback), fallback);

    private static TEnum GetDefinedValue<TEnum>(TEnum value, TEnum fallback) where TEnum : struct, Enum
        => Enum.IsDefined(value) ? value : fallback;

    public MailRenderingOptions GetRenderingOptions()
        => new MailRenderingOptions()
        {
            RemoteContent = RemoteContentMode,
            RenderPlaintextLinks = RenderPlaintextLinks,
            FoldEarlierMessages = IsReaderFoldingEnabled,
            FoldConversation = IsReaderFoldingEnabled && IsConversationFoldingEnabled,
            FindStructuredData = IsActionCardsEnabled,
            FindDates = IsDateDetectionEnabled
        };

    public string ExportPreferences()
    {
        var settings = new Dictionary<string, object?>(StringComparer.Ordinal);

        foreach (var property in GetSyncablePreferenceProperties())
        {
            settings[property.Name] = property.Getter(this);
        }

        if (IsRemoteContentManaged)
        {
            settings[nameof(RemoteContentMode)] = StoredRemoteContentMode;
            settings[nameof(LoadRemoteContentFromContacts)] = _configurationService.Get(nameof(LoadRemoteContentFromContacts), false);
            settings[nameof(LoadRemoteContentFromRecipients)] = _configurationService.Get(nameof(LoadRemoteContentFromRecipients), false);
        }

        var organization = Organization;
        if (organization.StripLinkTracking)
            settings[nameof(StripLinkTrackingParameters)] = _configurationService.Get(nameof(StripLinkTrackingParameters), true);
        if (organization.ConfirmLinks)
            settings[nameof(ConfirmBeforeOpeningLinks)] = _configurationService.Get(nameof(ConfirmBeforeOpeningLinks), false);
        if (organization.ShowSenderAddress)
            settings[nameof(AlwaysShowSenderAddress)] = _configurationService.Get(nameof(AlwaysShowSenderAddress), false);
        if (organization.AttachmentSafety)
        {
            settings[nameof(WarnBeforeOpeningExecutableAttachments)] = _configurationService.Get(nameof(WarnBeforeOpeningExecutableAttachments), true);
            settings[nameof(CheckAttachmentsWithPlatformSecurity)] = _configurationService.Get(nameof(CheckAttachmentsWithPlatformSecurity), true);
        }
        if (organization.HideNotificationContent)
            settings[nameof(MailNotificationContent)] = StoredMailNotificationContent;
        if (organization.BlockPushRelay && settings.ContainsKey(nameof(SyncMethod)))
            settings[nameof(SyncMethod)] = GetDefinedEnum(nameof(SyncMethod), SyncMethod.Relay);
        if (organization.BlockReadReceipts && settings.ContainsKey(nameof(ReadReceiptResponseMode)))
            settings[nameof(ReadReceiptResponseMode)] = _configurationService.Get(nameof(ReadReceiptResponseMode), ReadReceiptResponseMode.Ask);
        if (organization.BlockSenderPictureLookups)
        {
            if (settings.ContainsKey(nameof(IsGravatarEnabled)))
                settings[nameof(IsGravatarEnabled)] = _configurationService.Get(nameof(IsGravatarEnabled), true);
            if (settings.ContainsKey(nameof(IsFaviconEnabled)))
                settings[nameof(IsFaviconEnabled)] = _configurationService.Get(nameof(IsFaviconEnabled), true);
        }
        if (organization.RequireUndoSend)
        {
            if (settings.ContainsKey(nameof(IsUndoSendingDraftsEnabled)))
                settings[nameof(IsUndoSendingDraftsEnabled)] = _configurationService.Get(nameof(IsUndoSendingDraftsEnabled), true);
            if (settings.ContainsKey(nameof(UndoSendingDraftsIntervalInSeconds)))
                settings[nameof(UndoSendingDraftsIntervalInSeconds)] = _configurationService.Get(nameof(UndoSendingDraftsIntervalInSeconds), 3);
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();

            foreach (var setting in settings)
            {
                WritePreferenceValue(writer, setting.Key, setting.Value);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public (int appliedCount, int failedCount) ImportPreferences(string settingsJson)
    {
        using var document = JsonDocument.Parse(settingsJson);
        var rootElement = document.RootElement;
        var appliedCount = 0;
        var failedCount = 0;
        var hasAppCloseBehavior = rootElement.TryGetProperty(nameof(IPreferencesService.AppCloseBehavior), out var appCloseBehaviorElement)
                                  && appCloseBehaviorElement.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined;

        if (!rootElement.TryGetProperty(nameof(IPreferencesService.RemoteContentMode), out _)
            && rootElement.TryGetProperty(LegacyRenderImagesKey, out var renderImagesElement)
            && renderImagesElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            RemoteContentMode = MapLegacyRenderImages(renderImagesElement.GetBoolean());
            appliedCount++;
        }

        _isImportingPreferences = true;
        try
        {
            foreach (var property in GetSyncablePreferenceProperties())
            {
                if (hasAppCloseBehavior && property.Name == nameof(IPreferencesService.IsSystemTrayIconEnabled))
                {
                    continue;
                }

                if (!rootElement.TryGetProperty(property.Name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    continue;
                }

                try
                {
                    property.Setter(this, ReadPreferenceValue(property.PropertyType, value));
                    appliedCount++;
                }
                catch (Exception)
                {
                    failedCount++;
                }
            }
        }
        finally
        {
            _isImportingPreferences = false;
        }

        return (appliedCount, failedCount);
    }

    public WinoIconStyle IconStyle
    {
        get => _configurationService.Get(nameof(IconStyle), WinoIconStyle.Monochrome);
        set => SetPropertyAndSave(nameof(IconStyle), value);
    }

    public ModeSwitcherStyle ModeSwitcherStyle
    {
        get => GetDefinedEnum(nameof(ModeSwitcherStyle), ModeSwitcherStyle.Underline);
        set => SetPropertyAndSave(nameof(ModeSwitcherStyle), value);
    }

    public MailFolderNavigationStyle MailFolderNavigationStyle
    {
        get => GetDefinedEnum(nameof(MailFolderNavigationStyle), MailFolderNavigationStyle.OneAccount);
        set => SetPropertyAndSave(nameof(MailFolderNavigationStyle), value);
    }

    public MailListDisplayMode MailItemDisplayMode
    {
        get => _configurationService.Get(nameof(MailItemDisplayMode), MailListDisplayMode.Spacious);
        set => SetPropertyAndSave(nameof(MailItemDisplayMode), value);
    }

    public bool IsMailItemDisplayModeChosen => _configurationService.Contains(nameof(MailItemDisplayMode));

    public bool IsCompactAccountMenuItemEnabled
    {
        get => _configurationService.Get(nameof(IsCompactAccountMenuItemEnabled), false);
        set => SetPropertyAndSave(nameof(IsCompactAccountMenuItemEnabled), value);
    }

    public bool IsDailyBriefingShowingIgnored
    {
        get => _configurationService.Get(nameof(IsDailyBriefingShowingIgnored), false);
        set => SetPropertyAndSave(nameof(IsDailyBriefingShowingIgnored), value);
    }

    public bool IsAgendaPaneEnabled
    {
        get => _configurationService.Get(nameof(IsAgendaPaneEnabled), true);
        set => SetPropertyAndSave(nameof(IsAgendaPaneEnabled), value);
    }

    public bool IsHardDeleteProtectionEnabled
    {
        get => _configurationService.Get(nameof(IsHardDeleteProtectionEnabled), true);
        set => SetPropertyAndSave(nameof(IsHardDeleteProtectionEnabled), value);
    }

    public bool IsShowEmptyJunkFolderEnabled
    {
        get => _configurationService.Get(nameof(IsShowEmptyJunkFolderEnabled), false);
        set => SetPropertyAndSave(nameof(IsShowEmptyJunkFolderEnabled), value);
    }

    public bool IsThreadingEnabled
    {
        get => _configurationService.Get(nameof(IsThreadingEnabled), true);
        set => SetPropertyAndSave(nameof(IsThreadingEnabled), value);
    }

    public bool IsNewestThreadMailFirst
    {
        get => _configurationService.Get(nameof(IsNewestThreadMailFirst), true);
        set => SetPropertyAndSave(nameof(IsNewestThreadMailFirst), value);
    }

    public bool IsMailListActionBarEnabled
    {
        get => _configurationService.Get(nameof(IsMailListActionBarEnabled), false);
        set => SetPropertyAndSave(nameof(IsMailListActionBarEnabled), value);
    }

    public bool IsShowActionLabelsEnabled
    {
        get => _configurationService.Get(nameof(IsShowActionLabelsEnabled), true);
        set => SetPropertyAndSave(nameof(IsShowActionLabelsEnabled), value);
    }

    public string ReaderCommandLayout
    {
        get => _configurationService.Get(nameof(ReaderCommandLayout), string.Empty);
        set => SetPropertyAndSave(nameof(ReaderCommandLayout), value);
    }

    public bool IsShowSenderPicturesEnabled
    {
        get => _configurationService.Get(nameof(IsShowSenderPicturesEnabled), true);
        set => SetPropertyAndSave(nameof(IsShowSenderPicturesEnabled), value);
    }

    public bool IsShowPreviewEnabled
    {
        get => _configurationService.Get(nameof(IsShowPreviewEnabled), true);
        set => SetPropertyAndSave(nameof(IsShowPreviewEnabled), value);
    }

    public bool IsMailListGroupHeadersEnabled
    {
        get => _configurationService.Get(nameof(IsMailListGroupHeadersEnabled), true);
        set => SetPropertyAndSave(nameof(IsMailListGroupHeadersEnabled), value);
    }

    public MailListDateGroupingType MailListDateGroupingType
    {
        get => _configurationService.Get(nameof(MailListDateGroupingType), MailListDateGroupingType.EachDay);
        set => SetPropertyAndSave(nameof(MailListDateGroupingType), value);
    }

    public bool IsOtherInboxUnreadNoticeEnabled
    {
        get => _configurationService.Get(nameof(IsOtherInboxUnreadNoticeEnabled), true);
        set => SetPropertyAndSave(nameof(IsOtherInboxUnreadNoticeEnabled), value);
    }

    public bool IsMarkAsReadOnMoveToTrashEnabled
    {
        get => _configurationService.Get(nameof(IsMarkAsReadOnMoveToTrashEnabled), false);
        set => SetPropertyAndSave(nameof(IsMarkAsReadOnMoveToTrashEnabled), value);
    }

    public bool IsReaderFoldingEnabled
    {
        get => _configurationService.Get(nameof(IsReaderFoldingEnabled), true);
        set => SetPropertyAndSave(nameof(IsReaderFoldingEnabled), value);
    }
    public bool IsConversationFoldingEnabled
    {
        get => _configurationService.Get(nameof(IsConversationFoldingEnabled), false);
        set => SetPropertyAndSave(nameof(IsConversationFoldingEnabled), value);
    }
    public bool IsActionCardsEnabled
    {
        get => _configurationService.Get(nameof(IsActionCardsEnabled), true);
        set => SetPropertyAndSave(nameof(IsActionCardsEnabled), value);
    }
    public bool IsActionCardConfirmationEnabled
    {
        get => _configurationService.Get(nameof(IsActionCardConfirmationEnabled), true);
        set => SetPropertyAndSave(nameof(IsActionCardConfirmationEnabled), value);
    }
    public bool IsActionCardExpanded
    {
        get => _configurationService.Get(nameof(IsActionCardExpanded), true);
        set => SetPropertyAndSave(nameof(IsActionCardExpanded), value);
    }
    public bool IsDateDetectionEnabled
    {
        get => _configurationService.Get(nameof(IsDateDetectionEnabled), true);
        set => SetPropertyAndSave(nameof(IsDateDetectionEnabled), value);
    }

    public bool RenderPlaintextLinks
    {
        get => _configurationService.Get(nameof(RenderPlaintextLinks), true);
        set => SetPropertyAndSave(nameof(RenderPlaintextLinks), value);
    }

    public RemoteContentMode RemoteContentMode
    {
        get => IsRemoteContentManaged ? RemoteContentMode.BlockAll : StoredRemoteContentMode;
        set => SetPropertyAndSave(nameof(RemoteContentMode), GetDefinedValue(value, RemoteContentMode.BlockTrackers));
    }

    private RemoteContentMode StoredRemoteContentMode
    {
        get
        {
            if (!_configurationService.Contains(nameof(RemoteContentMode)))
            {
                MigrateRemoteContentMode();
            }

            return GetDefinedEnum(nameof(RemoteContentMode), RemoteContentMode.BlockTrackers);
        }
    }

    public bool LoadRemoteContentFromContacts
    {
        get => !IsRemoteContentManaged && _configurationService.Get(nameof(LoadRemoteContentFromContacts), false);
        set => SetPropertyAndSave(nameof(LoadRemoteContentFromContacts), value);
    }

    public bool LoadRemoteContentFromRecipients
    {
        get => !IsRemoteContentManaged && _configurationService.Get(nameof(LoadRemoteContentFromRecipients), false);
        set => SetPropertyAndSave(nameof(LoadRemoteContentFromRecipients), value);
    }

    public bool StripLinkTrackingParameters
    {
        get => Organization.StripLinkTracking || _configurationService.Get(nameof(StripLinkTrackingParameters), true);
        set => SetPropertyAndSave(nameof(StripLinkTrackingParameters), value);
    }

    public bool ConfirmBeforeOpeningLinks
    {
        get => Organization.ConfirmLinks || _configurationService.Get(nameof(ConfirmBeforeOpeningLinks), false);
        set => SetPropertyAndSave(nameof(ConfirmBeforeOpeningLinks), value);
    }

    public bool AlwaysShowSenderAddress
    {
        get => Organization.ShowSenderAddress || _configurationService.Get(nameof(AlwaysShowSenderAddress), false);
        set => SetPropertyAndSave(nameof(AlwaysShowSenderAddress), value);
    }

    public bool WarnBeforeOpeningExecutableAttachments
    {
        get => Organization.AttachmentSafety || _configurationService.Get(nameof(WarnBeforeOpeningExecutableAttachments), true);
        set => SetPropertyAndSave(nameof(WarnBeforeOpeningExecutableAttachments), value);
    }

    public bool CheckAttachmentsWithPlatformSecurity
    {
        get => Organization.AttachmentSafety || _configurationService.Get(nameof(CheckAttachmentsWithPlatformSecurity), true);
        set => SetPropertyAndSave(nameof(CheckAttachmentsWithPlatformSecurity), value);
    }

    // RenderImages was replaced by RemoteContentMode. Upgraders keep what they chose; anyone else starts on Block trackers.
    // Runs on the first read instead of at construction so no caller depends on construction order.
    private void MigrateRemoteContentMode()
    {
        var mode = _configurationService.Contains(LegacyRenderImagesKey)
            ? MapLegacyRenderImages(_configurationService.Get(LegacyRenderImagesKey, true))
            : RemoteContentMode.BlockTrackers;

        _configurationService.Set(nameof(RemoteContentMode), mode);
        _configurationService.Remove(LegacyRenderImagesKey);
    }

    private static RemoteContentMode MapLegacyRenderImages(bool renderImages)
        => renderImages ? RemoteContentMode.LoadEverything : RemoteContentMode.BlockAll;

    public MailContentTheme ReaderContentTheme
    {
        get => GetDefinedEnum(nameof(ReaderContentTheme), MailContentTheme.FollowApplication);
        set => SetPropertyAndSave(nameof(ReaderContentTheme), GetDefinedValue(value, MailContentTheme.FollowApplication));
    }

    public MailDarkModeMethod ReaderDarkModeMethod
    {
        get => GetDefinedEnum(nameof(ReaderDarkModeMethod), MailDarkModeMethod.Adaptive);
        set => SetPropertyAndSave(nameof(ReaderDarkModeMethod), GetDefinedValue(value, MailDarkModeMethod.Adaptive));
    }

    public TimeFormatPreference MailTimeFormatPreference
    {
        get => _configurationService.Get(nameof(MailTimeFormatPreference), TimeFormatPreference.UseLanguageCulture);
        set => SetPropertyAndSave(nameof(MailTimeFormatPreference), value);
    }

    public MailMarkAsOption MarkAsPreference
    {
        get => _configurationService.Get(nameof(MarkAsPreference), MailMarkAsOption.WhenSelected);
        set => SetPropertyAndSave(nameof(MarkAsPreference), value);
    }

    public int MarkAsDelay
    {
        get => Math.Max(0, _configurationService.Get(nameof(MarkAsDelay), 5));
        set => SetPropertyAndSave(nameof(MarkAsDelay), Math.Max(0, value));
    }

    public bool IsSwipeActionsEnabled
    {
        get => _configurationService.Get(nameof(IsSwipeActionsEnabled), true);
        set => SetPropertyAndSave(nameof(IsSwipeActionsEnabled), value);
    }

    public MailOperation RightSwipeOperation
    {
        get => _configurationService.Get(nameof(RightSwipeOperation), MailOperation.MarkAsRead);
        set => SetPropertyAndSave(nameof(RightSwipeOperation), value);
    }

    public MailOperation LeftSwipeOperation
    {
        get => _configurationService.Get(nameof(LeftSwipeOperation), MailOperation.SoftDelete);
        set => SetPropertyAndSave(nameof(LeftSwipeOperation), value);
    }

    public bool IsHoverActionsEnabled
    {
        get => _configurationService.Get(nameof(IsHoverActionsEnabled), true);
        set => SetPropertyAndSave(nameof(IsHoverActionsEnabled), value);
    }

    public MailOperation LeftHoverAction
    {
        get => _configurationService.Get(nameof(LeftHoverAction), MailOperation.Archive);
        set => SetPropertyAndSave(nameof(LeftHoverAction), value);
    }

    public MailOperation CenterHoverAction
    {
        get => _configurationService.Get(nameof(CenterHoverAction), MailOperation.SoftDelete);
        set => SetPropertyAndSave(nameof(CenterHoverAction), value);
    }

    public MailOperation RightHoverAction
    {
        get => _configurationService.Get(nameof(RightHoverAction), MailOperation.SetFlag);
        set => SetPropertyAndSave(nameof(RightHoverAction), value);
    }

    public MailHoverActionAnimation HoverActionAnimation
    {
        get => _configurationService.Get(nameof(HoverActionAnimation), MailHoverActionAnimation.Popup);
        set => SetPropertyAndSave(nameof(HoverActionAnimation), value);
    }

    public MailHoverActionPosition HoverActionPosition
    {
        get => _configurationService.Get(nameof(HoverActionPosition), MailHoverActionPosition.RightCenter);
        set => SetPropertyAndSave(nameof(HoverActionPosition), value);
    }

    public MailHoverActionButtonSize HoverActionButtonSize
    {
        get => _configurationService.Get(nameof(HoverActionButtonSize), MailHoverActionButtonSize.Small);
        set => SetPropertyAndSave(nameof(HoverActionButtonSize), value);
    }

    public bool IsLoggingEnabled
    {
        get => _configurationService.Get(nameof(IsLoggingEnabled), true);
        set => SetPropertyAndSave(nameof(IsLoggingEnabled), value);
    }

    public bool IsGravatarEnabled
    {
        get => !AreSenderPictureLookupsBlocked && _configurationService.Get(nameof(IsGravatarEnabled), true);
        set
        {
            // Two-way bindings write the managed false back; the user's stored choice must survive the policy.
            if (AreSenderPictureLookupsBlocked)
                return;

            SetPropertyAndSave(nameof(IsGravatarEnabled), value);
        }
    }

    public bool IsFaviconEnabled
    {
        get => !AreSenderPictureLookupsBlocked && _configurationService.Get(nameof(IsFaviconEnabled), true);
        set
        {
            if (AreSenderPictureLookupsBlocked)
                return;

            SetPropertyAndSave(nameof(IsFaviconEnabled), value);
        }
    }

    public AccountNicknamePosition AccountNicknamePosition
    {
        get => _configurationService.Get(nameof(AccountNicknamePosition), AccountNicknamePosition.None);
        set => SetPropertyAndSave(nameof(AccountNicknamePosition), value);
    }

    public Guid? StartupEntityId
    {
        get => _configurationService.Get<Guid?>(nameof(StartupEntityId), null);
        set => SetPropertyAndSave(nameof(StartupEntityId), value);
    }

    public bool IsTaskbarBadgeLaunchNavigationEnabled
    {
        get => _configurationService.Get(nameof(IsTaskbarBadgeLaunchNavigationEnabled), false);
        set => SetPropertyAndSave(nameof(IsTaskbarBadgeLaunchNavigationEnabled), value);
    }

    public MailOperation FirstMailNotificationAction
    {
        get => _configurationService.Get(nameof(FirstMailNotificationAction), MailOperation.MarkAsRead);
        set => SetPropertyAndSave(nameof(FirstMailNotificationAction), value);
    }

    public MailOperation SecondMailNotificationAction
    {
        get => _configurationService.Get(nameof(SecondMailNotificationAction), MailOperation.SoftDelete);
        set => SetPropertyAndSave(nameof(SecondMailNotificationAction), value);
    }

    public NotificationSoundEvent MailNotificationSoundEvent
    {
        get => _configurationService.Get(nameof(MailNotificationSoundEvent), NotificationSoundEvent.Mail);
        set => SetPropertyAndSave(nameof(MailNotificationSoundEvent), value);
    }

    public AppLanguage CurrentLanguage
    {
        get => _configurationService.Get(nameof(CurrentLanguage), TranslationService.DefaultAppLanguage);
        set => SaveProperty(propertyName: nameof(CurrentLanguage), value);
    }

    public string ReaderFont
    {
        get => _configurationService.Get(nameof(ReaderFont), "Calibri");
        set => SetPropertyAndSave(nameof(ReaderFont), value);
    }

    public int ReaderFontSize
    {
        get => _configurationService.Get(nameof(ReaderFontSize), 14);
        set => SetPropertyAndSave(nameof(ReaderFontSize), value);
    }

    public string ComposerFont
    {
        get => _configurationService.Get(nameof(ComposerFont), "Calibri");
        set => SetPropertyAndSave(nameof(ComposerFont), value);
    }

    public int ComposerFontSize
    {
        get => _configurationService.Get(nameof(ComposerFontSize), 14);
        set => SetPropertyAndSave(nameof(ComposerFontSize), value);
    }

    public bool IsComposerSpellCheckEnabled
    {
        get => _configurationService.Get(nameof(IsComposerSpellCheckEnabled), true);
        set => SetPropertyAndSave(nameof(IsComposerSpellCheckEnabled), value);
    }

    public bool IsComposerAutoCorrectEnabled
    {
        get => _configurationService.Get(nameof(IsComposerAutoCorrectEnabled), false);
        set => SetPropertyAndSave(nameof(IsComposerAutoCorrectEnabled), value);
    }

    public bool IsComposerPasteFormattingEnabled
    {
        get => _configurationService.Get(nameof(IsComposerPasteFormattingEnabled), true);
        set => SetPropertyAndSave(nameof(IsComposerPasteFormattingEnabled), value);
    }

    public ReplyQuoteStyle ReplyQuoteStyle
    {
        get => _configurationService.Get(nameof(ReplyQuoteStyle), ReplyQuoteStyle.HeaderBlock);
        set => SetPropertyAndSave(nameof(ReplyQuoteStyle), value);
    }

    public ReadReceiptResponseMode ReadReceiptResponseMode
    {
        get => IsReadReceiptManaged ? ReadReceiptResponseMode.NeverSend : _configurationService.Get(nameof(ReadReceiptResponseMode), ReadReceiptResponseMode.Ask);
        set => SetPropertyAndSave(nameof(ReadReceiptResponseMode), value);
    }

    public bool IsDraftCheckEnabled
    {
        get => _configurationService.Get(nameof(IsDraftCheckEnabled), true);
        set => SetPropertyAndSave(nameof(IsDraftCheckEnabled), value);
    }

    public bool IsDraftImageDescriptionCheckEnabled
    {
        get => _configurationService.Get(nameof(IsDraftImageDescriptionCheckEnabled), true);
        set => SetPropertyAndSave(nameof(IsDraftImageDescriptionCheckEnabled), value);
    }

    public bool IsDraftReadableTextCheckEnabled
    {
        get => _configurationService.Get(nameof(IsDraftReadableTextCheckEnabled), true);
        set => SetPropertyAndSave(nameof(IsDraftReadableTextCheckEnabled), value);
    }

    public bool IsDraftMessageSizeCheckEnabled
    {
        get => _configurationService.Get(nameof(IsDraftMessageSizeCheckEnabled), true);
        set => SetPropertyAndSave(nameof(IsDraftMessageSizeCheckEnabled), value);
    }

    public bool IsComposerMentionSuggestionEnabled
    {
        get => _configurationService.Get(nameof(IsComposerMentionSuggestionEnabled), true);
        set => SetPropertyAndSave(nameof(IsComposerMentionSuggestionEnabled), value);
    }

    public ComposerMentionRecipient ComposerMentionRecipient
    {
        get => _configurationService.Get(nameof(ComposerMentionRecipient), ComposerMentionRecipient.To);
        set => SetPropertyAndSave(nameof(ComposerMentionRecipient), value);
    }

    public ComposerMentionFormat ComposerMentionFormat
    {
        get => _configurationService.Get(nameof(ComposerMentionFormat), ComposerMentionFormat.Name);
        set => SetPropertyAndSave(nameof(ComposerMentionFormat), value);
    }

    public string ComposerSpellCheckLanguageCode
    {
        get
        {
            var languageCode = _configurationService.Get(
                nameof(ComposerSpellCheckLanguageCode),
                TranslationService.DefaultLanguageCode);

            return IsLanguageTag(languageCode)
                ? languageCode
                : TranslationService.DefaultLanguageCode;
        }
        set => SetPropertyAndSave(
            nameof(ComposerSpellCheckLanguageCode),
            IsLanguageTag(value)
                ? value
                : TranslationService.DefaultLanguageCode);
    }

    // The composer checks spelling in the languages the platform has installed, which need not be app languages,
    // so any well-formed tag is kept (en-GB, pt-PT, sr-Latn-RS).
    private static bool IsLanguageTag(string? value)
        => value is { Length: >= 2 and <= 35 } &&
           char.IsAsciiLetter(value[0]) &&
           char.IsAsciiLetterOrDigit(value[^1]) &&
           value.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');

    public bool IsNavigationPaneOpened
    {
        get => _configurationService.Get(nameof(IsNavigationPaneOpened), true);
        set => SetPropertyAndSave(propertyName: nameof(IsNavigationPaneOpened), value);
    }

    public bool AutoSelectNextItem
    {
        get => _configurationService.Get(nameof(AutoSelectNextItem), true);
        set => SetPropertyAndSave(nameof(AutoSelectNextItem), value);
    }

    public string DiagnosticId
    {
        get => GetOrCreateDiagnosticId();
        set => SetPropertyAndSave(nameof(DiagnosticId), value);
    }

    public DayOfWeek FirstDayOfWeek
    {
        get => _configurationService.Get(nameof(FirstDayOfWeek), DayOfWeek.Monday);
        set => SetPropertyAndSave(nameof(FirstDayOfWeek), value);
    }

    public CalendarEventDisplayMode CalendarEventDisplayMode
    {
        get
        {
            var value = _configurationService.Get(nameof(CalendarEventDisplayMode), CalendarEventDisplayMode.Stacked);
            return Enum.IsDefined(value) ? value : CalendarEventDisplayMode.Stacked;
        }
        set => SetPropertyAndSave(nameof(CalendarEventDisplayMode), Enum.IsDefined(value) ? value : CalendarEventDisplayMode.Stacked);
    }

    public double HourHeight
    {
        get => _configurationService.Get(nameof(HourHeight), 60.0);
        set => SetPropertyAndSave(nameof(HourHeight), value);
    }

    public bool IsWorkingHoursEnabled
    {
        get => _configurationService.Get(nameof(IsWorkingHoursEnabled), true);
        set => SetPropertyAndSave(nameof(IsWorkingHoursEnabled), value);
    }

    public bool IsCalendarCurrentTimeLineEnabled
    {
        get => _configurationService.Get(nameof(IsCalendarCurrentTimeLineEnabled), true);
        set => SetPropertyAndSave(nameof(IsCalendarCurrentTimeLineEnabled), value);
    }

    public bool IsCalendarWeekNumberEnabled
    {
        get => _configurationService.Get(nameof(IsCalendarWeekNumberEnabled), false);
        set => SetPropertyAndSave(nameof(IsCalendarWeekNumberEnabled), value);
    }

    public string CalendarTimedDayHeaderDateFormat
    {
        get => _configurationService.Get(nameof(CalendarTimedDayHeaderDateFormat), "ddd dd");
        set => SetPropertyAndSave(nameof(CalendarTimedDayHeaderDateFormat), string.IsNullOrWhiteSpace(value) ? "ddd dd" : value.Trim());
    }

    public TimeFormatPreference CalendarTimeFormatPreference
    {
        get => _configurationService.Get(nameof(CalendarTimeFormatPreference), TimeFormatPreference.UseLanguageCulture);
        set => SetPropertyAndSave(nameof(CalendarTimeFormatPreference), value);
    }

    public TimeSpan WorkingHourStart
    {
        get => _configurationService.Get(nameof(WorkingHourStart), new TimeSpan(9, 0, 0));
        set => SetPropertyAndSave(nameof(WorkingHourStart), value);
    }

    public TimeSpan WorkingHourEnd
    {
        get => _configurationService.Get(nameof(WorkingHourEnd), new TimeSpan(18, 0, 0));
        set => SetPropertyAndSave(nameof(WorkingHourEnd), value);
    }

    public DayOfWeek WorkingDayStart
    {
        get => _configurationService.Get(nameof(WorkingDayStart), DayOfWeek.Monday);
        set => SetPropertyAndSave(nameof(WorkingDayStart), value);
    }

    public DayOfWeek WorkingDayEnd
    {
        get => _configurationService.Get(nameof(WorkingDayEnd), DayOfWeek.Friday);
        set => SetPropertyAndSave(nameof(WorkingDayEnd), value);
    }

    public CalendarDisplayType CalendarWeekViewType
    {
        get => _configurationService.Get(nameof(CalendarWeekViewType), CalendarDisplayType.Week) == CalendarDisplayType.WorkWeek
            ? CalendarDisplayType.WorkWeek
            : CalendarDisplayType.Week;
        set => SetPropertyAndSave(nameof(CalendarWeekViewType), value == CalendarDisplayType.WorkWeek ? CalendarDisplayType.WorkWeek : CalendarDisplayType.Week);
    }

    public long DefaultReminderDurationInSeconds
    {
        get => _configurationService.Get(nameof(DefaultReminderDurationInSeconds), 900L); // Default: 15 minutes (900 seconds)
        set => SetPropertyAndSave(nameof(DefaultReminderDurationInSeconds), value);
    }

    public int DefaultSnoozeDurationInMinutes
    {
        get => _configurationService.Get(nameof(DefaultSnoozeDurationInMinutes), 5);
        set => SetPropertyAndSave(nameof(DefaultSnoozeDurationInMinutes), value);
    }

    public NotificationSoundEvent CalendarNotificationSoundEvent
    {
        get => _configurationService.Get(nameof(CalendarNotificationSoundEvent), NotificationSoundEvent.Reminder);
        set => SetPropertyAndSave(nameof(CalendarNotificationSoundEvent), value);
    }

    public NewItemDestinationBehavior ContactCreationBehavior
    {
        get => _configurationService.Get(nameof(ContactCreationBehavior), NewItemDestinationBehavior.AskEachTime);
        set => SetPropertyAndSave(nameof(ContactCreationBehavior), value);
    }

    public Guid? SpecificContactAddressBookId
    {
        get => _configurationService.Get<Guid?>(nameof(SpecificContactAddressBookId), null);
        set => SetPropertyAndSave(nameof(SpecificContactAddressBookId), value);
    }

    public Guid? LastUsedContactAddressBookId
    {
        get => _configurationService.Get<Guid?>(nameof(LastUsedContactAddressBookId), null);
        set => SetPropertyAndSave(nameof(LastUsedContactAddressBookId), value);
    }

    public ContactNameDisplayFormat ContactNameDisplayFormat
    {
        get => _configurationService.Get(nameof(ContactNameDisplayFormat), ContactNameDisplayFormat.ProviderDisplayName);
        set => SetPropertyAndSave(nameof(ContactNameDisplayFormat), value);
    }

    public ContactSortOrder ContactSortOrder
    {
        get => _configurationService.Get(nameof(ContactSortOrder), ContactSortOrder.ProviderDisplayName);
        set => SetPropertyAndSave(nameof(ContactSortOrder), value);
    }

    public NewItemDestinationBehavior TaskCreationBehavior
    {
        get => _configurationService.Get(nameof(TaskCreationBehavior), NewItemDestinationBehavior.AskEachTime);
        set => SetPropertyAndSave(nameof(TaskCreationBehavior), value);
    }

    public Guid? SpecificTaskListId
    {
        get => _configurationService.Get<Guid?>(nameof(SpecificTaskListId), null);
        set => SetPropertyAndSave(nameof(SpecificTaskListId), value);
    }

    public Guid? LastUsedTaskListId
    {
        get => _configurationService.Get<Guid?>(nameof(LastUsedTaskListId), null);
        set => SetPropertyAndSave(nameof(LastUsedTaskListId), value);
    }

    public ToDoStartView ToDoStartView
    {
        get => _configurationService.Get(nameof(ToDoStartView), ToDoStartView.MyDay);
        set => SetPropertyAndSave(nameof(ToDoStartView), value);
    }

    public Guid? ToDoStartTaskListId
    {
        get => _configurationService.Get<Guid?>(nameof(ToDoStartTaskListId), null);
        set => SetPropertyAndSave(nameof(ToDoStartTaskListId), value);
    }

    public CompletedTaskTreatment CompletedTaskTreatment
    {
        get => _configurationService.Get(nameof(CompletedTaskTreatment), CompletedTaskTreatment.StayVisible);
        set => SetPropertyAndSave(nameof(CompletedTaskTreatment), value);
    }

    public CompletedTaskHideDelay CompletedTaskHideDelay
    {
        get => _configurationService.Get(nameof(CompletedTaskHideDelay), CompletedTaskHideDelay.OneDay);
        set => SetPropertyAndSave(nameof(CompletedTaskHideDelay), value);
    }

    public bool IsTaskCompletionSoundEnabled
    {
        get => _configurationService.Get(nameof(IsTaskCompletionSoundEnabled), true);
        set => SetPropertyAndSave(nameof(IsTaskCompletionSoundEnabled), value);
    }

    public bool IsTaskDeleteConfirmationEnabled
    {
        get => _configurationService.Get(nameof(IsTaskDeleteConfirmationEnabled), true);
        set => SetPropertyAndSave(nameof(IsTaskDeleteConfirmationEnabled), value);
    }

    private const string TaskSurfaceViewStatesKey = "TaskSurfaceViewStates";

    // Windows caps one LocalSettings value at 8 KB, so the oldest entries are dropped past this length.
    private const int TaskSurfaceViewStatesMaxLength = 3000;

    public TaskSurfaceViewState? GetTaskSurfaceViewState(TaskViewKind view, Guid? listId)
        => ReadTaskSurfaceViewStates().TryGetValue(GetTaskSurfaceKey(view, listId), out var state) ? state : null;

    public void SetTaskSurfaceViewState(TaskViewKind view, Guid? listId, TaskSurfaceViewState state)
    {
        var key = GetTaskSurfaceKey(view, listId);
        var states = ReadTaskSurfaceViewStates();
        if (states.TryGetValue(key, out var existing) && existing == state)
            return;

        states.Remove(key);
        states.Add(key, state);
        WriteTaskSurfaceViewStates(states);
    }

    public void RemoveTaskSurfaceViewStatesExcept(IReadOnlySet<Guid> existingListIds)
    {
        var states = ReadTaskSurfaceViewStates();
        var removed = states.Keys
            .Where(key => Guid.TryParseExact(key, "N", out var listId) && !existingListIds.Contains(listId))
            .ToList();
        if (removed.Count == 0)
            return;

        foreach (var key in removed)
            states.Remove(key);
        WriteTaskSurfaceViewStates(states);
    }

    private static string GetTaskSurfaceKey(TaskViewKind view, Guid? listId)
        => listId is { } id ? id.ToString("N") : "v" + ((int)view).ToString(CultureInfo.InvariantCulture);

    /// <summary>Entries are "key=sort,scope" joined by ';', oldest first. A list key is its id, a smart view key is "v" and its kind.</summary>
    private OrderedDictionary<string, TaskSurfaceViewState> ReadTaskSurfaceViewStates()
    {
        var states = new OrderedDictionary<string, TaskSurfaceViewState>(StringComparer.Ordinal);
        var stored = _configurationService.Get(TaskSurfaceViewStatesKey, string.Empty) ?? string.Empty;
        foreach (var entry in stored.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = entry.IndexOf('=');
            if (separator <= 0)
                continue;

            var values = entry[(separator + 1)..].Split(',');
            if (values.Length != 2 ||
                !int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out var sortValue) ||
                !int.TryParse(values[1], NumberStyles.None, CultureInfo.InvariantCulture, out var scopeValue) ||
                !Enum.IsDefined((TaskSortKind)sortValue) ||
                !Enum.IsDefined((TaskCompletionScope)scopeValue))
            {
                continue;
            }

            var key = entry[..separator];
            states.Remove(key);
            states.Add(key, new TaskSurfaceViewState((TaskSortKind)sortValue, (TaskCompletionScope)scopeValue));
        }

        return states;
    }

    private void WriteTaskSurfaceViewStates(OrderedDictionary<string, TaskSurfaceViewState> states)
    {
        string serialized;
        while (true)
        {
            serialized = string.Join(';', states.Select(pair =>
                string.Create(CultureInfo.InvariantCulture, $"{pair.Key}={(int)pair.Value.Sort},{(int)pair.Value.Scope}")));
            if (serialized.Length <= TaskSurfaceViewStatesMaxLength || states.Count <= 1)
                break;

            states.RemoveAt(0);
        }

        SaveProperty(TaskSurfaceViewStatesKey, serialized);
    }

    public NewEventButtonBehavior NewEventButtonBehavior
    {
        get => _configurationService.Get(nameof(NewEventButtonBehavior), NewEventButtonBehavior.AskEachTime);
        set => SetPropertyAndSave(nameof(NewEventButtonBehavior), value);
    }

    public Guid? DefaultNewEventCalendarId
    {
        get => _configurationService.Get<Guid?>(nameof(DefaultNewEventCalendarId), null);
        set => SetPropertyAndSave(nameof(DefaultNewEventCalendarId), value);
    }

    public bool IsCalendarAccountsGrouped
    {
        get => _configurationService.Get(nameof(IsCalendarAccountsGrouped), true);
        set => SetPropertyAndSave(nameof(IsCalendarAccountsGrouped), value);
    }

    public Guid? CalendarStartupAccountId
    {
        get => _configurationService.Get<Guid?>(nameof(CalendarStartupAccountId), null);
        set => SetPropertyAndSave(nameof(CalendarStartupAccountId), value);
    }

    public bool IsCalendarDatePickerExpanded
    {
        get => _configurationService.Get(nameof(IsCalendarDatePickerExpanded), true);
        set => SetPropertyAndSave(nameof(IsCalendarDatePickerExpanded), value);
    }

    public int CalendarSyncIntervalMinutes
    {
        get => _configurationService.Get(nameof(CalendarSyncIntervalMinutes), Constants.DefaultCalendarSyncIntervalMinutes);
        set => SetPropertyAndSave(nameof(CalendarSyncIntervalMinutes), Math.Max(1, value));
    }

    public long TaskLastAutoSynchronizationUtcTicks
    {
        get => _configurationService.Get(nameof(TaskLastAutoSynchronizationUtcTicks), 0L);
        set => SetPropertyAndSave(nameof(TaskLastAutoSynchronizationUtcTicks), Math.Max(0, value));
    }

    public long ContactLastAutoSynchronizationUtcTicks
    {
        get => _configurationService.Get(nameof(ContactLastAutoSynchronizationUtcTicks), 0L);
        set => SetPropertyAndSave(nameof(ContactLastAutoSynchronizationUtcTicks), Math.Max(0, value));
    }

    public int EmailSyncIntervalMinutes
    {
        get => _configurationService.Get(nameof(EmailSyncIntervalMinutes), Constants.DefaultEmailSyncIntervalMinutes);
        set => SetPropertyAndSave(nameof(EmailSyncIntervalMinutes), value);
    }

    public SyncMethod SyncMethod
    {
        get => IsSyncMethodManaged ? SyncMethod.Timer : GetDefinedEnum(nameof(SyncMethod), SyncMethod.Relay);
        set => SetPropertyAndSave(nameof(SyncMethod), value);
    }

    public bool IsSyncMethodConfigured => _configurationService.Contains(nameof(SyncMethod));

    public bool IsUndoSendManaged => Organization.RequireUndoSend;

    public bool WarnBeforeOpeningRiskyAttachments => Organization.SafetyTips;

    /// <summary>The window a Wino Business organization requires when it keeps undo send on.</summary>
    private const int ManagedUndoSendSeconds = 10;

    private bool _isImportingPreferences;

    public bool IsUndoSendingDraftsEnabled
    {
        get => IsUndoSendManaged || _configurationService.Get(nameof(IsUndoSendingDraftsEnabled), true);
        set
        {
            // Two-way bindings write the managed value back, so only an import stores while managed: it keeps the
            // member's synced choice for when the policy lifts.
            if (IsUndoSendManaged)
            {
                if (_isImportingPreferences)
                    _configurationService.Set(nameof(IsUndoSendingDraftsEnabled), value);
                return;
            }

            SetPropertyAndSave(nameof(IsUndoSendingDraftsEnabled), value);
        }
    }

    public int UndoSendingDraftsIntervalInSeconds
    {
        get => IsUndoSendManaged ? ManagedUndoSendSeconds : _configurationService.Get(nameof(UndoSendingDraftsIntervalInSeconds), 3);
        set
        {
            if (IsUndoSendManaged)
            {
                if (_isImportingPreferences)
                    _configurationService.Set(nameof(UndoSendingDraftsIntervalInSeconds), Math.Clamp(value, 1, 10));
                return;
            }

            SetPropertyAndSave(nameof(UndoSendingDraftsIntervalInSeconds), Math.Clamp(value, 1, 10));
        }
    }

    public bool IsUndoDeletingMailsEnabled
    {
        get => _configurationService.Get(nameof(IsUndoDeletingMailsEnabled), true);
        set => SetPropertyAndSave(nameof(IsUndoDeletingMailsEnabled), value);
    }

    public int UndoDeletingMailsIntervalInSeconds
    {
        get => _configurationService.Get(nameof(UndoDeletingMailsIntervalInSeconds), 5);
        set => SetPropertyAndSave(nameof(UndoDeletingMailsIntervalInSeconds), Math.Clamp(value, 1, 10));
    }

    public IReadOnlyCollection<WinoApplicationMode> HiddenApplicationModes
    {
        get
        {
            var modes = new HashSet<WinoApplicationMode>();
            var stored = _configurationService.Get(nameof(HiddenApplicationModes), string.Empty);

            if (string.IsNullOrEmpty(stored))
                return modes;

            foreach (var part in stored.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (Enum.TryParse<WinoApplicationMode>(part, out var mode) &&
                    Enum.IsDefined(mode) &&
                    mode != WinoApplicationMode.Settings)
                {
                    modes.Add(mode);
                }
            }

            return modes;
        }
        set
        {
            var names = (value ?? Array.Empty<WinoApplicationMode>())
                .Where(mode => mode != WinoApplicationMode.Settings)
                .Distinct()
                .Select(mode => mode.ToString());

            SetPropertyAndSave(nameof(HiddenApplicationModes), string.Join(',', names));
        }
    }

    public void SetApplicationModeHidden(WinoApplicationMode mode, bool isHidden)
    {
        var modes = new HashSet<WinoApplicationMode>(HiddenApplicationModes);
        var changed = isHidden ? modes.Add(mode) : modes.Remove(mode);

        if (changed)
        {
            HiddenApplicationModes = modes;
        }
    }

    public bool IsStoreUpdateNotificationsEnabled
    {
        get => !_configurationService.Contains(Constants.StoreUpdateNotificationSuppressionKey);
        set
        {
            if (value)
            {
                _configurationService.Remove(Constants.StoreUpdateNotificationSuppressionKey);
            }
            else
            {
                _configurationService.Set(Constants.StoreUpdateNotificationSuppressionKey, true);
            }

            OnPropertyChanged();
        }
    }

    public bool IsSystemTrayIconEnabled
    {
        get => AppCloseBehavior == AppCloseBehavior.RunInBackgroundWithTrayIcon;
        set => AppCloseBehavior = value
            ? AppCloseBehavior.RunInBackgroundWithTrayIcon
            : AppCloseBehavior.Terminate;
    }

    public bool IsCompanionEnabled
    {
        get => _configurationService.Get(nameof(IsCompanionEnabled), true);
        set => SetPropertyAndSave(nameof(IsCompanionEnabled), value);
    }

    public CompanionUnreadMessageBehavior CompanionUnreadMessageBehavior
    {
        get
        {
            var value = _configurationService.Get(
                nameof(CompanionUnreadMessageBehavior),
                CompanionUnreadMessageBehavior.AfterAppSession);
            return Enum.IsDefined(value) ? value : CompanionUnreadMessageBehavior.AfterAppSession;
        }
        set => SetPropertyAndSave(
            nameof(CompanionUnreadMessageBehavior),
            Enum.IsDefined(value) ? value : CompanionUnreadMessageBehavior.AfterAppSession);
    }

    public CompanionTaskBehavior CompanionTaskBehavior
    {
        get
        {
            var value = _configurationService.Get(nameof(CompanionTaskBehavior), CompanionTaskBehavior.MyDay);
            return Enum.IsDefined(value) ? value : CompanionTaskBehavior.MyDay;
        }
        set => SetPropertyAndSave(nameof(CompanionTaskBehavior), Enum.IsDefined(value) ? value : CompanionTaskBehavior.MyDay);
    }

    public string DeletedLocalTaskListAccountIds
    {
        get => _configurationService.Get(nameof(DeletedLocalTaskListAccountIds), string.Empty);
        set => SetPropertyAndSave(nameof(DeletedLocalTaskListAccountIds), value ?? string.Empty);
    }

    public bool ShowTasksInCalendar
    {
        get => _configurationService.Get(nameof(ShowTasksInCalendar), false);
        set => SetPropertyAndSave(nameof(ShowTasksInCalendar), value);
    }

    public bool ShowCalendarInCompanion
    {
        get => _configurationService.Get(nameof(ShowCalendarInCompanion), true);
        set => SetPropertyAndSave(nameof(ShowCalendarInCompanion), value);
    }

    public bool ShowUnreadMailInCompanion
    {
        get => _configurationService.Get(nameof(ShowUnreadMailInCompanion), true);
        set => SetPropertyAndSave(nameof(ShowUnreadMailInCompanion), value);
    }

    public bool ShowTasksInCompanion
    {
        get => _configurationService.Get(nameof(ShowTasksInCompanion), true);
        set => SetPropertyAndSave(nameof(ShowTasksInCompanion), value);
    }

    public bool ShowFavoriteContactsInCompanion
    {
        get => _configurationService.Get(nameof(ShowFavoriteContactsInCompanion), true);
        set => SetPropertyAndSave(nameof(ShowFavoriteContactsInCompanion), value);
    }

    public bool IsCompanionHotKeyEnabled
    {
        get => _configurationService.Get(nameof(IsCompanionHotKeyEnabled), false);
        set => SetPropertyAndSave(nameof(IsCompanionHotKeyEnabled), value);
    }

    public string CompanionHotKeyKey
    {
        get => _configurationService.Get(nameof(CompanionHotKeyKey), HotKeyGesture.Default.Key);
        set => SetPropertyAndSave(nameof(CompanionHotKeyKey), value);
    }

    public ModifierKeys CompanionHotKeyModifiers
    {
        get => _configurationService.Get(nameof(CompanionHotKeyModifiers), HotKeyGesture.Default.Modifiers);
        set => SetPropertyAndSave(nameof(CompanionHotKeyModifiers), value);
    }

    public bool IsVoiceControlEnabled
    {
        get => _configurationService.Get(nameof(IsVoiceControlEnabled), true);
        set => SetPropertyAndSave(nameof(IsVoiceControlEnabled), value);
    }

    public bool IsLocalAiEnabled
    {
        get => _configurationService.Get(nameof(IsLocalAiEnabled), true);
        set => SetPropertyAndSave(nameof(IsLocalAiEnabled), value);
    }

    public bool IsVoiceAutoConfirmEnabled
    {
        get => _configurationService.Get(nameof(IsVoiceAutoConfirmEnabled), false);
        set => SetPropertyAndSave(nameof(IsVoiceAutoConfirmEnabled), value);
    }

    public bool IsVoiceHotKeyEnabled
    {
        get => _configurationService.Get(nameof(IsVoiceHotKeyEnabled), true);
        set => SetPropertyAndSave(nameof(IsVoiceHotKeyEnabled), value);
    }

    public string VoiceHotKeyKey
    {
        get => _configurationService.Get(nameof(VoiceHotKeyKey), HotKeyGesture.VoiceDefault.Key);
        set => SetPropertyAndSave(nameof(VoiceHotKeyKey), value);
    }

    public ModifierKeys VoiceHotKeyModifiers
    {
        get => _configurationService.Get(nameof(VoiceHotKeyModifiers), HotKeyGesture.VoiceDefault.Modifiers);
        set => SetPropertyAndSave(nameof(VoiceHotKeyModifiers), value);
    }

    public bool IsVoiceTextHotKeyEnabled
    {
        get => _configurationService.Get(nameof(IsVoiceTextHotKeyEnabled), true);
        set => SetPropertyAndSave(nameof(IsVoiceTextHotKeyEnabled), value);
    }

    public string VoiceTextHotKeyKey
    {
        get => _configurationService.Get(nameof(VoiceTextHotKeyKey), HotKeyGesture.TextDefault.Key);
        set => SetPropertyAndSave(nameof(VoiceTextHotKeyKey), value);
    }

    public ModifierKeys VoiceTextHotKeyModifiers
    {
        get => _configurationService.Get(nameof(VoiceTextHotKeyModifiers), HotKeyGesture.TextDefault.Modifiers);
        set => SetPropertyAndSave(nameof(VoiceTextHotKeyModifiers), value);
    }

    public VoiceBubblePosition VoiceBubblePosition
    {
        get => GetDefinedEnum(nameof(VoiceBubblePosition), VoiceBubblePosition.BottomRight);
        set => SetPropertyAndSave(nameof(VoiceBubblePosition), value);
    }

    public string VoiceMicrophoneDeviceId
    {
        get => _configurationService.Get(nameof(VoiceMicrophoneDeviceId), string.Empty);
        set => SetPropertyAndSave(nameof(VoiceMicrophoneDeviceId), value ?? string.Empty);
    }

    public NotificationSnoozePreset NotificationSnoozePreset
    {
        get => GetDefinedEnum(nameof(NotificationSnoozePreset), NotificationSnoozePreset.None);
        set => SetPropertyAndSave(nameof(NotificationSnoozePreset), GetDefinedValue(value, NotificationSnoozePreset.None));
    }

    public long NotificationSnoozeUntilUtcTicks
    {
        get => _configurationService.Get(nameof(NotificationSnoozeUntilUtcTicks), 0L);
        set => SetPropertyAndSave(nameof(NotificationSnoozeUntilUtcTicks), Math.Max(0, value));
    }

    public NotificationSnoozePreset LastUsedSnoozePreset
    {
        get => GetDefinedEnum(nameof(LastUsedSnoozePreset), NotificationSnoozePreset.OneHour);
        set => SetPropertyAndSave(nameof(LastUsedSnoozePreset), GetDefinedValue(value, NotificationSnoozePreset.OneHour));
    }

    public bool AreQuietHoursEnabled
    {
        get => _configurationService.Get(nameof(AreQuietHoursEnabled), false);
        set => SetPropertyAndSave(nameof(AreQuietHoursEnabled), value);
    }

    // The Windows time pickers bind two-way to these, and a picker writes the value back when the binding pushes it in.
    // Raising a change for that echo pushes it in again, which recursed until the stack overflowed (Reset on the
    // notifications page). An unchanged value is therefore not saved or announced.
    public TimeSpan QuietHoursStart
    {
        get => _configurationService.Get(nameof(QuietHoursStart), new TimeSpan(18, 30, 0));
        set
        {
            if (_configurationService.Contains(nameof(QuietHoursStart)) && QuietHoursStart == value)
                return;

            SetPropertyAndSave(nameof(QuietHoursStart), value);
        }
    }

    public TimeSpan QuietHoursEnd
    {
        get => _configurationService.Get(nameof(QuietHoursEnd), new TimeSpan(8, 0, 0));
        set
        {
            if (_configurationService.Contains(nameof(QuietHoursEnd)) && QuietHoursEnd == value)
                return;

            SetPropertyAndSave(nameof(QuietHoursEnd), value);
        }
    }

    public QuietHoursDays QuietHoursDays
    {
        get => _configurationService.Get(nameof(QuietHoursDays), QuietHoursDays.Weekdays);
        set => SetPropertyAndSave(nameof(QuietHoursDays), value);
    }

    public bool SnoozeWhilePresenting
    {
        get => _configurationService.Get(nameof(SnoozeWhilePresenting), false);
        set => SetPropertyAndSave(nameof(SnoozeWhilePresenting), value);
    }

    public bool AreNewMailNotificationsEnabled
    {
        get => _configurationService.Get(nameof(AreNewMailNotificationsEnabled), true);
        set => SetPropertyAndSave(nameof(AreNewMailNotificationsEnabled), value);
    }

    public MailNotificationScope MailNotificationScope
    {
        get => GetDefinedEnum(nameof(MailNotificationScope), MailNotificationScope.InboxOnly);
        set => SetPropertyAndSave(nameof(MailNotificationScope), GetDefinedValue(value, MailNotificationScope.InboxOnly));
    }

    public bool MailNotificationIncludeSharedMailboxes
    {
        get => _configurationService.Get(nameof(MailNotificationIncludeSharedMailboxes), true);
        set => SetPropertyAndSave(nameof(MailNotificationIncludeSharedMailboxes), value);
    }

    public MailNotificationContent MailNotificationContent
    {
        get
        {
            var stored = StoredMailNotificationContent;
            if (IsAppLockSetupPending)
                return MailNotificationContent.Nothing;

            return Organization.HideNotificationContent && stored is MailNotificationContent.SenderSubjectPreview or MailNotificationContent.SenderSubject
                ? MailNotificationContent.SenderOnly
                : stored;
        }
        set => SetPropertyAndSave(nameof(MailNotificationContent), GetDefinedValue(value, MailNotificationContent.SenderSubjectPreview));
    }

    public MailNotificationContent? MailNotificationContentLimit
        => IsAppLockSetupPending ? MailNotificationContent.Nothing
            : Organization.HideNotificationContent ? MailNotificationContent.SenderOnly : null;

    private MailNotificationContent StoredMailNotificationContent
        => GetDefinedEnum(nameof(MailNotificationContent), MailNotificationContent.SenderSubjectPreview);

    public bool AreCalendarRemindersEnabled
    {
        get => _configurationService.Get(nameof(AreCalendarRemindersEnabled), true);
        set => SetPropertyAndSave(nameof(AreCalendarRemindersEnabled), value);
    }

    public bool AreTaskRemindersEnabled
    {
        get => _configurationService.Get(nameof(AreTaskRemindersEnabled), true);
        set => SetPropertyAndSave(nameof(AreTaskRemindersEnabled), value);
    }

    public TaskReminderTiming TaskReminderTiming
    {
        get => GetDefinedEnum(nameof(TaskReminderTiming), TaskReminderTiming.AtDueTime);
        set => SetPropertyAndSave(nameof(TaskReminderTiming), GetDefinedValue(value, TaskReminderTiming.AtDueTime));
    }

    public int TaskReminderSnoozeMinutes
    {
        get => _configurationService.Get(nameof(TaskReminderSnoozeMinutes), 60);
        set => SetPropertyAndSave(nameof(TaskReminderSnoozeMinutes), Math.Max(1, value));
    }

    public NotificationSoundEvent TaskNotificationSoundEvent
    {
        get => GetDefinedEnum(nameof(TaskNotificationSoundEvent), NotificationSoundEvent.Default);
        set => SetPropertyAndSave(nameof(TaskNotificationSoundEvent), GetDefinedValue(value, NotificationSoundEvent.Default));
    }

    public AppCloseBehavior AppCloseBehavior
    {
        get
        {
            if (!_configurationService.Contains(nameof(AppCloseBehavior)))
            {
                return _configurationService.Get(nameof(IsSystemTrayIconEnabled), true)
                    ? AppCloseBehavior.RunInBackgroundWithTrayIcon
                    : AppCloseBehavior.Terminate;
            }

            var configuredBehavior = _configurationService.Get(nameof(AppCloseBehavior), AppCloseBehavior.RunInBackgroundWithTrayIcon);

            return Enum.IsDefined(typeof(AppCloseBehavior), configuredBehavior)
                ? configuredBehavior
                : AppCloseBehavior.RunInBackgroundWithTrayIcon;
        }
        set
        {
            var closeBehavior = Enum.IsDefined(typeof(AppCloseBehavior), value)
                ? value
                : AppCloseBehavior.RunInBackgroundWithTrayIcon;

            _configurationService.Set(nameof(AppCloseBehavior), closeBehavior);
            _configurationService.Set(nameof(IsSystemTrayIconEnabled), closeBehavior == AppCloseBehavior.RunInBackgroundWithTrayIcon);

            OnPropertyChanged(nameof(AppCloseBehavior));
            OnPropertyChanged(nameof(IsSystemTrayIconEnabled));
        }
    }

    public bool IsWinoAccountButtonHidden
    {
        get => _configurationService.Get(nameof(IsWinoAccountButtonHidden), false);
        set => SetPropertyAndSave(nameof(IsWinoAccountButtonHidden), value);
    }

    public string AiDefaultTranslationLanguageCode
    {
        get => _configurationService.Get(nameof(AiDefaultTranslationLanguageCode), "en-US");
        set => SetPropertyAndSave(nameof(AiDefaultTranslationLanguageCode), string.IsNullOrWhiteSpace(value) ? "en-US" : value.Trim());
    }

    public string AiSummarizeLanguageCode
    {
        get => _configurationService.Get(nameof(AiSummarizeLanguageCode), "en-US");
        set => SetPropertyAndSave(nameof(AiSummarizeLanguageCode), string.IsNullOrWhiteSpace(value) ? "en-US" : value.Trim());
    }

    public CalendarSettings GetCurrentCalendarSettings()
    {
        var workingDays = GetDaysBetween(WorkingDayStart, WorkingDayEnd);

        return new CalendarSettings(FirstDayOfWeek,
                                    workingDays,
                                    IsWorkingHoursEnabled,
                                    WorkingDayStart,
                                    WorkingDayEnd,
                                    WorkingHourStart,
                                    WorkingHourEnd,
                                    HourHeight,
                                    DateTimeDisplayFormatter.GetTimeDisplayType(CalendarTimeFormatPreference, GetCurrentLanguageCulture()),
                                    GetCurrentLanguageCulture(),
                                    CalendarTimedDayHeaderDateFormat,
                                    CalendarEventDisplayMode,
                                    IsCalendarCurrentTimeLineEnabled);
    }

    private static CultureInfo GetCurrentLanguageCulture()
        => CultureInfo.CurrentCulture;

    private List<DayOfWeek> GetDaysBetween(DayOfWeek startDay, DayOfWeek endDay)
    {
        var daysOfWeek = new List<DayOfWeek>();

        int currentDay = (int)startDay;
        int endDayInt = (int)endDay;

        // If endDay is before startDay in the week, wrap around
        if (endDayInt < currentDay)
        {
            endDayInt += 7;
        }

        // Collect days from startDay to endDay
        while (currentDay <= endDayInt)
        {
            daysOfWeek.Add((DayOfWeek)(currentDay % 7));
            currentDay++;
        }

        return daysOfWeek;
    }

    private static void WritePreferenceValue(Utf8JsonWriter writer, string propertyName, object? value)
    {
        if (value == null)
        {
            writer.WriteNull(propertyName);
            return;
        }

        switch (value)
        {
            case string stringValue:
                writer.WriteString(propertyName, stringValue);
                return;
            case bool boolValue:
                writer.WriteBoolean(propertyName, boolValue);
                return;
            case int intValue:
                writer.WriteNumber(propertyName, intValue);
                return;
            case long longValue:
                writer.WriteNumber(propertyName, longValue);
                return;
            case double doubleValue:
                writer.WriteNumber(propertyName, doubleValue);
                return;
            case float floatValue:
                writer.WriteNumber(propertyName, floatValue);
                return;
            case Guid guidValue:
                writer.WriteString(propertyName, guidValue);
                return;
            case TimeSpan timeSpanValue:
                writer.WriteString(propertyName, timeSpanValue.ToString("c", CultureInfo.InvariantCulture));
                return;
        }

        var valueType = Nullable.GetUnderlyingType(value.GetType()) ?? value.GetType();
        if (valueType.IsEnum)
        {
            writer.WriteString(propertyName, value.ToString());
            return;
        }

        writer.WriteString(propertyName, Convert.ToString(value, CultureInfo.InvariantCulture));
    }

    private static object? ReadPreferenceValue(Type propertyType, JsonElement value)
    {
        var targetType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;

        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (targetType == typeof(string))
        {
            return value.GetString() ?? string.Empty;
        }

        if (targetType == typeof(bool))
        {
            return value.GetBoolean();
        }

        if (targetType == typeof(int))
        {
            return value.GetInt32();
        }

        if (targetType == typeof(long))
        {
            return value.GetInt64();
        }

        if (targetType == typeof(double))
        {
            return value.GetDouble();
        }

        if (targetType == typeof(float))
        {
            return value.GetSingle();
        }

        if (targetType == typeof(Guid))
        {
            return Guid.Parse(value.GetString() ?? string.Empty);
        }

        if (targetType == typeof(TimeSpan))
        {
            return TimeSpan.Parse(value.GetString() ?? string.Empty, CultureInfo.InvariantCulture);
        }

        if (targetType.IsEnum)
        {
            return Enum.Parse(targetType, value.GetString() ?? string.Empty, true);
        }

        return Convert.ChangeType(value.GetString(), targetType, CultureInfo.InvariantCulture);
    }

    private string GetOrCreateDiagnosticId()
    {
        var diagnosticId = _configurationService.Get(nameof(DiagnosticId), string.Empty);

        if (!Guid.TryParse(diagnosticId, out _))
        {
            diagnosticId = Guid.NewGuid().ToString();
            SaveProperty(nameof(DiagnosticId), diagnosticId);
        }

        return diagnosticId;
    }

    private sealed record PreferenceAccessor(
        string Name,
        Type PropertyType,
        Func<PreferencesService, object?> Getter,
        Action<PreferencesService, object?> Setter);

    private static partial PreferenceAccessor[] GetGeneratedSyncablePreferenceProperties();

    private static IEnumerable<PreferenceAccessor> GetSyncablePreferenceProperties()
        => GetGeneratedSyncablePreferenceProperties();
}
