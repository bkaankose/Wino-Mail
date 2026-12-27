using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Browsers;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Settings;
using Wino.Core.Domain.Models.Translations;
using Wino.Core.Services;
using Wino.Mail.ViewModels.Data;
using Wino.Core.Domain.Messaging.Client.Navigation;

namespace Wino.Mail.ViewModels;

public partial class ReadComposePanePageViewModel : MailBaseViewModel
{
    public IPreferencesService PreferencesService { get; set; }
    public List<string> AvailableFonts { get; }
    public List<AppLanguageModel> AvailableSpellCheckLanguages { get; }

    /// <summary>The spell-check languages with a check box each; the composer checks every selected one.</summary>
    public List<SpellCheckLanguageChoice> SpellCheckLanguageChoices { get; }

    public string SpellCheckLanguagesSummary
    {
        get
        {
            var selected = SpellCheckLanguageChoices.FindAll(choice => choice.IsSelected);
            return selected.Count switch
            {
                0 => Translator.SettingsComposerSpellCheckLanguages_None,
                1 => selected[0].DisplayName,
                _ => string.Format(Translator.SettingsComposerSpellCheckLanguages_Count, selected.Count)
            };
        }
    }

    // The selected codes in the order they were picked; the first is the main language.
    private readonly List<string> _spellCheckLanguageOrder;

    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string CurrentReaderFont { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial int CurrentReaderFontSize { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string CurrentComposerFont { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial int CurrentComposerFontSize { get; set; }

    [ObservableProperty]
    public partial AppLanguageModel? CurrentSpellCheckLanguage { get; set; }

    private readonly IMailDialogService _dialogService;

    public List<string> AttachmentSaveModeOptions { get; } =
    [
        Translator.SettingsAttachmentSave_AskEveryTime,
        Translator.SettingsAttachmentSave_ToFolder
    ];

    /// <summary>0 asks for a folder on every save, 1 saves to <see cref="AttachmentSaveFolderPath"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAttachmentSaveFolderMode))]
    public partial int SelectedAttachmentSaveModeIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AttachmentSaveFolderText))]
    public partial string AttachmentSaveFolderPath { get; set; } = string.Empty;

    public string AttachmentSaveFolderText
        => string.IsNullOrWhiteSpace(AttachmentSaveFolderPath) ? Translator.SettingsAttachmentSave_NoFolder : AttachmentSaveFolderPath;

    public bool IsAttachmentSaveFolderMode => SelectedAttachmentSaveModeIndex == 1;

    private static readonly MailContentTheme[] ReaderContentThemes =
        [MailContentTheme.FollowApplication, MailContentTheme.Light, MailContentTheme.Dark];
    private static readonly MailDarkModeMethod[] ReaderDarkModeMethods =
        [MailDarkModeMethod.Adaptive, MailDarkModeMethod.Inverted];

    public List<string> ReaderContentThemeOptions { get; } =
    [
        Translator.SettingsReaderMessageColors_FollowApplication,
        Translator.SettingsReaderMessageColors_AlwaysLight,
        Translator.SettingsReaderMessageColors_AlwaysDark
    ];

    [ObservableProperty]
    public partial int SelectedReaderContentThemeIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedReaderDarkModeMethodIndex { get; set; }

    private static readonly ComposerMentionRecipient[] MentionRecipients =
        [ComposerMentionRecipient.None, ComposerMentionRecipient.To, ComposerMentionRecipient.Cc, ComposerMentionRecipient.Bcc];
    private static readonly ComposerMentionFormat[] MentionFormats =
        [ComposerMentionFormat.NameAndAddress, ComposerMentionFormat.Name, ComposerMentionFormat.Address];

    public List<string> MentionRecipientOptions { get; } =
    [
        Translator.SettingsComposerMentions_AddToNone,
        Translator.SettingsComposerMentions_AddToTo,
        Translator.SettingsComposerMentions_AddToCc,
        Translator.SettingsComposerMentions_AddToBcc
    ];

    public List<string> MentionFormatOptions { get; } =
    [
        Translator.SettingsComposerMentions_FormatNameAndAddress,
        Translator.SettingsComposerMentions_FormatName,
        Translator.SettingsComposerMentions_FormatAddress
    ];

    [ObservableProperty]
    public partial int SelectedMentionRecipientIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedMentionFormatIndex { get; set; }

    private static readonly ConversationReplyStyle[] ConversationStyles =
        [ConversationReplyStyle.OneLine, ConversationReplyStyle.PictureAndTwoLines, ConversationReplyStyle.CompactGroup];

    public List<string> ConversationStyleOptions { get; } =
    [
        Translator.SettingsRendering_ConversationStyle_OneLine,
        Translator.SettingsRendering_ConversationStyle_PictureAndTwoLines,
        Translator.SettingsRendering_ConversationStyle_CompactGroup
    ];

    [ObservableProperty]
    public partial int SelectedConversationStyleIndex { get; set; }

    private static readonly ReplyQuoteStyle[] ReplyStyles = [ReplyQuoteStyle.HeaderBlock, ReplyQuoteStyle.Quoted];

    public List<string> ReplyStyleOptions { get; } =
    [
        Translator.SettingsComposer_ReplyStyle_HeaderBlock,
        Translator.SettingsComposer_ReplyStyle_Quoted
    ];

    [ObservableProperty]
    public partial int SelectedReplyStyleIndex { get; set; }

    public ReadComposePanePageViewModel(IMessenger messenger, IMailDialogService dialogService,
                                    IPreferencesService preferencesService,
                                    ITranslationService translationService,
                                    IEnumerable<ISpellCheckLanguageSource> spellCheckLanguageSources,
                                    IEnumerable<IMailFontSource> fontSources) : base(messenger)
    {
        PreferencesService = preferencesService;
        _dialogService = dialogService;
        AttachmentSaveFolderPath = preferencesService.AttachmentSaveFolderPath;
        SelectedAttachmentSaveModeIndex = string.IsNullOrWhiteSpace(AttachmentSaveFolderPath) ? 0 : 1;

        var rendererFonts = fontSources.FirstOrDefault()?.GetFontFamilies() ?? [];
        AvailableFonts = rendererFonts.Count > 0 ? [.. rendererFonts] : FontService.GetFonts();

        var spellCheckSource = spellCheckLanguageSources.FirstOrDefault();
        var savedSpellCheckCode = preferencesService.ComposerSpellCheckLanguageCode;
        var platformLanguages = spellCheckSource?.GetLanguages() ?? Array.Empty<(string Code, string DisplayName)>();

        // Spell-check languages are not app languages; the menu reuses the app language model for every head's binding,
        // so the enum value of a platform language means nothing and only the code and the name are read.
        AvailableSpellCheckLanguages = platformLanguages.Count > 0
            ? [.. platformLanguages.Select(language => new AppLanguageModel(AppLanguage.None, language.DisplayName, language.Code))]
            : translationService.GetAvailableLanguages();

        var savedCodes = SpellCheckLanguageCodes.Split(savedSpellCheckCode);
        var selectedCodes = spellCheckSource is not null && platformLanguages.Count > 0
            ? savedCodes.Select(spellCheckSource.Resolve).OfType<string>().ToList()
            : [.. savedCodes];
        var selectedCode = selectedCodes.FirstOrDefault();

        _spellCheckLanguageOrder = [.. selectedCodes.Distinct(StringComparer.OrdinalIgnoreCase)];
        SpellCheckLanguageChoices = [.. AvailableSpellCheckLanguages.Select(language => new SpellCheckLanguageChoice(language.Code, language.DisplayName)
        {
            IsSelected = selectedCodes.Contains(language.Code, StringComparer.OrdinalIgnoreCase)
        })];

        foreach (var choice in SpellCheckLanguageChoices)
            choice.PropertyChanged += SpellCheckLanguageChoiceChanged;

        CurrentReaderFont = preferencesService.ReaderFont;
        CurrentReaderFontSize = preferencesService.ReaderFontSize;

        CurrentComposerFont = preferencesService.ComposerFont;
        CurrentComposerFontSize = preferencesService.ComposerFontSize;
        CurrentSpellCheckLanguage = AvailableSpellCheckLanguages.Find(language =>
            string.Equals(language.Code, selectedCode, System.StringComparison.OrdinalIgnoreCase));

        SelectedReaderContentThemeIndex = Math.Max(0, Array.IndexOf(ReaderContentThemes, preferencesService.ReaderContentTheme));
        SelectedReaderDarkModeMethodIndex = Math.Max(0, Array.IndexOf(ReaderDarkModeMethods, preferencesService.ReaderDarkModeMethod));
        SelectedMentionRecipientIndex = Math.Max(0, Array.IndexOf(MentionRecipients, preferencesService.ComposerMentionRecipient));
        SelectedMentionFormatIndex = Math.Max(0, Array.IndexOf(MentionFormats, preferencesService.ComposerMentionFormat));
        SelectedConversationStyleIndex = Math.Max(0, Array.IndexOf(ConversationStyles, preferencesService.ConversationReplyStyle));
        SelectedReplyStyleIndex = Math.Max(0, Array.IndexOf(ReplyStyles, preferencesService.ReplyQuoteStyle));
    }

    partial void OnSelectedConversationStyleIndexChanged(int value)
    {
        if (value < 0 || value >= ConversationStyles.Length) return;

        if (PreferencesService.ConversationReplyStyle != ConversationStyles[value])
            PreferencesService.ConversationReplyStyle = ConversationStyles[value];
    }

    partial void OnSelectedReplyStyleIndexChanged(int value)
    {
        if (value < 0 || value >= ReplyStyles.Length) return;

        if (PreferencesService.ReplyQuoteStyle != ReplyStyles[value])
            PreferencesService.ReplyQuoteStyle = ReplyStyles[value];
    }

    partial void OnSelectedMentionRecipientIndexChanged(int value)
    {
        if (value < 0 || value >= MentionRecipients.Length) return;

        if (PreferencesService.ComposerMentionRecipient != MentionRecipients[value])
            PreferencesService.ComposerMentionRecipient = MentionRecipients[value];
    }

    partial void OnSelectedMentionFormatIndexChanged(int value)
    {
        if (value < 0 || value >= MentionFormats.Length) return;

        if (PreferencesService.ComposerMentionFormat != MentionFormats[value])
            PreferencesService.ComposerMentionFormat = MentionFormats[value];
    }

    partial void OnSelectedReaderContentThemeIndexChanged(int value)
    {
        if (value < 0 || value >= ReaderContentThemes.Length) return;

        if (PreferencesService.ReaderContentTheme != ReaderContentThemes[value])
            PreferencesService.ReaderContentTheme = ReaderContentThemes[value];
    }

    partial void OnSelectedReaderDarkModeMethodIndexChanged(int value)
    {
        if (value < 0 || value >= ReaderDarkModeMethods.Length) return;

        if (PreferencesService.ReaderDarkModeMethod != ReaderDarkModeMethods[value])
            PreferencesService.ReaderDarkModeMethod = ReaderDarkModeMethods[value];
    }

    // Choosing the folder mode without a folder asks for one at once; cancelling goes back to asking every time.
    partial void OnSelectedAttachmentSaveModeIndexChanged(int value)
    {
        if (value == 0)
        {
            AttachmentSaveFolderPath = string.Empty;
            PreferencesService.AttachmentSaveFolderPath = string.Empty;
        }
        else if (value == 1 && string.IsNullOrWhiteSpace(AttachmentSaveFolderPath))
        {
            _ = BrowseAttachmentSaveFolderAsync();
        }
    }

    [RelayCommand]
    private async Task BrowseAttachmentSaveFolderAsync()
    {
        var folder = await _dialogService.PickFolderAsync();

        if (!string.IsNullOrWhiteSpace(folder))
        {
            AttachmentSaveFolderPath = folder;
            PreferencesService.AttachmentSaveFolderPath = folder;
        }
        else if (string.IsNullOrWhiteSpace(AttachmentSaveFolderPath))
        {
            SelectedAttachmentSaveModeIndex = 0;
        }
    }

    [RelayCommand]
    private void OpenReaderActions()
        => Messenger.Send(new BreadcrumbNavigationRequested(Translator.ReaderActions_Title, WinoPage.ReaderActionsPage));

    [RelayCommand]
    private void OpenPrivacySettings()
        => Messenger.Send(new BreadcrumbNavigationRequested(SettingsCatalog.Title(WinoPage.PrivacySecurityPage), WinoPage.PrivacySecurityPage));

    partial void OnCurrentReaderFontChanged(string value)
    {
        if (PreferencesService.ReaderFont != value)
        {
            PreferencesService.ReaderFont = value;
        }
    }

    partial void OnCurrentReaderFontSizeChanged(int value)
    {
        if (PreferencesService.ReaderFontSize != value)
        {
            PreferencesService.ReaderFontSize = value;
        }
    }

    partial void OnCurrentComposerFontChanged(string value)
    {
        if (PreferencesService.ComposerFont != value)
        {
            PreferencesService.ComposerFont = value;
        }
    }

    partial void OnCurrentComposerFontSizeChanged(int value)
    {
        if (PreferencesService.ComposerFontSize != value)
        {
            PreferencesService.ComposerFontSize = value;
        }
    }

    // Heads with a single language picker replace the whole list with the one language.
    partial void OnCurrentSpellCheckLanguageChanged(AppLanguageModel? value)
    {
        if (value != null && PreferencesService.ComposerSpellCheckLanguageCode != value.Code)
        {
            PreferencesService.ComposerSpellCheckLanguageCode = value.Code;
        }
    }

    // The saved order keeps the languages picked earlier first, so the main language stays the same while others are added.
    private void SpellCheckLanguageChoiceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SpellCheckLanguageChoice.IsSelected) || sender is not SpellCheckLanguageChoice choice)
            return;

        // At least one language stays checked: with none the composer would fall back to the system language silently.
        if (!choice.IsSelected && !SpellCheckLanguageChoices.Exists(other => other.IsSelected))
        {
            choice.IsSelected = true;
            return;
        }

        _spellCheckLanguageOrder.RemoveAll(code => string.Equals(code, choice.Code, StringComparison.OrdinalIgnoreCase));
        if (choice.IsSelected)
            _spellCheckLanguageOrder.Add(choice.Code);

        PreferencesService.ComposerSpellCheckLanguageCode = SpellCheckLanguageCodes.Join(_spellCheckLanguageOrder);
        OnPropertyChanged(nameof(SpellCheckLanguagesSummary));
    }
}
