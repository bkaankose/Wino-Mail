using Android.Graphics;
using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Translations;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// The Rendering page (Windows ReadComposePanePage, iOS ReadComposePanePageViewController): reading, smart content,
/// writing, the checks before sending and the related pages, in the Windows order. A phone has no reading pane to lay
/// out and no detached compose window, so the widths and the pane choices do not apply.
/// </summary>
public sealed class ReadComposePanePageFragment : SettingsPageFragment<ReadComposePanePageViewModel>
{
    private sealed record DarkModeMethodOption(int Index, string Title, string? Detail);

    /// <summary>The Android system font families, used when the shared font list is unavailable.</summary>
    private static readonly List<string> SystemFamilies =
        ["sans-serif", "sans-serif-condensed", "sans-serif-light", "sans-serif-medium", "serif", "monospace", "serif-monospace", "casual", "cursive"];

    protected override void BuildPage()
    {
        var vm = VM;
        var p = vm.PreferencesService;
        var fonts = AvailableFonts();
        DarkModeMethodOption[] darkModeMethods =
        [
            new(0, Translator.Mobile_Rendering_AdaptingColors, Translator.PrivacySecurity_Recommended),
            new(1, Translator.Mobile_Rendering_InvertingEverything, null)
        ];

        var readerPreview = Text(Translator.SettingsRendering_FontPreviewText, WinoTextStyle.Body);
        void UpdateReader() => ApplyPreviewFont(readerPreview, vm.CurrentReaderFont, vm.CurrentReaderFontSize);
        Bind.Bind(vm, nameof(vm.CurrentReaderFont), s => s.CurrentReaderFont, _ => UpdateReader());
        Bind.Bind(vm, nameof(vm.CurrentReaderFontSize), s => s.CurrentReaderFontSize, _ => UpdateReader());

        var composerPreview = Text(Translator.SettingsRendering_ComposerFontPreviewText, WinoTextStyle.Body);
        void UpdateComposer() => ApplyPreviewFont(composerPreview, vm.CurrentComposerFont, vm.CurrentComposerFontSize);
        Bind.Bind(vm, nameof(vm.CurrentComposerFont), s => s.CurrentComposerFont, _ => UpdateComposer());
        Bind.Bind(vm, nameof(vm.CurrentComposerFontSize), s => s.CurrentComposerFontSize, _ => UpdateComposer());

        // Default font and compose font are pages: the value is the font and its size.
        var readerFont = Expander(Translator.SettingsRendering_ReaderFont_Title, null, WinoIconGlyph.TextFont, null,
            StackedCard(Translator.Mobile_Rendering_Font, null, WinoIconGlyph.None,
                Bind.PopUp<ReadComposePanePageViewModel, string>(vm, _ => fonts, font => font,
                    nameof(vm.CurrentReaderFont), s => s.CurrentReaderFont, (s, v) => s.CurrentReaderFont = v)),
            StackedCard(Translator.Mobile_Rendering_Size, null, WinoIconGlyph.None,
                Bind.Stepper(vm, nameof(vm.CurrentReaderFontSize), s => s.CurrentReaderFontSize, (s, v) => s.CurrentReaderFontSize = v, 8, 48,
                    suffix: Translator.Mobile_Rendering_Pt, accessibilityLabel: Translator.Mobile_Rendering_Size)),
            StackedCard(Translator.SettingsFontPreview_Title, null, WinoIconGlyph.None, readerPreview));
        readerFont.OpensPage = true;
        void SummarizeReader() => readerFont.HeaderCard.Description = $"{vm.CurrentReaderFont} {vm.CurrentReaderFontSize}";
        Bind.Bind(vm, nameof(vm.CurrentReaderFont), s => s.CurrentReaderFont, _ => SummarizeReader());
        Bind.Bind(vm, nameof(vm.CurrentReaderFontSize), s => s.CurrentReaderFontSize, _ => SummarizeReader());
        SummarizeReader();

        var darkMode = Expander(Translator.Mobile_Rendering_DarkMode, null, WinoIconGlyph.DarkEditor, null,
            Card(Translator.SettingsReaderMessageColors_Title, null, WinoIconGlyph.None,
                Bind.PopUp(vm, vm.ReaderContentThemeOptions, nameof(vm.SelectedReaderContentThemeIndex),
                    s => s.SelectedReaderContentThemeIndex, (s, v) => s.SelectedReaderContentThemeIndex = v)),
            Card(Translator.Mobile_Rendering_DarkenBy, Translator.Mobile_Rendering_DarkenFooter, WinoIconGlyph.None,
                Bind.PopUpDescribed<ReadComposePanePageViewModel, DarkModeMethodOption>(vm, _ => darkModeMethods, option => option.Title, option => option.Detail,
                    nameof(vm.SelectedReaderDarkModeMethodIndex),
                    s => s.SelectedReaderDarkModeMethodIndex >= 0 && s.SelectedReaderDarkModeMethodIndex < darkModeMethods.Length
                        ? darkModeMethods[s.SelectedReaderDarkModeMethodIndex] : null,
                    (s, option) => s.SelectedReaderDarkModeMethodIndex = option.Index)));
        darkMode.OpensPage = true;
        Bind.Bind(vm, nameof(vm.SelectedReaderContentThemeIndex), s => s.SelectedReaderContentThemeIndex, _ => darkMode.HeaderCard.Description = SelectedThemeText(vm));
        darkMode.HeaderCard.Description = SelectedThemeText(vm);

        AddGroup(Translator.SettingsRendering_ReadingHeader,
            readerFont,
            darkMode,
            FoldingExpander(p),
            Card(Translator.Mobile_Rendering_Clickable, null, WinoIconGlyph.Link,
                Bind.Switch(p, nameof(p.RenderPlaintextLinks), s => s.RenderPlaintextLinks, (s, v) => s.RenderPlaintextLinks = v, Translator.Mobile_Rendering_Clickable)));

        AddGroup(Translator.SettingsRendering_SmartContentHeader,
            CardsExpander(p),
            Card(Translator.Mobile_Rendering_Dates, null, WinoIconGlyph.Calendar,
                Bind.Switch(p, nameof(p.IsDateDetectionEnabled), s => s.IsDateDetectionEnabled, (s, v) => s.IsDateDetectionEnabled = v, Translator.Mobile_Rendering_Dates)));

        var composerFont = Expander(Translator.Mobile_Rendering_ComposeFont, null, WinoIconGlyph.TextFont, null,
            StackedCard(Translator.Mobile_Rendering_Font, null, WinoIconGlyph.None,
                Bind.PopUp<ReadComposePanePageViewModel, string>(vm, _ => fonts, font => font,
                    nameof(vm.CurrentComposerFont), s => s.CurrentComposerFont, (s, v) => s.CurrentComposerFont = v)),
            StackedCard(Translator.Mobile_Rendering_Size, null, WinoIconGlyph.None,
                Bind.Stepper(vm, nameof(vm.CurrentComposerFontSize), s => s.CurrentComposerFontSize, (s, v) => s.CurrentComposerFontSize = v, 8, 48,
                    suffix: Translator.Mobile_Rendering_Pt, accessibilityLabel: Translator.Mobile_Rendering_Size)),
            StackedCard(Translator.SettingsFontPreview_Title, null, WinoIconGlyph.None, composerPreview));
        composerFont.OpensPage = true;
        void SummarizeComposer() => composerFont.HeaderCard.Description = $"{vm.CurrentComposerFont} {vm.CurrentComposerFontSize}";
        Bind.Bind(vm, nameof(vm.CurrentComposerFont), s => s.CurrentComposerFont, _ => SummarizeComposer());
        Bind.Bind(vm, nameof(vm.CurrentComposerFontSize), s => s.CurrentComposerFontSize, _ => SummarizeComposer());
        SummarizeComposer();

        var draftChecks = DraftChecksExpander(p);
        AddGroup(Translator.SettingsRendering_WritingHeader,
            composerFont,
            Card(Translator.SettingsComposer_ReplyStyle_Title, null, WinoIconGlyph.TextQuote,
                Bind.PopUp(vm, vm.ReplyStyleOptions, nameof(vm.SelectedReplyStyleIndex),
                    s => s.SelectedReplyStyleIndex, (s, v) => s.SelectedReplyStyleIndex = v)),
            Card(Translator.Mobile_Rendering_KeepFormatting, null, WinoIconGlyph.ClipboardPaste,
                Bind.Switch(p, nameof(p.IsComposerPasteFormattingEnabled), s => s.IsComposerPasteFormattingEnabled, (s, v) => s.IsComposerPasteFormattingEnabled = v,
                    Translator.Mobile_Rendering_KeepFormatting)),
            draftChecks);

        AddGroup(Translator.Mobile_Rendering_Spelling, SpellCheckExpander(vm, p));
        AddGroup(Translator.Mobile_Rendering_Mentions, MentionsExpander(vm, p));

        AddGroup(Translator.SettingsRendering_RelatedHeader,
            NavigationCard(Translator.PrivacySecurity_Title, null, WinoIconGlyph.Shield,
                () => vm.OpenPrivacySettingsCommand.Execute(null)),
            NavigationCard(Translator.ReaderActions_Title, null, WinoIconGlyph.ReOrderDotsVertical,
                () => vm.OpenReaderActionsCommand.Execute(null)));
    }

    private static string SelectedThemeText(ReadComposePanePageViewModel vm)
        => vm.ReaderContentThemeOptions is { } options && vm.SelectedReaderContentThemeIndex >= 0 && vm.SelectedReaderContentThemeIndex < options.Count
            ? options[vm.SelectedReaderContentThemeIndex]
            : string.Empty;

    private WinoSettingsExpander FoldingExpander(IPreferencesService p)
    {
        var folding = Bind.Switch(p, nameof(p.IsReaderFoldingEnabled), s => s.IsReaderFoldingEnabled, (s, v) => s.IsReaderFoldingEnabled = v,
            Translator.SettingsRendering_Folding_Title);
        var conversation = Bind.Switch(p, nameof(p.IsConversationFoldingEnabled), s => s.IsConversationFoldingEnabled, (s, v) => s.IsConversationFoldingEnabled = v,
            Translator.SettingsRendering_ConversationFolding_Title);
        var conversationCard = Card(Translator.Mobile_Rendering_CollapseEach, null, WinoIconGlyph.None, conversation);
        Bind.Enabled(conversationCard, p, nameof(p.IsReaderFoldingEnabled), s => s.IsReaderFoldingEnabled);
        return Expander(Translator.Mobile_Rendering_Collapse, null, WinoIconGlyph.TextQuote, folding, conversationCard);
    }

    private WinoSettingsExpander CardsExpander(IPreferencesService p)
    {
        var cards = Bind.Switch(p, nameof(p.IsActionCardsEnabled), s => s.IsActionCardsEnabled, (s, v) => s.IsActionCardsEnabled = v,
            Translator.SettingsRendering_ActionCards_Title);
        var confirmation = Bind.Switch(p, nameof(p.IsActionCardConfirmationEnabled), s => s.IsActionCardConfirmationEnabled, (s, v) => s.IsActionCardConfirmationEnabled = v,
            Translator.SettingsRendering_ActionCardConfirmation_Title);
        var confirmationCard = Card(Translator.Mobile_Rendering_AskLinks, null, WinoIconGlyph.None, confirmation);
        Bind.Enabled(confirmationCard, p, nameof(p.IsActionCardsEnabled), s => s.IsActionCardsEnabled);
        return Expander(Translator.SettingsRendering_ActionCards_Title, null, WinoIconGlyph.Ticket, cards, confirmationCard);
    }

    private WinoSettingsExpander SpellCheckExpander(ReadComposePanePageViewModel vm, IPreferencesService p)
    {
        var spellCheck = Bind.Switch(p, nameof(p.IsComposerSpellCheckEnabled), s => s.IsComposerSpellCheckEnabled, (s, v) => s.IsComposerSpellCheckEnabled = v,
            Translator.Mobile_Rendering_CheckSpelling);
        var autoCorrect = Card(Translator.SettingsComposerAutoCorrect_Title, null, WinoIconGlyph.None,
            Bind.Switch(p, nameof(p.IsComposerAutoCorrectEnabled), s => s.IsComposerAutoCorrectEnabled, (s, v) => s.IsComposerAutoCorrectEnabled = v,
                Translator.SettingsComposerAutoCorrect_Title));
        var language = StackedCard(Translator.Mobile_Rendering_Language, null, WinoIconGlyph.None,
            Bind.PopUp<ReadComposePanePageViewModel, AppLanguageModel>(vm, s => s.AvailableSpellCheckLanguages, item => item.DisplayName,
                nameof(vm.CurrentSpellCheckLanguage), s => s.CurrentSpellCheckLanguage, (s, v) => s.CurrentSpellCheckLanguage = v));
        Bind.Enabled(autoCorrect, p, nameof(p.IsComposerSpellCheckEnabled), s => s.IsComposerSpellCheckEnabled);
        Bind.Enabled(language, p, nameof(p.IsComposerSpellCheckEnabled), s => s.IsComposerSpellCheckEnabled);
        return Expander(Translator.Mobile_Rendering_CheckSpelling, null, WinoIconGlyph.TextProofingTools, spellCheck,
            autoCorrect, language);
    }

    private WinoSettingsExpander MentionsExpander(ReadComposePanePageViewModel vm, IPreferencesService p)
    {
        var mentions = Bind.Switch(p, nameof(p.IsComposerMentionSuggestionEnabled), s => s.IsComposerMentionSuggestionEnabled, (s, v) => s.IsComposerMentionSuggestionEnabled = v,
            Translator.SettingsComposerMentions_Title);
        var recipient = Card(Translator.SettingsComposerMentions_AddTo, null, WinoIconGlyph.None,
            Bind.PopUp(vm, vm.MentionRecipientOptions, nameof(vm.SelectedMentionRecipientIndex),
                s => s.SelectedMentionRecipientIndex, (s, v) => s.SelectedMentionRecipientIndex = v));
        var format = Card(Translator.Mobile_Rendering_Insert, null, WinoIconGlyph.None,
            Bind.PopUp(vm, vm.MentionFormatOptions, nameof(vm.SelectedMentionFormatIndex),
                s => s.SelectedMentionFormatIndex, (s, v) => s.SelectedMentionFormatIndex = v));
        Bind.Enabled(recipient, p, nameof(p.IsComposerMentionSuggestionEnabled), s => s.IsComposerMentionSuggestionEnabled);
        Bind.Enabled(format, p, nameof(p.IsComposerMentionSuggestionEnabled), s => s.IsComposerMentionSuggestionEnabled);
        return Expander(Translator.Mobile_Rendering_SuggestContacts, null, WinoIconGlyph.PersonTag, mentions,
            recipient, format);
    }

    private WinoSettingsExpander DraftChecksExpander(IPreferencesService p)
    {
        var checks = Bind.Switch(p, nameof(p.IsDraftCheckEnabled), s => s.IsDraftCheckEnabled, (s, v) => s.IsDraftCheckEnabled = v,
            Translator.SettingsRendering_DraftChecks_Title);
        var pictures = DraftCheckCard(p, Translator.Mobile_Rendering_Pictures, nameof(p.IsDraftImageDescriptionCheckEnabled),
            s => s.IsDraftImageDescriptionCheckEnabled, (s, v) => s.IsDraftImageDescriptionCheckEnabled = v);
        var readable = DraftCheckCard(p, Translator.Mobile_Rendering_HardToRead, nameof(p.IsDraftReadableTextCheckEnabled),
            s => s.IsDraftReadableTextCheckEnabled, (s, v) => s.IsDraftReadableTextCheckEnabled = v);
        var size = DraftCheckCard(p, Translator.Mobile_Rendering_TooLarge, nameof(p.IsDraftMessageSizeCheckEnabled),
            s => s.IsDraftMessageSizeCheckEnabled, (s, v) => s.IsDraftMessageSizeCheckEnabled = v);
        var replyAll = DraftCheckCard(p, Translator.SettingsRendering_DraftCheckReplyAll, nameof(p.IsDraftReplyAllCheckEnabled),
            s => s.IsDraftReplyAllCheckEnabled, (s, v) => s.IsDraftReplyAllCheckEnabled = v);
        var draftChecks = Expander(Translator.SettingsRendering_DraftChecks_Title, null, WinoIconGlyph.Send, checks, pictures, readable, size, replyAll);
        draftChecks.OpensPage = true;
        return draftChecks;
    }

    private WinoSettingsCard DraftCheckCard(IPreferencesService p, string title, string property,
        Func<IPreferencesService, bool> read, Action<IPreferencesService, bool> write)
    {
        var card = Card(title, null, WinoIconGlyph.None, Bind.Switch(p, property, read, write, title));
        Bind.Enabled(card, p, nameof(p.IsDraftCheckEnabled), s => s.IsDraftCheckEnabled);
        return card;
    }

    /// <summary>The shared font list; the Android system families when it is unavailable (as iOS falls back to UIFont).</summary>
    private List<string> AvailableFonts()
    {
        try
        {
            var fonts = VM.AvailableFonts;
            if (fonts is { Count: > 0 }) return fonts;
        }
        catch (Exception exception) { ReportError(exception); }
        return SystemFamilies;
    }

    private static void ApplyPreviewFont(TextView label, string? family, int size)
    {
        var points = Math.Clamp(size <= 0 ? 13 : size, 8, 48);
        label.SetTextSize(global::Android.Util.ComplexUnitType.Sp, points);
        label.Typeface = string.IsNullOrWhiteSpace(family) ? Typeface.Default : Typeface.Create(family, TypefaceStyle.Normal);
    }
}
