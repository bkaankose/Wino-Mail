using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Rendering (design/pages.js "rendering"): reading and writing groups with their dependents under the switches, and the
/// fonts, dark mode, checks and spelling languages on detail pages. Reader actions and privacy are related rows.
/// </summary>
public sealed partial class ReadComposePanePageViewController(ReadComposePanePageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<ReadComposePanePageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;

        var defaultFont = SubPageRow(Translator.Mobile_Rendering_DefaultFont, null, () => BuildFontPage(composer: false));
        Bind.Bind(vm, nameof(vm.CurrentReaderFont), s => s.CurrentReaderFont, _ => defaultFont.Value = FontValue(composer: false));
        Bind.Bind(vm, nameof(vm.CurrentReaderFontSize), s => s.CurrentReaderFontSize, _ => defaultFont.Value = FontValue(composer: false));
        defaultFont.Value = FontValue(composer: false);

        var darkMode = SubPageRow(Translator.Mobile_Rendering_DarkMode, null, BuildDarkModePage);
        Bind.Bind(vm, nameof(vm.SelectedReaderContentThemeIndex), s => s.SelectedReaderContentThemeIndex,
            _ => darkMode.Value = SelectedText(vm.ReaderContentThemeOptions, vm.SelectedReaderContentThemeIndex));
        darkMode.Value = SelectedText(vm.ReaderContentThemeOptions, vm.SelectedReaderContentThemeIndex);

        var collapseEach = Bind.SwitchRow(p, Translator.Mobile_Rendering_CollapseEach, nameof(p.IsConversationFoldingEnabled),
            s => s.IsConversationFoldingEnabled, (s, v) => s.IsConversationFoldingEnabled = v);
        var collapse = Bind.SwitchRow(p, Translator.Mobile_Rendering_Collapse, nameof(p.IsReaderFoldingEnabled),
            s => s.IsReaderFoldingEnabled, (s, v) => s.IsReaderFoldingEnabled = v);
        Bind.Visible(collapseEach, p, nameof(p.IsReaderFoldingEnabled), s => s.IsReaderFoldingEnabled);
        AddSection(Translator.Mobile_MailPreferences_Reading, null,
            defaultFont,
            darkMode,
            collapse,
            collapseEach,
            Bind.SwitchRow(p, Translator.Mobile_Rendering_Clickable, nameof(p.RenderPlaintextLinks), s => s.RenderPlaintextLinks, (s, v) => s.RenderPlaintextLinks = v));

        var askLinks = Bind.SwitchRow(p, Translator.Mobile_Rendering_AskLinks, nameof(p.IsActionCardConfirmationEnabled),
            s => s.IsActionCardConfirmationEnabled, (s, v) => s.IsActionCardConfirmationEnabled = v);
        var bookingCards = Bind.SwitchRow(p, Translator.SettingsRendering_ActionCards_Title, nameof(p.IsActionCardsEnabled),
            s => s.IsActionCardsEnabled, (s, v) => s.IsActionCardsEnabled = v);
        Bind.Visible(askLinks, p, nameof(p.IsActionCardsEnabled), s => s.IsActionCardsEnabled);
        AddSection(Translator.Mobile_Rendering_SmartContent, null, bookingCards, askLinks,
            Bind.SwitchRow(p, Translator.Mobile_Rendering_Dates, nameof(p.IsDateDetectionEnabled), s => s.IsDateDetectionEnabled, (s, v) => s.IsDateDetectionEnabled = v));

        var composeFont = SubPageRow(Translator.Mobile_Rendering_ComposeFont, null, () => BuildFontPage(composer: true));
        Bind.Bind(vm, nameof(vm.CurrentComposerFont), s => s.CurrentComposerFont, _ => composeFont.Value = FontValue(composer: true));
        Bind.Bind(vm, nameof(vm.CurrentComposerFontSize), s => s.CurrentComposerFontSize, _ => composeFont.Value = FontValue(composer: true));
        composeFont.Value = FontValue(composer: true);
        var replyStyle = Bind.ChoiceRow(vm, Translator.Mobile_Rendering_ReplyStyle, vm.ReplyStyleOptions, nameof(vm.SelectedReplyStyleIndex),
            s => s.SelectedReplyStyleIndex, (s, v) => s.SelectedReplyStyleIndex = v);
        var checks = SubPageRow(Translator.SettingsRendering_DraftChecks_Title, null, BuildSendChecksPage);
        Bind.Bind(p, nameof(p.IsDraftCheckEnabled), s => s.IsDraftCheckEnabled, _ => checks.Value = ChecksValue());
        Bind.Bind(p, nameof(p.IsDraftImageDescriptionCheckEnabled), s => s.IsDraftImageDescriptionCheckEnabled, _ => checks.Value = ChecksValue());
        Bind.Bind(p, nameof(p.IsDraftReadableTextCheckEnabled), s => s.IsDraftReadableTextCheckEnabled, _ => checks.Value = ChecksValue());
        Bind.Bind(p, nameof(p.IsDraftMessageSizeCheckEnabled), s => s.IsDraftMessageSizeCheckEnabled, _ => checks.Value = ChecksValue());
        Bind.Bind(p, nameof(p.IsDraftReplyAllCheckEnabled), s => s.IsDraftReplyAllCheckEnabled, _ => checks.Value = ChecksValue());
        checks.Value = ChecksValue();
        AddSection(Translator.Mobile_Rendering_Writing, null,
            composeFont,
            replyStyle,
            Bind.SwitchRow(p, Translator.Mobile_Rendering_KeepFormatting, nameof(p.IsComposerPasteFormattingEnabled),
                s => s.IsComposerPasteFormattingEnabled, (s, v) => s.IsComposerPasteFormattingEnabled = v),
            checks);

        var spellLanguage = NavigationRow(Translator.Mobile_Rendering_Language, () => OpenSpellLanguages());
        Bind.Bind(vm, nameof(vm.CurrentSpellCheckLanguage), s => s.CurrentSpellCheckLanguage, language => spellLanguage.Value = language?.DisplayName);
        spellLanguage.Value = vm.CurrentSpellCheckLanguage?.DisplayName;
        var autoCorrect = Bind.SwitchRow(p, Translator.Mobile_Rendering_AutoCorrect, nameof(p.IsComposerAutoCorrectEnabled),
            s => s.IsComposerAutoCorrectEnabled, (s, v) => s.IsComposerAutoCorrectEnabled = v);
        var spellCheck = Bind.SwitchRow(p, Translator.Mobile_Rendering_CheckSpelling, nameof(p.IsComposerSpellCheckEnabled),
            s => s.IsComposerSpellCheckEnabled, (s, v) => s.IsComposerSpellCheckEnabled = v);
        Bind.Visible(autoCorrect, p, nameof(p.IsComposerSpellCheckEnabled), s => s.IsComposerSpellCheckEnabled);
        AddSection(Translator.Mobile_Rendering_Spelling, null, spellCheck, autoCorrect, spellLanguage);

        var mentions = Bind.SwitchRow(p, Translator.Mobile_Rendering_SuggestContacts, nameof(p.IsComposerMentionSuggestionEnabled),
            s => s.IsComposerMentionSuggestionEnabled, (s, v) => s.IsComposerMentionSuggestionEnabled = v);
        var addTo = Bind.ChoiceRow(vm, Translator.Mobile_Rendering_AddContactTo, vm.MentionRecipientOptions, nameof(vm.SelectedMentionRecipientIndex),
            s => s.SelectedMentionRecipientIndex, (s, v) => s.SelectedMentionRecipientIndex = v);
        var insert = Bind.ChoiceRow(vm, Translator.Mobile_Rendering_Insert, vm.MentionFormatOptions, nameof(vm.SelectedMentionFormatIndex),
            s => s.SelectedMentionFormatIndex, (s, v) => s.SelectedMentionFormatIndex = v);
        Bind.Visible(addTo, p, nameof(p.IsComposerMentionSuggestionEnabled), s => s.IsComposerMentionSuggestionEnabled);
        Bind.Visible(insert, p, nameof(p.IsComposerMentionSuggestionEnabled), s => s.IsComposerMentionSuggestionEnabled);
        AddSection(Translator.Mobile_Rendering_Mentions, null, mentions, addTo, insert);

        AddSection(Translator.Mobile_Privacy_Related, null,
            NavigationRow(Translator.Mobile_Rendering_ReaderActions, () => vm.OpenReaderActionsCommand.Execute(null)),
            NavigationRow(Translator.Mobile_Rendering_PrivacySecurity, () => vm.OpenPrivacySettingsCommand.Execute(null)));
    }

    /// <summary>The reader or composer font: a font list page and the size, with a preview.</summary>
    private void BuildFontPage(bool composer)
    {
        var vm = ViewModel;
        var fonts = AvailableFonts();
        var family = composer ? nameof(vm.CurrentComposerFont) : nameof(vm.CurrentReaderFont);
        var size = composer ? nameof(vm.CurrentComposerFontSize) : nameof(vm.CurrentReaderFontSize);
        var preview = WinoStyle.Label(composer ? Translator.SettingsRendering_ComposerFontPreviewText : Translator.SettingsRendering_FontPreviewText,
            WinoStyle.Body, WinoStyle.PrimaryText, 0);
        void UpdatePreview() => preview.Font = composer
            ? PreviewFont(vm.CurrentComposerFont, vm.CurrentComposerFontSize)
            : PreviewFont(vm.CurrentReaderFont, vm.CurrentReaderFontSize);
        Bind.Bind(vm, family, s => composer ? s.CurrentComposerFont : s.CurrentReaderFont, _ => UpdatePreview());
        Bind.Bind(vm, size, s => composer ? s.CurrentComposerFontSize : s.CurrentReaderFontSize, _ => UpdatePreview());
        UpdatePreview();

        var fontRow = NavigationRow(Translator.Mobile_Rendering_Font, () => OpenFontList(composer));
        Bind.Bind(vm, family, s => composer ? s.CurrentComposerFont : s.CurrentReaderFont, value => fontRow.Value = value);
        fontRow.Value = composer ? vm.CurrentComposerFont : vm.CurrentReaderFont;
        AddSection(null, null, fontRow,
            composer
                ? Bind.StepperRow(vm, Translator.Mobile_Rendering_Size, nameof(vm.CurrentComposerFontSize), s => s.CurrentComposerFontSize, (s, v) => s.CurrentComposerFontSize = v, 8, 72, suffix: Translator.Mobile_Rendering_Pt)
                : Bind.StepperRow(vm, Translator.Mobile_Rendering_Size, nameof(vm.CurrentReaderFontSize), s => s.CurrentReaderFontSize, (s, v) => s.CurrentReaderFontSize = v, 8, 72, suffix: Translator.Mobile_Rendering_Pt));
        AddSection(Translator.Mobile_Rendering_Preview, null, new WinoSettingsRow(string.Empty) { Detail = preview });
    }

    /// <summary>The font list: one option per installed family, the checkmark on the current one.</summary>
    private void OpenFontList(bool composer)
    {
        var vm = ViewModel;
        var fonts = AvailableFonts().ToArray();
        var current = composer ? vm.CurrentComposerFont : vm.CurrentReaderFont;
        var options = fonts.Select(font => new WinoSettingsOption(font)).ToArray();
        var selected = Array.IndexOf(fonts, current);
        var list = new WinoSettingsSelectionListViewController(Translator.Mobile_Rendering_Font, options, selected, index =>
        {
            if (composer) vm.CurrentComposerFont = fonts[index];
            else vm.CurrentReaderFont = fonts[index];
        });
        NavigationController?.PushViewController(list, true);
    }

    /// <summary>The spelling languages: one option per language, the checkmark on the current one.</summary>
    private void OpenSpellLanguages()
    {
        var vm = ViewModel;
        var languages = vm.AvailableSpellCheckLanguages.ToArray();
        var options = languages.Select(language => new WinoSettingsOption(language.DisplayName)).ToArray();
        var selected = Array.FindIndex(languages, language => Equals(language, vm.CurrentSpellCheckLanguage));
        var list = new WinoSettingsSelectionListViewController(Translator.Mobile_Rendering_Language, options, selected,
            index => vm.CurrentSpellCheckLanguage = languages[index]);
        NavigationController?.PushViewController(list, true);
    }

    private void BuildDarkModePage()
    {
        var vm = ViewModel;
        var colors = new List<WinoSettingsRow>();
        for (int index = 0; index < vm.ReaderContentThemeOptions.Count; index++)
        {
            int captured = index;
            var row = OptionRow(vm.ReaderContentThemeOptions[index], null, index == vm.SelectedReaderContentThemeIndex,
                () => vm.SelectedReaderContentThemeIndex = captured);
            Bind.Bind(vm, nameof(vm.SelectedReaderContentThemeIndex), s => s.SelectedReaderContentThemeIndex, selected => row.IsChecked = selected == captured);
            colors.Add(row);
        }
        AddSection(Translator.Mobile_Rendering_MessageColors, null, colors.ToArray());

        var methods = new WinoSettingsRow[2];
        var labels = new[] { Translator.Mobile_Rendering_AdaptingColors, Translator.Mobile_Rendering_InvertingEverything };
        for (int index = 0; index < labels.Length; index++)
        {
            int captured = index;
            methods[index] = OptionRow(labels[index], null, index == vm.SelectedReaderDarkModeMethodIndex, () => vm.SelectedReaderDarkModeMethodIndex = captured);
            Bind.Bind(vm, nameof(vm.SelectedReaderDarkModeMethodIndex), s => s.SelectedReaderDarkModeMethodIndex, selected => methods[captured].IsChecked = selected == captured);
        }
        AddSection(Translator.Mobile_Rendering_DarkenBy, Translator.Mobile_Rendering_DarkenFooter, methods);
    }

    private void BuildSendChecksPage()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;

        AddSection(null, null, Bind.SwitchRow(p, Translator.SettingsRendering_DraftChecks_Title, nameof(p.IsDraftCheckEnabled),
            s => s.IsDraftCheckEnabled, (s, v) => s.IsDraftCheckEnabled = v, emphasized: true));

        var checks = AddSection(Translator.Mobile_Rendering_CheckFor, null,
            Bind.SwitchRow(p, Translator.Mobile_Rendering_Pictures, nameof(p.IsDraftImageDescriptionCheckEnabled),
                s => s.IsDraftImageDescriptionCheckEnabled, (s, v) => s.IsDraftImageDescriptionCheckEnabled = v),
            Bind.SwitchRow(p, Translator.Mobile_Rendering_HardToRead, nameof(p.IsDraftReadableTextCheckEnabled),
                s => s.IsDraftReadableTextCheckEnabled, (s, v) => s.IsDraftReadableTextCheckEnabled = v),
            Bind.SwitchRow(p, Translator.Mobile_Rendering_TooLarge, nameof(p.IsDraftMessageSizeCheckEnabled),
                s => s.IsDraftMessageSizeCheckEnabled, (s, v) => s.IsDraftMessageSizeCheckEnabled = v),
            Bind.SwitchRow(p, Translator.SettingsRendering_DraftCheckReplyAll, nameof(p.IsDraftReplyAllCheckEnabled),
                s => s.IsDraftReplyAllCheckEnabled, (s, v) => s.IsDraftReplyAllCheckEnabled = v));
        Bind.Visible(checks, p, nameof(p.IsDraftCheckEnabled), s => s.IsDraftCheckEnabled);
    }

    /// <summary>"3 checks": the number of checks that are on, shown on the Check before sending row.</summary>
    private string ChecksValue()
    {
        var p = ViewModel.PreferencesService;
        if (!p.IsDraftCheckEnabled) return Translator.Mobile_Settings_Value_Off;
        var count = new[] { p.IsDraftImageDescriptionCheckEnabled, p.IsDraftReadableTextCheckEnabled, p.IsDraftMessageSizeCheckEnabled, p.IsDraftReplyAllCheckEnabled }.Count(on => on);
        return string.Format(Translator.Mobile_Rendering_ChecksCount, count);
    }

    private string FontValue(bool composer)
    {
        var vm = ViewModel;
        return composer
            ? $"{vm.CurrentComposerFont} {vm.CurrentComposerFontSize}"
            : $"{vm.CurrentReaderFont} {vm.CurrentReaderFontSize}";
    }

    private static string SelectedText(IReadOnlyList<string> options, int index)
        => index >= 0 && index < options.Count ? options[index] : string.Empty;

    /// <summary>The shared font list uses Skia; fall back to the native font families when it is unavailable.</summary>
    private List<string> AvailableFonts()
    {
        try
        {
            var fonts = ViewModel.AvailableFonts;
            if (fonts is { Count: > 0 }) return fonts;
        }
        catch (Exception exception) { Logger.CaptureException(exception, nameof(ReadComposePanePageViewController)); }
        return UIFont.FamilyNames.OrderBy(name => name).ToList();
    }

    private static UIFont PreviewFont(string? family, int size)
    {
        var pointSize = (nfloat)Math.Clamp(size <= 0 ? 13 : size, 8, 48);
        if (string.IsNullOrWhiteSpace(family)) return UIFont.SystemFontOfSize(pointSize);

        // The list holds family names; a family descriptor resolves them, a font name is the fallback.
        if (UIFont.FamilyNames.Contains(family))
            return UIFont.FromDescriptor(new UIFontDescriptor(new UIFontAttributes { Family = family }), pointSize);
        return UIFont.FromName(family, pointSize) ?? UIFont.SystemFontOfSize(pointSize);
    }
}
