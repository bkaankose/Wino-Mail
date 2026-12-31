using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CommunityToolkit.WinUI.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.Text;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.AccountIcon;
using Wino.Mail.Controls.Core;
using Wino.Mail.Controls.Core.AccountIcon;
using Wino.Mail.Controls.Core.HoverActions;
using Wino.Mail.Controls.HoverActions;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI;
using Wino.Mail.WinUI.Controls;
using Wino.Services;
using Wino.Mail.ViewModels.Models.Accounts;
using WinRT;

namespace Wino.Mail.WinUI.Helpers;

public static class XamlHelpers
{
    private static CultureInfo AppDisplayCulture => CultureInfo.CurrentCulture;
    private static IPreferencesService? PreferencesService => WinoApplication.Current.Services.GetService<IPreferencesService>();
    private static IPictureStorageService PictureStorageService => WinoApplication.Current.Services.GetRequiredService<IPictureStorageService>();
    private static AccountSenderPictureDirectory AccountSenderPictureDirectory => WinoApplication.Current.Services.GetRequiredService<AccountSenderPictureDirectory>();

    #region Mail Filter Editor

    public static WinoIconGlyph GetFilterFieldGlyph(MailFilterConditionField field) => MailFilterDisplay.GetFieldGlyph(field);

    public static WinoIconGlyph GetFilterActionGlyph(MailFilterActionType action) => MailFilterDisplay.GetActionGlyph(action);

    [DynamicWindowsRuntimeCast(typeof(Brush))]
    private static Brush GetThemeBrush(string key, string fallbackKey = "AccentFillColorDefaultBrush")
    {
        if (Application.Current.Resources.TryGetValue(key, out var resource) && resource is Brush brush)
            return brush;

        return Application.Current.Resources[fallbackKey] as Brush;
    }

    public static Brush GetFilterActionIconBackground(MailFilterActionType action) => GetThemeBrush(action switch
    {
        MailFilterActionType.MarkRead or MailFilterActionType.MarkAsNotJunk => "SystemFillColorSuccessBackgroundBrush",
        MailFilterActionType.SetFlag or MailFilterActionType.ClearFlag => "SystemFillColorCautionBackgroundBrush",
        MailFilterActionType.MoveToJunk or MailFilterActionType.SoftDelete or MailFilterActionType.HardDelete => "SystemFillColorCriticalBackgroundBrush",
        _ => "SystemFillColorAttentionBackgroundBrush"
    }, "SubtleFillColorSecondaryBrush");

    public static Brush GetFilterActionIconForeground(MailFilterActionType action) => GetThemeBrush(action switch
    {
        MailFilterActionType.MarkRead or MailFilterActionType.MarkAsNotJunk => "SystemFillColorSuccessBrush",
        MailFilterActionType.SetFlag or MailFilterActionType.ClearFlag => "SystemFillColorCautionBrush",
        MailFilterActionType.MoveToJunk or MailFilterActionType.SoftDelete or MailFilterActionType.HardDelete => "SystemFillColorCriticalBrush",
        _ => "SystemFillColorAttentionBrush"
    });

    // Daily briefing tiles: one Fluent system fill pair per semantic tone, so categories stay
    // colorful without hand-picked colors that break in high contrast.
    public static Brush GetBriefingToneBackground(DailyBriefingTone tone) => GetThemeBrush(tone switch
    {
        DailyBriefingTone.Critical => "SystemFillColorCriticalBackgroundBrush",
        DailyBriefingTone.Caution => "SystemFillColorCautionBackgroundBrush",
        DailyBriefingTone.Success => "SystemFillColorSuccessBackgroundBrush",
        DailyBriefingTone.Attention => "SystemFillColorAttentionBackgroundBrush",
        _ => "SubtleFillColorSecondaryBrush"
    }, "SubtleFillColorSecondaryBrush");

    public static Brush GetBriefingToneForeground(DailyBriefingTone tone) => GetThemeBrush(tone switch
    {
        DailyBriefingTone.Critical => "SystemFillColorCriticalBrush",
        DailyBriefingTone.Caution => "SystemFillColorCautionBrush",
        DailyBriefingTone.Success => "SystemFillColorSuccessBrush",
        DailyBriefingTone.Attention => "SystemFillColorAttentionBrush",
        _ => "TextFillColorSecondaryBrush"
    }, "TextFillColorSecondaryBrush");

    public static Visibility GetBriefingNeutralToneVisibility(DailyBriefingTone tone)
        => tone == DailyBriefingTone.Neutral ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility GetBriefingNonNeutralToneVisibility(DailyBriefingTone tone)
        => tone == DailyBriefingTone.Neutral ? Visibility.Collapsed : Visibility.Visible;

    public static Brush GetBriefingPriorityBorderBrush(bool isPriority)
        => GetThemeBrush(isPriority ? "SystemFillColorCriticalBackgroundBrush" : "CardStrokeColorDefaultBrush", "CardStrokeColorDefaultBrush");

    public static Brush GetSelectionBorderBrush(bool isSelected)
        => GetThemeBrush(isSelected ? "AccentFillColorDefaultBrush" : "CardStrokeColorDefaultBrush");

    public static Brush GetCriticalOrSecondaryTextBrush(bool isCritical)
        => GetThemeBrush(isCritical ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush", "TextFillColorSecondaryBrush");

    public static Brush GetRemoteContentPolicyBrush(RemoteContentSenderPolicy? policy) => GetThemeBrush(policy switch
    {
        RemoteContentSenderPolicy.LoadEverything => "SystemFillColorSuccessBrush",
        RemoteContentSenderPolicy.ImagesOnly => "SystemFillColorCautionBrush",
        RemoteContentSenderPolicy.Block => "SystemFillColorCriticalBrush",
        _ => "SubtleFillColorTransparentBrush"
    });

    public static int GetManagementCardSpan(bool isProviderAvailable) => isProviderAvailable ? 1 : 2;

    #endregion

    #region Converters

    public static Thickness GetMailItemControlMargin(bool isDisplayedInThread) => isDisplayedInThread ? new Thickness(40, 0, 6, 0) : new Thickness(6, 0, 6, 0);
    public static Thickness GetCompactMailListRowMargin(global::Wino.Mail.Controls.Core.MailListRowKind kind)
        => kind == global::Wino.Mail.Controls.Core.MailListRowKind.ThreadChild ? new Thickness(20, 0, 0, 0) : new Thickness(0);
    public static Thickness GetDetailedMailListRowMargin(global::Wino.Mail.Controls.Core.MailListRowKind kind)
        => kind == global::Wino.Mail.Controls.Core.MailListRowKind.ThreadChild ? new Thickness(24, 0, 0, 0) : new Thickness(0);
    public static Thickness GetMailGroupHeaderPadding()
        => (PreferencesService?.MailItemDisplayMode ?? MailListDisplayMode.Spacious) switch
        {
            MailListDisplayMode.Compact or MailListDisplayMode.SingleLine => new Thickness(12, 8, 12, 8),
            MailListDisplayMode.Medium => new Thickness(12, 10, 12, 10),
            _ => new Thickness(12),
        };
    public static Thickness GetMailGroupHeaderMargin()
    {
        if (PreferencesService?.IsFlatLayoutEnabled == true)
            return new Thickness(0);

        return PreferencesService?.MailItemDisplayMode is MailListDisplayMode.Compact or MailListDisplayMode.SingleLine ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 0, 6);
    }
    public static bool IsThreadMessageHead(global::Wino.Mail.Controls.Core.MailListRowKind kind)
        => kind == global::Wino.Mail.Controls.Core.MailListRowKind.ThreadHead;
    public static WinoIconGlyph GetThreadChevronGlyph(bool isExpanded) => isExpanded ? WinoIconGlyph.ChevronDown : WinoIconGlyph.ChevronRight;

    public static WinoIconGlyph GetAppSourceGlyph(AccountCapabilityMode mode) => mode == AccountCapabilityMode.Local ? WinoIconGlyph.Desktop : WinoIconGlyph.Globe;
    public static bool IsMultiple(int count) => count > 1;
    public static bool ReverseIsMultiple(int count) => count < 1;
    public static PopupPlacementMode GetPlaccementModeForCalendarType(CalendarDisplayType type)
    {
        return type switch
        {
            CalendarDisplayType.Week => PopupPlacementMode.Right,
            _ => PopupPlacementMode.Bottom,
        };
    }

    public static Visibility ReverseBoolToVisibilityConverter(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static string GetActionCardCopyName(string label) => string.Format(CultureInfo.CurrentCulture, Translator.ActionCard_CopyValueFormat, label);
    public static Visibility BoolToVisibilityConverter(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static double GetShelfItemOpacity(bool isDimmed) => isDimmed ? 0.4 : 1.0;
    public static Thickness GetShelfItemBorderThickness(bool isMatched) => new(isMatched ? 2 : 0);
    public static Thickness GetCalendarPaneItemMargin(bool isPaneCompact) => isPaneCompact ? new Thickness(0) : new Thickness(8, 0, 8, 0);
    public static Visibility ReverseVisibilityConverter(Visibility visibility) => visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    public static bool ReverseBoolConverter(bool value) => !value;
    public static GridLength DoubleToGridLength(double value) => new(value);
    public static bool AreEqual(int value1, int value2) => value1 == value2;
    public static bool ShouldDisplayPreview(string text) => text == null ? false : text.Any(x => char.IsLetter(x));
    public static bool CountToBooleanConverter(int value) => value > 0;
    public static bool IsMailSearchScope(MailSearchScope scope, string expected) => scope.ToString() == expected;
    public static bool ObjectEquals(object obj1, object obj2) => object.Equals(obj1, obj2);
    public static Visibility CountToVisibilityConverter(int value) => value > 0 ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility CountToVisibilityConverterWithThreshold(int value, int threshold) => value > threshold ? Visibility.Visible : Visibility.Collapsed;
    public static ListViewSelectionMode BoolToSelectionMode(bool isSelectionMode) => isSelectionMode ? ListViewSelectionMode.Extended : ListViewSelectionMode.Single;
    public static string BoolToSelectionModeText(bool isSelectionMode) => isSelectionMode ? Translator.Buttons_Cancel : Translator.Buttons_Multiselect;
    public static string ConditionalString(bool condition, string trueValue, string falseValue) => condition ? trueValue : falseValue;

    // Contacts
    // The favorite star itself is drawn by the pages: a brush resolved here would come from the
    // application dictionary and follow the system theme instead of the page theme.
    /// <summary>Chevron of an expandable pane entry: up while expanded, down while collapsed.</summary>
    public static string GetExpanderGlyph(bool isExpanded) => isExpanded ? "\uE70E" : "\uE70D";

    public static string GetFavoriteTooltip(bool isFavorite) => isFavorite ? Translator.ContactAction_Unfavorite : Translator.ContactAction_Favorite;
    public static bool HasText(string value) => !string.IsNullOrWhiteSpace(value);
    public static ContactPhoneKind[] GetPhoneKinds() => Enum.GetValues<ContactPhoneKind>();
    /// <summary>Each postal address slot is labelled with the glyph for its kind.</summary>
    public static WinoIconGlyph GetPostalAddressKindGlyph(ContactPostalAddressKind kind) => kind switch
    {
        ContactPostalAddressKind.Home => WinoIconGlyph.Home,
        ContactPostalAddressKind.Business => WinoIconGlyph.Briefcase,
        _ => WinoIconGlyph.Location,
    };

    /// <summary>Section header badges show how many entries a collapsed section holds.</summary>
    public static string CountToText(int value) => value.ToString();

    // To Do
    // The star reuses the contacts favorite idiom: filled glyph when set, outline when not.
    public static WinoIconGlyph GetTaskImportanceGlyph(bool isImportant) => isImportant ? WinoIconGlyph.StarFilled : WinoIconGlyph.Star;

    public static bool IsTaskSort(TaskSortKind selectedSort, string sortKey) => ToDoPageViewModel.ParseSortKey(sortKey) == selectedSort;

    /// <summary>
    /// Task state never resolves a brush here. A brush taken from the application dictionary
    /// carries the application theme instead of the theme of the element that draws it, so a
    /// dark shell painted these with the light palette. State-dependent colors now live on the
    /// page as <c>{ThemeResource}</c> values, and task state only picks which element is shown.
    /// </summary>
    public static Visibility GetTaskDueVisibility(bool hasDueDate, bool isOverdue)
        => hasDueDate && !isOverdue ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility GetTaskOverdueVisibility(bool hasDueDate, bool isOverdue)
        => hasDueDate && isOverdue ? Visibility.Visible : Visibility.Collapsed;

    public static TextDecorations GetTaskTitleDecorations(bool isCompleted)
        => isCompleted ? TextDecorations.Strikethrough : TextDecorations.None;

    /// <summary>A completed title keeps the theme's own text color and recedes with opacity.</summary>
    public static double GetTaskTitleOpacity(bool isCompleted) => isCompleted ? 0.6 : 1d;

    public static double GetHiddenItemOpacity(bool isVisible) => isVisible ? 1d : 0.5;

    public static double GetDimmedOpacity(bool isDimmed) => isDimmed ? 0.6 : 1d;

    /// <summary>x:Bind cannot convert double to GridLength, so the drawer width comes through here.</summary>
    public static GridLength GetTaskDrawerWidth(bool isOpen, bool isCompactLayout)
        => isOpen
            ? (isCompactLayout ? new GridLength(1, GridUnitType.Star) : new GridLength(340))
            : new GridLength(0);

    public static GridLength GetTaskListWidth(bool isDrawerOpen, bool isCompactLayout)
        => isDrawerOpen && isCompactLayout ? new GridLength(0) : new GridLength(1, GridUnitType.Star);

    /// <summary>x:Bind will not widen the step counts to the double the ProgressBar expects.</summary>
    public static double GetTaskStepCountValue(int count) => count;

    public static WinoIconGlyph GetCompletedGroupCaretGlyph(bool isExpanded) => isExpanded ? WinoIconGlyph.ChevronUp : WinoIconGlyph.ChevronDown;
    public static Visibility TextToVisibility(string value) => string.IsNullOrWhiteSpace(value) ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility NotNullToVisibility(object value) => value is null ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility CountToInvertedVisibility(int count) => count > 0 ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility NullToVisibility(object value) => value is null ? Visibility.Visible : Visibility.Collapsed;

    // Profile editor footer: visible while saving or when the ViewModel left a message behind.
    public static Visibility GetProfileStatusVisibility(bool isBusy, string message) => isBusy || !string.IsNullOrWhiteSpace(message) ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility GetProfileSavedVisibility(string message) => message == Translator.WinoAccount_Profile_Saved ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility GetProfileFailedVisibility(string message) => !string.IsNullOrWhiteSpace(message) && message != Translator.WinoAccount_Profile_Saved ? Visibility.Visible : Visibility.Collapsed;
    public static string GetProfileStatusText(bool isBusy, string message) => isBusy ? Translator.WinoAccount_Profile_Saving : message;

    // Contact detail helpers take the contact itself: x:Bind skips a function call when a leaf argument is null,
    // so binding nullable fields directly would keep the previous contact's value on screen.
    public static Visibility ContactBirthdayVisibility(AccountContact? contact)
        => string.IsNullOrWhiteSpace(FormatContactBirthday(contact)) ? Visibility.Collapsed : Visibility.Visible;

    public static string FormatContactBirthday(AccountContact? contact)
        => contact is null ? string.Empty : FormatBirthday(contact.BirthdayYear, contact.BirthdayMonth, contact.BirthdayDay);

    public static Visibility ContactWebsiteVisibility(AccountContact? contact) => TextToVisibility(contact?.Website);
    public static Visibility ContactNotesVisibility(AccountContact? contact) => TextToVisibility(contact?.Notes);

    public static string FormatBirthday(int? year, int? month, int? day) => ContactDisplayFormatter.FormatBirthday(year, month, day);
    public static bool GetGravatarEnabled() => PreferencesService?.IsGravatarEnabled ?? true;
    public static bool GetFaviconEnabled() => PreferencesService?.IsFaviconEnabled ?? true;

    public static string GetPrivacyMenuItemHint(string? hint)
        => string.IsNullOrEmpty(hint) ? string.Empty : $"  {hint}";

    public static string GetSenderAddressSuffix(string? fromName, string? fromAddress)
        => Wino.Mail.ViewModels.Collections.MailRowPresentation.SenderAddressSuffix(
            fromName, fromAddress, PreferencesService?.AlwaysShowSenderAddress == true);

    /// <summary>
    /// Every shell pane draws account identity at one size, so a row reads the same
    /// in mail, contacts and tasks.
    /// </summary>
    public const double ShellAccountIconSize = 28d;

    public static IAccountIconInfo? GetAccountIconInfo(MailAccount? account)
        => account is null
            ? null
            : MailAccountIconInfoFactory.Create(account, PictureStorageService);

    public static IAccountIconInfo GetAccountIconInfo(
        MailAccount? account,
        MailProviderType providerType,
        SpecialImapProvider specialImapProvider)
        => account is null
            ? MailAccountIconInfoFactory.CreateProviderFallback(providerType, specialImapProvider)
            : MailAccountIconInfoFactory.Create(account, PictureStorageService);

    public static IconElement GetAccountOrGlyphIcon(MailAccount? account, string glyph)
        => account is null
            ? new Wino.Mail.WinUI.Controls.WinoFontIcon { FontSize = 15, Glyph = glyph }
            : new WinoAccountIcon
            {
                Account = GetAccountIconInfo(account),
                IconSize = ShellAccountIconSize
            };

    public static object GetContactPicture(
        AccountContact? contact,
        string? displayName,
        string? address)
        => GetContactPicture(contact, displayName, address, null);

    private static object GetContactPicture(
        AccountContact? contact,
        string? displayName,
        string? address,
        SenderMessageKey? message)
    {
        var resolvedName = !string.IsNullOrWhiteSpace(contact?.Name)
            ? contact.Name
            : displayName ?? string.Empty;
        var resolvedAddress = !string.IsNullOrWhiteSpace(contact?.Address)
            ? contact.Address
            : address ?? string.Empty;
        // A sender that is one of the user's own accounts shows that account's picture
        // before any Gravatar or initials fallback.
        var localImagePath = (contact?.ContactPictureFileId is Guid fileId
                ? PictureStorageService.GetPicturePath(PictureKind.Contact, fileId)
                : null)
            ?? AccountSenderPictureDirectory.GetProfilePicturePath(resolvedAddress);

        return new ContactPictureIdentity(resolvedName, resolvedAddress, localImagePath, message);
    }

    public static object GetSenderContactPicture(string? displayName, string? address)
        => GetContactPicture(null, displayName, address, null);

    public static object GetContactPicture(IMailItemDisplayInformation? item)
        => item is null
            ? new ContactPictureIdentity(string.Empty, string.Empty)
            : GetContactPicture(item.SenderContact, item.FromName, item.FromAddress, SenderPictureMessages.For(item));

    /// <summary>
    /// Resolves the avatar identity from a projected row's untyped source item. The mail list
    /// row templates bind through this so the avatar lives in the container's own compiled
    /// template, which is the only place <c>x:Phase</c> actually defers work.
    /// </summary>
    public static object GetRowContactPicture(object? sourceItem)
        => GetContactPicture(sourceItem as IMailItemDisplayInformation);

    public static MailItemViewModel? GetRowMailItem(object? sourceItem)
        => sourceItem as MailItemViewModel;

    public static object GetThreadHeadContactPicture(IReadOnlyList<IMailListSourceItem>? leaves, object? sourceItem)
        => GetContactPicture(GetThreadHeadParty(leaves, sourceItem) ?? sourceItem as IMailItemDisplayInformation);

    /// <summary>
    /// The sender a thread head shows in place of its newest mail's sender, or null when that mail's own
    /// sender is the right one.
    /// </summary>
    public static string? GetThreadHeadSender(IReadOnlyList<IMailListSourceItem>? leaves, object? sourceItem)
        => GetThreadHeadParty(leaves, sourceItem)?.FromName;

    private static MailItemViewModel? GetThreadHeadParty(IReadOnlyList<IMailListSourceItem>? leaves, object? sourceItem)
    {
        if (leaves is null) return null;

        var party = Wino.Mail.ViewModels.Collections.MailRowPresentation.DisplayParty(leaves.OfType<MailItemViewModel>());
        return party is null || ReferenceEquals(party, sourceItem) ? null : party;
    }

    public static object GetContactPicture(IContactDisplayItem? item)
        => item is null
            ? new ContactPictureIdentity(string.Empty, string.Empty)
            : GetContactPicture(item.PreviewContact, item.DisplayName, item.Address);

    // A recipient chip shows only the name, so the address is spoken with it.
    public static string GetRecipientAutomationName(string? displayName, string? address)
    {
        var name = displayName?.Trim() ?? string.Empty;
        var mailAddress = address?.Trim() ?? string.Empty;

        if (name.Length == 0 || string.Equals(name, mailAddress, StringComparison.OrdinalIgnoreCase))
            return mailAddress;

        return mailAddress.Length == 0 ? name : $"{name}, {mailAddress}";
    }

    public static Microsoft.UI.Xaml.Media.Imaging.BitmapImage? Base64ToBitmapImage(string base64String)
    {
        if (string.IsNullOrEmpty(base64String))
            return null;

        try
        {
            var imageBytes = Convert.FromBase64String(base64String);
            using var stream = new System.IO.MemoryStream(imageBytes);
            var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
            bitmap.SetSource(stream.AsRandomAccessStream());
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public static Microsoft.UI.Xaml.Media.Imaging.BitmapImage? GetContactEditorPreviewPicture(byte[]? imageBytes, string? imagePath)
    {
        try
        {
            var bytes = imageBytes;
            if ((bytes is null || bytes.Length == 0) && !string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath))
                bytes = File.ReadAllBytes(imagePath);

            if (bytes is null || bytes.Length == 0)
                return null;

            using var stream = new MemoryStream(bytes);
            var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
            bitmap.SetSource(stream.AsRandomAccessStream());
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public static Microsoft.UI.Xaml.Media.Imaging.BitmapImage? AccountAvatarToBitmapImage(string? path)
        => GetContactEditorPreviewPicture(null, path);

    public static Microsoft.UI.Xaml.Media.Imaging.BitmapImage? StringToBitmapImage(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
            return null;

        try
        {
            var uri = imagePath.StartsWith("/")
                ? new Uri($"ms-appx://{imagePath}")
                : new Uri(imagePath, UriKind.Absolute);

            return new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(uri);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Warning when the flag is set, informational otherwise. Used by hints that block a flow until
    /// the user changes something outside Wino.
    /// </summary>
    public static InfoBarSeverity BoolToInfoBarSeverity(bool isWarning)
        => isWarning ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;

    public static InfoBarSeverity InfoBarSeverityConverter(InfoBarMessageType messageType)
    {
        return messageType switch
        {
            InfoBarMessageType.Information => InfoBarSeverity.Informational,
            InfoBarMessageType.Success => InfoBarSeverity.Success,
            InfoBarMessageType.Warning => InfoBarSeverity.Warning,
            InfoBarMessageType.Error => InfoBarSeverity.Error,
            _ => InfoBarSeverity.Informational,
        };
    }

    public static WinoIconGlyph InfoBarMessageTypeGlyph(InfoBarMessageType messageType) => messageType switch
    {
        InfoBarMessageType.Success => WinoIconGlyph.CheckmarkCircle,
        InfoBarMessageType.Warning => WinoIconGlyph.Warning,
        InfoBarMessageType.Error => WinoIconGlyph.DismissCircle,
        _ => WinoIconGlyph.Info,
    };

    [DynamicWindowsRuntimeCast(typeof(Brush))]
    public static Brush InfoBarMessageTypeBrush(InfoBarMessageType messageType)
    {
        var key = messageType switch
        {
            InfoBarMessageType.Success => "SystemFillColorSuccessBrush",
            InfoBarMessageType.Warning => "SystemFillColorCautionBrush",
            InfoBarMessageType.Error => "SystemFillColorCriticalBrush",
            _ => "TextFillColorPrimaryBrush",
        };

        return (Brush)Application.Current.Resources[key];
    }

    /// <summary>
    /// Fill of the hero state dot on the intelligence page. Unlike an InfoBar the
    /// neutral state is the accent colour, because the dot has no other meaning.
    /// </summary>
    [DynamicWindowsRuntimeCast(typeof(Brush))]
    public static Brush IntelligenceHeroStateBrush(InfoBarMessageType messageType)
    {
        var key = messageType switch
        {
            InfoBarMessageType.Success => "SystemFillColorSuccessBrush",
            InfoBarMessageType.Warning => "SystemFillColorCautionBrush",
            InfoBarMessageType.Error => "SystemFillColorCriticalBrush",
            _ => "AccentFillColorDefaultBrush",
        };

        return (Brush)Application.Current.Resources[key];
    }

    /// <summary>
    /// Indents a row by a computed amount. The view model works in effective pixels because
    /// <see cref="Thickness"/> is a XAML type it cannot reference.
    /// </summary>
    public static Thickness LeftMargin(double left) => new(left, 0, 0, 0);

    public static SolidColorBrush GetReadableTextColor(string backgroundColor)
    {
        if (!backgroundColor.StartsWith("#")) throw new ArgumentException("Hex color must start with #.");

        backgroundColor = backgroundColor.TrimStart('#');

        if (backgroundColor.Length == 6)
        {
            var r = int.Parse(backgroundColor.Substring(0, 2), NumberStyles.HexNumber);
            var g = int.Parse(backgroundColor.Substring(2, 2), NumberStyles.HexNumber);
            var b = int.Parse(backgroundColor.Substring(4, 2), NumberStyles.HexNumber);

            return ReadableTextColor.PrefersDarkTextByLuminance(r, g, b) ? new SolidColorBrush(Colors.Black) : new SolidColorBrush(Colors.White);
        }
        else
        {
            throw new ArgumentException("Hex color must be 6 characters long (e.g., #RRGGBB).");
        }
    }


    public static Microsoft.UI.Xaml.Controls.NavigationViewDisplayMode NavigationViewDisplayModeConverter(SplitViewDisplayMode splitViewDisplayMode)
    {
        return splitViewDisplayMode switch
        {
            SplitViewDisplayMode.CompactOverlay => Microsoft.UI.Xaml.Controls.NavigationViewDisplayMode.Compact,
            SplitViewDisplayMode.CompactInline => Microsoft.UI.Xaml.Controls.NavigationViewDisplayMode.Minimal,
            SplitViewDisplayMode.Overlay => Microsoft.UI.Xaml.Controls.NavigationViewDisplayMode.Expanded,
            SplitViewDisplayMode.Inline => Microsoft.UI.Xaml.Controls.NavigationViewDisplayMode.Expanded,
            _ => Microsoft.UI.Xaml.Controls.NavigationViewDisplayMode.Minimal,
        };
    }

    public static string GetColorFromHex(Color color) => color.ToHex();
    public static Color GetWindowsColorFromHex(string hex) => hex.ToColor();

    // A text block has no disabled state, so text inside a disabled card takes the disabled text color itself.
    [WinRT.DynamicWindowsRuntimeCast(typeof(Brush))]
    public static Brush GetSecondaryTextBrush(bool isEnabled)
        => (Brush)Application.Current.Resources[isEnabled ? "TextFillColorSecondaryBrush" : "TextFillColorDisabledBrush"];

    public static SolidColorBrush GetSolidColorBrushFromHex(string? colorHex)
        => string.IsNullOrWhiteSpace(colorHex)
            ? GetDefaultBrushForUnderlyingTheme()
            : new SolidColorBrush(colorHex.ToColor());

    private static SolidColorBrush GetDefaultBrushForUnderlyingTheme()
        => new(Wino.Mail.WinUI.WinoApplication.Current.UnderlyingThemeService.IsUnderlyingThemeDark()
            ? Colors.White
            : Colors.Black);

    public static SolidColorBrush GetCategoryTextBrush(string textColorHex, string backgroundColorHex)
        => !string.IsNullOrWhiteSpace(textColorHex)
            ? GetSolidColorBrushFromHex(textColorHex)
            : string.IsNullOrWhiteSpace(backgroundColorHex)
                ? new SolidColorBrush(Colors.Black)
                : GetReadableTextColor(backgroundColorHex);

    public static SolidColorBrush GetCategoryChipBackgroundBrush(string? backgroundColorHex)
        => ContrastThemeHelper.IsActive
            ? GetSystemColorBrush(Windows.UI.ViewManagement.UIElementType.ButtonFace)
            : GetSolidColorBrushFromHex(backgroundColorHex);

    public static SolidColorBrush GetCategoryChipTextBrush(string? textColorHex, string? backgroundColorHex)
        => ContrastThemeHelper.IsActive
            ? GetSystemColorBrush(Windows.UI.ViewManagement.UIElementType.ButtonText)
            : GetCategoryTextBrush(textColorHex ?? string.Empty, backgroundColorHex ?? string.Empty);

    /// <summary>The outline of a category chip: its text color, softened outside contrast themes.</summary>
    public static SolidColorBrush GetCategoryChipBorderBrush(string? textColorHex, string? backgroundColorHex)
    {
        var brush = GetCategoryChipTextBrush(textColorHex, backgroundColorHex);
        if (!ContrastThemeHelper.IsActive)
            brush.Opacity = 0.4;

        return brush;
    }

    public static SolidColorBrush GetCustomTextBrush(string? textColorHex)
        => ContrastThemeHelper.IsActive
            ? GetSystemColorBrush(Windows.UI.ViewManagement.UIElementType.WindowText)
            : GetSolidColorBrushFromHex(textColorHex);

    /// <summary>A virtual folder may set only a text color, so a missing background is transparent instead of the theme's text color.</summary>
    public static SolidColorBrush GetVirtualFolderChipBackgroundBrush(string? backgroundColorHex)
        => ContrastThemeHelper.IsActive
            ? GetSystemColorBrush(Windows.UI.ViewManagement.UIElementType.ButtonFace)
            : string.IsNullOrWhiteSpace(backgroundColorHex)
                ? new SolidColorBrush(Colors.Transparent)
                : GetSolidColorBrushFromHex(backgroundColorHex);

    public static string GetVirtualFolderIconColorHex(string? textColorHex)
        => ContrastThemeHelper.IsActive || string.IsNullOrWhiteSpace(textColorHex) ? string.Empty : textColorHex;

    public static string GetVirtualFolderPreviewName(string? name)
        => string.IsNullOrWhiteSpace(name) ? Translator.VirtualFolderEditor_FolderName : name.Trim();

    public static string GetVirtualFolderRemovePickedFolderName(string folderText)
        => string.Format(Translator.VirtualFolderEditor_RemovePickedFolder, folderText);

    public static SolidColorBrush GetVirtualFolderChipTextBrush(string? textColorHex, string? backgroundColorHex)
        => ContrastThemeHelper.IsActive
            ? GetSystemColorBrush(Windows.UI.ViewManagement.UIElementType.ButtonText)
            : !string.IsNullOrWhiteSpace(textColorHex)
                ? GetSolidColorBrushFromHex(textColorHex)
                : string.IsNullOrWhiteSpace(backgroundColorHex)
                    ? GetDefaultBrushForUnderlyingTheme()
                    : GetReadableTextColor(backgroundColorHex);

    private static SolidColorBrush GetSystemColorBrush(Windows.UI.ViewManagement.UIElementType elementType)
        => new(Wino.Mail.WinUI.Helpers.ContrastThemeHelper.GetSystemColor(elementType));

    public static FontWeight GetFontWeightBySyncState(bool isSyncing) => isSyncing ? FontWeights.SemiBold : FontWeights.Normal;

    [DynamicWindowsRuntimeCast(typeof(Brush))]
    public static Brush GetChoiceCardBorderBrush(bool isSelected)
        => (Brush)Application.Current.Resources[isSelected
            ? "AccentFillColorDefaultBrush"
            : "CardStrokeColorDefaultBrush"];

    public static Thickness GetChoiceCardBorderThickness(bool isSelected) => new(isSelected ? 2 : 1);

    /// <summary>
    /// Collapses a grid column completely when the element inside it is hidden.
    /// </summary>
    public static GridLength GetColumnWidthByVisibility(bool isVisible)
        => isVisible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
    public static FontWeight GetFontWeightByChildSelectedState(bool isChildSelected) => isChildSelected ? FontWeights.SemiBold : FontWeights.Normal;
    public static bool IsMergedAccountIndicatorVisible(bool isSelected, bool isChildSelected, bool isExpanded) => isSelected || (isChildSelected && !isExpanded);
    public static bool IsTreeAccountIndicatorVisible(bool isSelected, bool isExpanded) => isSelected && !isExpanded;
    public static FontWeight GetFontWeightByReadState(bool isChildSelected) => isChildSelected ? FontWeights.Normal : FontWeights.SemiBold;
    public static FontWeight GetMailItemSenderFontWeightByReadState(bool isRead) => isRead ? FontWeights.Normal : FontWeights.Bold;
    public static HoverActionKind GetHoverActionKind(MailOperation operation) => MailListActionResolver.ToHoverActionKind(operation);

    public static HoverActionAnimation GetHoverActionAnimation(MailHoverActionAnimation animation) => animation switch
    {
        MailHoverActionAnimation.Slide => HoverActionAnimation.Slide,
        MailHoverActionAnimation.NoAnimation => HoverActionAnimation.NoAnimation,
        _ => HoverActionAnimation.Popup,
    };

    public static HoverActionPosition GetHoverActionPosition(MailHoverActionPosition position) => position switch
    {
        MailHoverActionPosition.RightTop => HoverActionPosition.RightTop,
        MailHoverActionPosition.RightBottom => HoverActionPosition.RightBottom,
        MailHoverActionPosition.TopCenter => HoverActionPosition.TopCenter,
        MailHoverActionPosition.BottomCenter => HoverActionPosition.BottomCenter,
        _ => HoverActionPosition.RightCenter,
    };

    public static HoverActionButtonSize GetHoverActionButtonSize(MailHoverActionButtonSize size) => size switch
    {
        MailHoverActionButtonSize.Medium => HoverActionButtonSize.Medium,
        MailHoverActionButtonSize.Large => HoverActionButtonSize.Large,
        _ => HoverActionButtonSize.Small,
    };

    public static HoverActionLabels GetHoverActionLabels() => new(
        Translator.HoverActionOption_Archive,
        Translator.HoverActionOption_Delete,
        Translator.HoverActionOption_ToggleFlag,
        Translator.HoverActionOption_ToggleRead,
        Translator.HoverActionOption_MoveJunk);

    public static Visibility StringToVisibilityConverter(string value) => string.IsNullOrWhiteSpace(value) ? Visibility.Collapsed : Visibility.Visible;
    public static System.Collections.ObjectModel.ObservableCollection<Wino.Mail.ViewModels.Common.Data.WinoIntelligenceMailboxItemViewModel>? ItemsWhen(
        bool condition, System.Collections.ObjectModel.ObservableCollection<Wino.Mail.ViewModels.Common.Data.WinoIntelligenceMailboxItemViewModel> items)
        => condition ? items : null;
    public static Visibility StringToVisibilityReversedConverter(string value) => string.IsNullOrWhiteSpace(value) ? Visibility.Visible : Visibility.Collapsed;
    public static bool IsAccountNicknameVisible(string accountNickname, AccountNicknamePosition position, AccountNicknamePosition targetPosition)
        => !string.IsNullOrWhiteSpace(accountNickname) && position == targetPosition;
    public static string GetDraftTagText() => $"[{Translator.Draft}]";
    public static string GetScheduledTagText() => $"[{Translator.SendLater_ScheduledTag}]";
    public static string GetMailItemSubjectForListing(string? subject) => string.IsNullOrWhiteSpace(subject) ? $"({Translator.MailItemNoSubject})" : subject;
    public static TimeFormatPreference CurrentMailTimeFormatPreference
        => PreferencesService?.MailTimeFormatPreference ?? TimeFormatPreference.UseLanguageCulture;

    // A TimePicker takes its clock from the app language, not the regional format or the clock setting.
    public static string GetTimePickerClockIdentifier(TimeFormatPreference timeFormatPreference)
        => GetTimePickerClockIdentifier(DateTimeDisplayFormatter.GetTimeDisplayType(timeFormatPreference, AppDisplayCulture) == DayHeaderDisplayType.TwentyFourHour);

    public static string GetTimePickerClockIdentifier(bool twentyFourHour) => twentyFourHour ? "24HourClock" : "12HourClock";

    public static string GetMailItemDisplaySummaryForListing(bool isDraft, DateTime receivedDate, TimeFormatPreference timeFormatPreference)
    {
        if (isDraft)
            return Translator.Draft;
        else if (!(PreferencesService?.IsMailListGroupHeadersEnabled ?? true))
            return Wino.Mail.ViewModels.Collections.MailRowPresentation.FormatListDate(receivedDate, timeFormatPreference);
        else
        {
            var localTime = receivedDate.ToLocalTime();
            var displayType = DateTimeDisplayFormatter.GetTimeDisplayType(timeFormatPreference, AppDisplayCulture);

            return DateTimeDisplayFormatter.FormatTime(localTime, displayType, AppDisplayCulture);
        }
    }

    // In a virtual folder over several folders the account chip already names the row's folder ("Account · Folder").
    public static string GetConversationFolderText(MailListRowKind kind, string? outsideViewedFolderName, string? virtualFolderLabel)
        => string.IsNullOrEmpty(virtualFolderLabel)
            ? Wino.Mail.ViewModels.Collections.MailRowPresentation.ConversationFolderLabel(kind, outsideViewedFolderName)
            : string.Empty;

    public static string GetRowDateText(MailListRowKind kind, MailListThread? thread, IMailListSourceItem? sourceItem, bool isDayInGroupHeader)
        => Wino.Mail.ViewModels.Collections.MailRowPresentation.RowDateText(
            kind,
            thread,
            sourceItem,
            isDayInGroupHeader,
            CurrentMailTimeFormatPreference);

    /// <summary>The preview line, unless the reason of a Smart Search answer takes its place.</summary>
    public static Visibility GetMailItemPreviewTextVisibility(string text, bool hasSearchReason)
        => hasSearchReason ? Visibility.Collapsed : GetMailItemPreviewTextVisibility(text);

    public static string GetSingleLineMailPreviewText(string text, bool hasSearchReason)
        => hasSearchReason ? string.Empty : GetSingleLineMailPreviewText(text);

    public static string GetSingleLineSearchReason(string? reason)
        => string.IsNullOrEmpty(reason) ? string.Empty : "  " + reason;

    public static Visibility GetMailItemPreviewTextVisibility(string text)
        => (PreferencesService?.IsShowPreviewEnabled ?? true) && ShouldDisplayPreview(text) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The preview a single-line row shows after the subject, on one line; empty when previews are off.</summary>
    public static string GetSingleLineMailPreviewText(string text)
    {
        if (!(PreferencesService?.IsShowPreviewEnabled ?? true) || !ShouldDisplayPreview(text)) return string.Empty;

        return "  " + string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static bool GetMailItemSenderPictureVisibility()
        => PreferencesService?.IsShowSenderPicturesEnabled ?? true;

    // A fixed width keeps the row text in place while the phased sender picture is still being created.
    /// <summary>
    /// The sender picture column of a mail row. Without pictures it keeps a small inset, so the text does not sit
    /// against the selection indicator.
    /// </summary>
    public static GridLength GetSenderPictureColumnWidth(double width)
        => GetMailItemSenderPictureVisibility() ? new GridLength(width) : new GridLength(MailRowTextInsetWithoutPicture);

    private const double MailRowTextInsetWithoutPicture = 10;

    public static string GetCreationDateString(DateTime date, TimeFormatPreference timeFormatPreference)
    {
        // The reader binds this before the MIME is parsed. An unset date must read as nothing,
        // not as "1 January 0001".
        if (date == default) return string.Empty;

        var localTime = date.ToLocalTime();
        var displayType = DateTimeDisplayFormatter.GetTimeDisplayType(timeFormatPreference, AppDisplayCulture);
        return $"{localTime.ToString("D", AppDisplayCulture)} {DateTimeDisplayFormatter.FormatTime(localTime, displayType, AppDisplayCulture)}";
    }
    /// <summary>Shows the Hide button only on the Back from snooze group header.</summary>
    public static Visibility GetBackFromSnoozeHideVisibility(object groupObject)
        => groupObject is global::Wino.Mail.Controls.Core.MailListProjectionGroupKey { IsBackFromSnooze: true }
            ? Visibility.Visible
            : Visibility.Collapsed;

    public static string GetMailGroupDateString(object groupObject)
    {
        if (groupObject is global::Wino.Mail.Controls.Core.MailListGroup mailListGroup)
        {
            groupObject = mailListGroup.Key;
        }

        if (groupObject is global::Wino.Mail.Controls.Core.MailListProjectionGroupKey projectionGroupKey)
        {
            if (projectionGroupKey.IsBackFromSnooze)
                return Translator.MailListGroup_BackFromSnooze;

            if (projectionGroupKey.IsPinned)
                return Translator.FolderCustomization_SectionPinned;

            if (projectionGroupKey.IsFlagged)
                return Translator.MailListGroup_Flagged;

            groupObject = projectionGroupKey.Value!;
        }

        if (groupObject is MailListGroupKey pinnedGroupKey)
        {
            if (pinnedGroupKey.IsPinned)
                return Translator.FolderCustomization_SectionPinned;

            groupObject = pinnedGroupKey.Value!;
        }

        if (groupObject is string stringObject)
            return stringObject;

        if (groupObject is global::Wino.Mail.Controls.Core.MailListDateBucket dateBucket)
            return global::Wino.Mail.ViewModels.Collections.MailRowPresentation.DateBucketTitle(dateBucket);

        object? dateObject = null;

        // From regular mail header template
        if (groupObject is DateTime groupedDate)
            dateObject = groupedDate;
        else if (groupObject is IGrouping<object, MailCopy> groupKey)
        {
            // From semantic group header.
            dateObject = groupKey.Key;
        }

        if (dateObject != null)
        {
            if (dateObject is DateTime dateTimeValue)
            {
                if (dateTimeValue == DateTime.Today)
                    return Translator.Today;
                else if (dateTimeValue == DateTime.Today.AddDays(-1))
                    return Translator.Yesterday;
                else
                {
                    return dateTimeValue.ToString("D", AppDisplayCulture);
                }

            }
            else
                return dateObject.ToString() ?? string.Empty;
        }

        return Translator.UnknownDateHeader;
    }

    public static string GetBreadcrumbStepAutomationName(int stepNumber, string title)
        => stepNumber > 0
            ? string.Format(Translator.Accessibility_BreadcrumbStep, stepNumber, title)
            : title;

    public static string GetAccountSetupStepAutomationName(AccountSetupStepModel? step)
        => step == null
            ? string.Empty
            : string.Format(Translator.Accessibility_AccountSetupStep, step.Title, GetAccountSetupStepStatusText(step.Status));

    public static string GetMailAddressAutomationName(string label, string? displayName, string? address)
    {
        var normalizedLabel = (label ?? string.Empty).Trim().TrimEnd(':');
        var normalizedAddress = address?.Trim() ?? string.Empty;
        var normalizedDisplayName = displayName?.Trim() ?? string.Empty;
        var contactText = string.IsNullOrWhiteSpace(normalizedDisplayName)
            ? normalizedAddress
            : string.Equals(normalizedDisplayName, normalizedAddress, StringComparison.OrdinalIgnoreCase)
                ? normalizedAddress
                : $"{normalizedDisplayName} <{normalizedAddress}>";

        return string.IsNullOrWhiteSpace(normalizedLabel)
            ? contactText
            : $"{normalizedLabel}: {contactText}";
    }

    public static string FormatAutomationName(string format, string? value)
        => string.Format(AppDisplayCulture, format, value ?? string.Empty);

    public static string GetAccountAppAutomationId(WinoApplicationMode app) => $"AccountHubApp{app}";

    public static string GetItemActionAutomationName(string action, string? item)
        => string.IsNullOrWhiteSpace(item) ? action : string.Format(AppDisplayCulture, Translator.Accessibility_ItemAction, action, item);

    public static string GetAccountAutomationName(string? name, string? address)
        => JoinAutomationDetails(name, address);

    public static string GetMergedAccountToolTip(string? name, IEnumerable<MailAccount>? accounts)
        => string.Join(Environment.NewLine,
            new[] { name }
                .Concat(accounts?.Select(account => account.DisplayAddress) ?? Enumerable.Empty<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value)));

    public static string GetContactAutomationName(string? name, string? address, string? source, bool isFavorite)
        => JoinAutomationDetails(name, address, source, isFavorite ? Translator.ContactEditor_Favorite : null);

    public static string GetShortcutAutomationName(string? action, string? keys, string? mode)
        => JoinAutomationDetails(action, keys, mode);

    private static string JoinAutomationDetails(params string?[] values)
        => string.Join(", ", values.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct());

    public static string GetCalendarsForAccountAutomationName(string? accountName)
        => string.Format(Translator.Accessibility_CalendarsForAccount, accountName ?? string.Empty);

    public static string GetCalendarToggleAutomationName(string? calendarName)
        => string.Format(Translator.Accessibility_CalendarToggle, calendarName ?? string.Empty);

    private static string GetAccountSetupStepStatusText(AccountSetupStepStatus status)
        => status switch
        {
            AccountSetupStepStatus.Pending => Translator.Accessibility_SetupStepPending,
            AccountSetupStepStatus.InProgress => Translator.Accessibility_SetupStepInProgress,
            AccountSetupStepStatus.Succeeded => Translator.Accessibility_SetupStepSucceeded,
            AccountSetupStepStatus.Failed => Translator.Accessibility_SetupStepFailed,
            _ => string.Empty
        };


    #endregion

    #region Wino Font Icon Transformation

    public static WinoIconGlyph GetWinoIconGlyph(FilterOptionType type) => type switch
    {
        FilterOptionType.All => WinoIconGlyph.Mail,
        FilterOptionType.Unread => WinoIconGlyph.MarkUnread,
        FilterOptionType.Flagged => WinoIconGlyph.Flag,
        FilterOptionType.Mentions => WinoIconGlyph.NewMail,
        FilterOptionType.Files => WinoIconGlyph.Attachment,
        _ => WinoIconGlyph.None,
    };

    public static WinoIconGlyph GetWinoIconGlyph(SortingOptionType type) => type switch
    {
        SortingOptionType.Sender => WinoIconGlyph.SortTextDesc,
        SortingOptionType.ReceiveDate => WinoIconGlyph.SortLinesDesc,
        SortingOptionType.Flagged => WinoIconGlyph.Flag,
        _ => WinoIconGlyph.None,
    };

    public static WinoIconGlyph GetWinoIconGlyph(MailOperation operation)
    {
        return operation switch
        {
            MailOperation.None => WinoIconGlyph.None,
            MailOperation.Archive => WinoIconGlyph.Archive,
            MailOperation.UnArchive => WinoIconGlyph.UnArchive,
            MailOperation.SoftDelete => WinoIconGlyph.Delete,
            MailOperation.HardDelete => WinoIconGlyph.Delete,
            MailOperation.Move => WinoIconGlyph.Forward,
            MailOperation.MoveToJunk => WinoIconGlyph.Blocked,
            MailOperation.MoveToFocused => WinoIconGlyph.None,
            MailOperation.MoveToOther => WinoIconGlyph.None,
            MailOperation.AlwaysMoveToOther => WinoIconGlyph.None,
            MailOperation.AlwaysMoveToFocused => WinoIconGlyph.None,
            MailOperation.SetFlag => WinoIconGlyph.Flag,
            MailOperation.ClearFlag => WinoIconGlyph.ClearFlag,
            MailOperation.MarkAsRead => WinoIconGlyph.MarkRead,
            MailOperation.MarkAsUnread => WinoIconGlyph.MarkUnread,
            MailOperation.MarkAsNotJunk => WinoIconGlyph.Blocked,
            MailOperation.Ignore => WinoIconGlyph.Ignore,
            MailOperation.Reply => WinoIconGlyph.Reply,
            MailOperation.ReplyAll => WinoIconGlyph.ReplyAll,
            MailOperation.Zoom => WinoIconGlyph.Zoom,
            MailOperation.SaveAs => WinoIconGlyph.Save,
            MailOperation.SaveAsPdf => WinoIconGlyph.Save,
            MailOperation.SaveAsEml => WinoIconGlyph.ViewMessageSource,
            MailOperation.Print => WinoIconGlyph.Print,
            MailOperation.Find => WinoIconGlyph.Find,
            MailOperation.Forward => WinoIconGlyph.Forward,
            MailOperation.DarkEditor => WinoIconGlyph.DarkEditor,
            MailOperation.LightEditor => WinoIconGlyph.LightEditor,
            MailOperation.ViewMessageSource => WinoIconGlyph.ViewMessageSource,
            MailOperation.CreateTask => WinoIconGlyph.TaskList,
            MailOperation.CreateEvent => WinoIconGlyph.Calendar,
            MailOperation.Snooze or MailOperation.Unsnooze or MailOperation.StopIgnoring
                or MailOperation.BlockSender or MailOperation.UnblockSender
                or MailOperation.FollowUp or MailOperation.CancelFollowUp
                or MailOperation.ReadAloud or MailOperation.StopReadAloud => MailOperationDisplay.GetGlyph(operation),
            _ => WinoIconGlyph.None,
        };
    }

    public static WinoIconGlyph GetPathGeometry(FolderOperation operation) => FolderOperationDisplay.GetGlyph(operation);

    public static WinoIconGlyph GetSpecialFolderPathIconGeometry(SpecialFolderType specialFolderType) => SpecialFolderGlyphs.GetGlyph(specialFolderType);

    /// <summary>
    /// A folder row's glyph, with the shared glyphs for folders outside the personal namespace and the role glyphs for
    /// the Inbox, Sent and other role folders of a shared mailbox.
    /// </summary>
    public static WinoIconGlyph GetFolderGlyph(SpecialFolderType specialFolderType, MailFolderScope scope, bool isContainer, bool isSharedOwnerNode, bool isInSharedMailbox, SpecialFolderType roleInMailbox)
        => SpecialFolderGlyphs.GetGlyph(specialFolderType, scope, isContainer || isSharedOwnerNode, isInSharedMailbox ? roleInMailbox : SpecialFolderType.Other);

    public static WinoIconGlyph GetFolderGlyph(IMailItemFolder folder) => SpecialFolderGlyphs.GetGlyph(folder);


    public static WinoIconGlyph GetProviderIcon(MailProviderType providerType, SpecialImapProvider specialImapProvider)
        => MailProviderGlyphs.GetGlyph(providerType, specialImapProvider);

    public static WinoIconGlyph GetProviderIcon(MailProviderType providerType, SpecialImapProvider specialImapProvider, bool isLocalOnly)
        => isLocalOnly ? WinoIconGlyph.Laptop : GetProviderIcon(providerType, specialImapProvider);

    public static WinoIconGlyph GetProviderIcon(MailAccount account)
        => GetProviderIcon(account.ProviderType, account.SpecialImapProvider, account.IsLocalOnly);

    /// <summary>
    /// Builds a Geometry from path markup held as a string. Named apart from the
    /// FolderOperation overload because x:Bind resolves helper functions by name alone and
    /// cannot choose between overloads.
    /// </summary>
    [DynamicWindowsRuntimeCast(typeof(Microsoft.UI.Xaml.Shapes.Path))]
    public static Geometry GetGeometryFromPathMarkup(string pathMarkup)
    {
        string xaml =
        "<Path " +
        "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
        "<Path.Data>" + pathMarkup + "</Path.Data></Path>";
        var path = XamlReader.Load(xaml) as Microsoft.UI.Xaml.Shapes.Path;
        if (path?.Data == null)
        {
            return new PathGeometry();
        }

        Geometry geometry = path.Data;
        path.Data = null;
        return geometry;
    }

    #endregion

    #region Internationalization

    // Calendar pickers otherwise start the week where the display language does, not where the calendar setting says.
    public static Windows.Globalization.DayOfWeek ToGlobalizationDayOfWeek(DayOfWeek dayOfWeek)
        => dayOfWeek switch
        {
            DayOfWeek.Sunday => Windows.Globalization.DayOfWeek.Sunday,
            DayOfWeek.Monday => Windows.Globalization.DayOfWeek.Monday,
            DayOfWeek.Tuesday => Windows.Globalization.DayOfWeek.Tuesday,
            DayOfWeek.Wednesday => Windows.Globalization.DayOfWeek.Wednesday,
            DayOfWeek.Thursday => Windows.Globalization.DayOfWeek.Thursday,
            DayOfWeek.Friday => Windows.Globalization.DayOfWeek.Friday,
            DayOfWeek.Saturday => Windows.Globalization.DayOfWeek.Saturday,
            _ => Windows.Globalization.DayOfWeek.Monday
        };

    public static string GetOperationString(MailOperation operation)
    {
        return operation switch
        {
            MailOperation.None => "unknown",
            MailOperation.Archive => Translator.MailOperation_Archive,
            MailOperation.UnArchive => Translator.MailOperation_Unarchive,
            MailOperation.SoftDelete => Translator.MailOperation_Delete,
            MailOperation.HardDelete => Translator.MailOperation_Delete,
            MailOperation.Move => Translator.MailOperation_Move,
            MailOperation.MoveToJunk => Translator.MailOperation_MarkAsJunk,
            MailOperation.MoveToFocused => Translator.MailOperation_MoveFocused,
            MailOperation.MoveToOther => Translator.MailOperation_MoveOther,
            MailOperation.AlwaysMoveToOther => Translator.MailOperation_AlwaysMoveOther,
            MailOperation.AlwaysMoveToFocused => Translator.MailOperation_AlwaysMoveFocused,
            MailOperation.SetFlag => Translator.MailOperation_SetFlag,
            MailOperation.ClearFlag => Translator.MailOperation_ClearFlag,
            MailOperation.MarkAsRead => Translator.MailOperation_MarkAsRead,
            MailOperation.MarkAsUnread => Translator.MailOperation_MarkAsUnread,
            MailOperation.MarkAsNotJunk => Translator.MailOperation_MarkNotJunk,
            MailOperation.Seperator => string.Empty,
            MailOperation.Ignore => Translator.MailOperation_Ignore,
            MailOperation.Reply => Translator.MailOperation_Reply,
            MailOperation.ReplyAll => Translator.MailOperation_ReplyAll,
            MailOperation.Zoom => Translator.MailOperation_Zoom,
            MailOperation.SaveAs => Translator.MailOperation_SaveAs,
            MailOperation.SaveAsPdf => Translator.Buttons_PDF,
            MailOperation.SaveAsEml => Translator.Buttons_EML,
            MailOperation.Find => Translator.MailOperation_Find,
            MailOperation.Forward => Translator.MailOperation_Forward,
            MailOperation.DarkEditor => string.Empty,
            MailOperation.LightEditor => string.Empty,
            MailOperation.Print => Translator.MailOperation_Print,
            MailOperation.ViewMessageSource => Translator.MailOperation_ViewMessageSource,
            MailOperation.RetryDraftUpload => Translator.Draft_RetryUpload,
            MailOperation.Navigate => Translator.MailOperation_Navigate,
            MailOperation.CreateTask => Translator.MailOperation_CreateTask,
            MailOperation.CreateEvent => Translator.MailOperation_CreateEvent,
            MailOperation.Snooze or MailOperation.Unsnooze or MailOperation.StopIgnoring
                or MailOperation.BlockSender or MailOperation.UnblockSender
                or MailOperation.FollowUp or MailOperation.CancelFollowUp
                or MailOperation.ReadAloud or MailOperation.StopReadAloud => MailOperationDisplay.GetTitle(operation),
            _ => "unknown",
        };
    }

    public static string GetOperationString(FolderOperation operation) => FolderOperationDisplay.GetTitle(operation);

    #endregion
}
