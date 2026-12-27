using System;
using System.Collections.Generic;
using System.Linq;
using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>Rendering page: reader and composer fonts, dark mode, folding, smart content, writing, reply style and checks before sending (Windows ReadComposePanePage).</summary>
public sealed class ReadComposePanePageViewController(ReadComposePanePageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger, MailEngineHost engineHost)
    : SettingsPageViewController<ReadComposePanePageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;
        var fonts = AvailableFonts();

        var readerPreview = WinoStyle.Label(Translator.SettingsRendering_FontPreviewText, WinoStyle.Body, WinoStyle.PrimaryText, 0);
        void UpdateReader() => readerPreview.Font = PreviewFont(vm.CurrentReaderFont, vm.CurrentReaderFontSize);
        Bind.Bind(vm, nameof(vm.CurrentReaderFont), s => s.CurrentReaderFont, _ => UpdateReader());
        Bind.Bind(vm, nameof(vm.CurrentReaderFontSize), s => s.CurrentReaderFontSize, _ => UpdateReader());

        var composerPreview = WinoStyle.Label(Translator.SettingsRendering_ComposerFontPreviewText, WinoStyle.Body, WinoStyle.PrimaryText, 0);
        void UpdateComposer() => composerPreview.Font = PreviewFont(vm.CurrentComposerFont, vm.CurrentComposerFontSize);
        Bind.Bind(vm, nameof(vm.CurrentComposerFont), s => s.CurrentComposerFont, _ => UpdateComposer());
        Bind.Bind(vm, nameof(vm.CurrentComposerFontSize), s => s.CurrentComposerFontSize, _ => UpdateComposer());

        var foldingSwitch = Bind.Switch(p, nameof(p.IsReaderFoldingEnabled), s => s.IsReaderFoldingEnabled, (s, v) => s.IsReaderFoldingEnabled = v, Translator.SettingsRendering_Folding_Title);
        var conversationFolding = Bind.Enabled(
            Card(Translator.SettingsRendering_ConversationFolding_Title, Translator.SettingsRendering_ConversationFolding_Description, WinoIconGlyph.None,
                Bind.Switch(p, nameof(p.IsConversationFoldingEnabled), s => s.IsConversationFoldingEnabled, (s, v) => s.IsConversationFoldingEnabled = v, Translator.SettingsRendering_ConversationFolding_Title)),
            p, nameof(p.IsReaderFoldingEnabled), s => s.IsReaderFoldingEnabled);

        var replyStyle = Card(Translator.SettingsRendering_ConversationStyle_Title, Translator.SettingsRendering_ConversationStyle_Description, WinoIconGlyph.None,
            Bind.PopUp(vm, vm.ConversationStyleOptions, nameof(vm.SelectedConversationStyleIndex),
                s => s.SelectedConversationStyleIndex, (s, v) => s.SelectedConversationStyleIndex = v, width: 200));
        var replyPreview = new ReplyStylePreviewView(engineHost, p, Dispatcher);
        Bindings.Own(new ActionDisposable(replyPreview.Release));
        var folding = Expander(Translator.SettingsRendering_Folding_Title, Translator.SettingsRendering_Folding_Description, WinoIconGlyph.TextQuote, foldingSwitch,
            conversationFolding, replyStyle, replyPreview);
        // The style and its preview mean nothing until both folding switches are on.
        void UpdateReplyStyle()
        {
            var isHidden = !p.IsReaderFoldingEnabled || !p.IsConversationFoldingEnabled;
            folding.SetRowHidden(replyStyle, isHidden);
            folding.SetRowHidden(replyPreview, isHidden);
        }
        Bind.Bind(p, nameof(p.IsReaderFoldingEnabled), s => s.IsReaderFoldingEnabled, _ => UpdateReplyStyle());
        Bind.Bind(p, nameof(p.IsConversationFoldingEnabled), s => s.IsConversationFoldingEnabled, _ => UpdateReplyStyle());

        var actionCardsSwitch = Bind.Switch(p, nameof(p.IsActionCardsEnabled), s => s.IsActionCardsEnabled, (s, v) => s.IsActionCardsEnabled = v, Translator.SettingsRendering_ActionCards_Title);
        var actionCardConfirmation = Bind.Enabled(
            Card(Translator.SettingsRendering_ActionCardConfirmation_Title, Translator.SettingsRendering_ActionCardConfirmation_Description, WinoIconGlyph.None,
                Bind.Switch(p, nameof(p.IsActionCardConfirmationEnabled), s => s.IsActionCardConfirmationEnabled, (s, v) => s.IsActionCardConfirmationEnabled = v, Translator.SettingsRendering_ActionCardConfirmation_Title)),
            p, nameof(p.IsActionCardsEnabled), s => s.IsActionCardsEnabled);

        var spellCheckSwitch = Bind.Switch(p, nameof(p.IsComposerSpellCheckEnabled), s => s.IsComposerSpellCheckEnabled, (s, v) => s.IsComposerSpellCheckEnabled = v, Translator.SettingsComposerSpellCheck_Title);
        var autoCorrect = Bind.Enabled(
            Card(Translator.SettingsComposerAutoCorrect_Title, Translator.SettingsComposerAutoCorrect_Description, WinoIconGlyph.None,
                Bind.Switch(p, nameof(p.IsComposerAutoCorrectEnabled), s => s.IsComposerAutoCorrectEnabled, (s, v) => s.IsComposerAutoCorrectEnabled = v, Translator.SettingsComposerAutoCorrect_Title)),
            p, nameof(p.IsComposerSpellCheckEnabled), s => s.IsComposerSpellCheckEnabled);
        var spellCheckLanguages = Bind.Enabled(
            Card(Translator.SettingsComposerSpellCheckLanguages_Title, Translator.SettingsComposerSpellCheckLanguages_Description, WinoIconGlyph.None,
                SpellCheckLanguagesPopUp(vm)),
            p, nameof(p.IsComposerSpellCheckEnabled), s => s.IsComposerSpellCheckEnabled);

        var attachmentFolder = Bind.Enabled(
            Card(Translator.SettingsAttachmentSave_Folder_Title, null, WinoIconGlyph.None,
                WinoLayout.HStack(WinoStyle.Space2,
                    Bind.Label(vm, nameof(vm.AttachmentSaveFolderText), s => s.AttachmentSaveFolderText, WinoStyle.Description, WinoStyle.SecondaryText),
                    Bind.Button(Translator.Buttons_Browse, vm.BrowseAttachmentSaveFolderCommand))),
            vm, nameof(vm.IsAttachmentSaveFolderMode), s => s.IsAttachmentSaveFolderMode);

        var mentionsSwitch = Bind.Switch(p, nameof(p.IsComposerMentionSuggestionEnabled), s => s.IsComposerMentionSuggestionEnabled, (s, v) => s.IsComposerMentionSuggestionEnabled = v, Translator.SettingsComposerMentions_Title);
        var mentionRecipient = Bind.Enabled(
            Card(Translator.SettingsComposerMentions_AddTo, Translator.SettingsComposerMentions_AddTo_Description, WinoIconGlyph.None,
                Bind.PopUp(vm, vm.MentionRecipientOptions, nameof(vm.SelectedMentionRecipientIndex),
                    s => s.SelectedMentionRecipientIndex, (s, v) => s.SelectedMentionRecipientIndex = v, width: 180)),
            p, nameof(p.IsComposerMentionSuggestionEnabled), s => s.IsComposerMentionSuggestionEnabled);
        var mentionFormat = Bind.Enabled(
            Card(Translator.SettingsComposerMentions_Format, Translator.SettingsComposerMentions_Format_Description, WinoIconGlyph.None,
                Bind.PopUp(vm, vm.MentionFormatOptions, nameof(vm.SelectedMentionFormatIndex),
                    s => s.SelectedMentionFormatIndex, (s, v) => s.SelectedMentionFormatIndex = v, width: 180)),
            p, nameof(p.IsComposerMentionSuggestionEnabled), s => s.IsComposerMentionSuggestionEnabled);

        var draftChecksSwitch = Bind.Switch(p, nameof(p.IsDraftCheckEnabled), s => s.IsDraftCheckEnabled, (s, v) => s.IsDraftCheckEnabled = v, Translator.SettingsRendering_DraftChecks_Title);
        var draftCheckOptions = Bind.Enabled(WinoLayout.VStack(WinoStyle.Space2,
            Bind.Checkbox(p, Translator.SettingsRendering_DraftCheckImages, nameof(p.IsDraftImageDescriptionCheckEnabled), s => s.IsDraftImageDescriptionCheckEnabled, (s, v) => s.IsDraftImageDescriptionCheckEnabled = v),
            Bind.Checkbox(p, Translator.SettingsRendering_DraftCheckReadableText, nameof(p.IsDraftReadableTextCheckEnabled), s => s.IsDraftReadableTextCheckEnabled, (s, v) => s.IsDraftReadableTextCheckEnabled = v),
            Bind.Checkbox(p, Translator.SettingsRendering_DraftCheckSize, nameof(p.IsDraftMessageSizeCheckEnabled), s => s.IsDraftMessageSizeCheckEnabled, (s, v) => s.IsDraftMessageSizeCheckEnabled = v),
            Bind.Checkbox(p, Translator.SettingsRendering_DraftCheckReplyAll, nameof(p.IsDraftReplyAllCheckEnabled),
                s => s.IsDraftReplyAllCheckEnabled, (s, v) => s.IsDraftReplyAllCheckEnabled = v)),
            p, nameof(p.IsDraftCheckEnabled), s => s.IsDraftCheckEnabled);

        AddGroup(Translator.SettingsRendering_ReadingHeader,
            Expander(Translator.SettingsRendering_ReaderFont_Title, Translator.SettingsRendering_ReaderFont_Description, WinoIconGlyph.TextFont, null,
                Card(Translator.SettingsFontFamily_Title, null, WinoIconGlyph.None,
                    Bind.PopUp<ReadComposePanePageViewModel, string>(vm, _ => fonts, font => font,
                        nameof(vm.CurrentReaderFont), s => s.CurrentReaderFont, (s, v) => s.CurrentReaderFont = v, width: 180)),
                Card(Translator.SettingsFontSize_Title, null, WinoIconGlyph.None,
                    Bind.Stepper(vm, nameof(vm.CurrentReaderFontSize), s => s.CurrentReaderFontSize, (s, v) => s.CurrentReaderFontSize = v, 8, 72,
                        accessibilityLabel: Translator.SettingsFontSize_Title)),
                Card(Translator.SettingsFontPreview_Title, null, WinoIconGlyph.None, readerPreview)),
            Expander(Translator.SettingsReaderDarkMode_Title, Translator.SettingsReaderDarkMode_Description, WinoIconGlyph.DarkEditor, null,
                Card(Translator.SettingsReaderMessageColors_Title, Translator.SettingsReaderMessageColors_Description, WinoIconGlyph.None,
                    Bind.PopUp(vm, vm.ReaderContentThemeOptions, nameof(vm.SelectedReaderContentThemeIndex),
                        s => s.SelectedReaderContentThemeIndex, (s, v) => s.SelectedReaderContentThemeIndex = v, width: 180)),
                Card(Translator.SettingsReaderDarkModeMethod_Title, Translator.SettingsReaderDarkModeMethod_Description, WinoIconGlyph.None,
                    Bind.Segmented(vm, new[] { Translator.SettingsReaderDarkModeMethod_Adaptive, Translator.SettingsReaderDarkModeMethod_Inverted },
                        nameof(vm.SelectedReaderDarkModeMethodIndex), s => s.SelectedReaderDarkModeMethodIndex, (s, v) => s.SelectedReaderDarkModeMethodIndex = v))),
            folding,
            Card(Translator.SettingsRendering_Linkify_Title, Translator.SettingsRendering_Linkify_Description, WinoIconGlyph.Link,
                Bind.Switch(p, nameof(p.RenderPlaintextLinks), s => s.RenderPlaintextLinks, (s, v) => s.RenderPlaintextLinks = v, Translator.SettingsRendering_Linkify_Title)),
            Expander(Translator.SettingsAttachmentSave_Title, Translator.SettingsAttachmentSave_Description, WinoIconGlyph.Save,
                Bind.PopUp(vm, vm.AttachmentSaveModeOptions, nameof(vm.SelectedAttachmentSaveModeIndex),
                    s => s.SelectedAttachmentSaveModeIndex, (s, v) => s.SelectedAttachmentSaveModeIndex = v, width: 180),
                attachmentFolder));

        AddGroup(Translator.SettingsRendering_SmartContentHeader,
            Expander(Translator.SettingsRendering_ActionCards_Title, Translator.SettingsRendering_ActionCards_Description, WinoIconGlyph.Ticket, actionCardsSwitch,
                actionCardConfirmation),
            Card(Translator.SettingsRendering_Dates_Title, Translator.SettingsRendering_Dates_Description, WinoIconGlyph.Calendar,
                Bind.Switch(p, nameof(p.IsDateDetectionEnabled), s => s.IsDateDetectionEnabled, (s, v) => s.IsDateDetectionEnabled = v, Translator.SettingsRendering_Dates_Title)));

        AddGroup(Translator.SettingsRendering_WritingHeader,
            Expander(Translator.SettingsRendering_ComposerFont_Title, Translator.SettingsRendering_ComposerFont_Description, WinoIconGlyph.TextFont, null,
                Card(Translator.SettingsFontFamily_Title, null, WinoIconGlyph.None,
                    Bind.PopUp<ReadComposePanePageViewModel, string>(vm, _ => fonts, font => font,
                        nameof(vm.CurrentComposerFont), s => s.CurrentComposerFont, (s, v) => s.CurrentComposerFont = v, width: 180)),
                Card(Translator.SettingsFontSize_Title, null, WinoIconGlyph.None,
                    Bind.Stepper(vm, nameof(vm.CurrentComposerFontSize), s => s.CurrentComposerFontSize, (s, v) => s.CurrentComposerFontSize = v, 8, 72,
                        accessibilityLabel: Translator.SettingsFontSize_Title)),
                Card(Translator.SettingsFontPreview_Title, null, WinoIconGlyph.None, composerPreview)),
            Card(Translator.SettingsComposer_ReplyStyle_Title, Translator.SettingsComposer_ReplyStyle_Description, WinoIconGlyph.TextQuote,
                Bind.PopUp(vm, vm.ReplyStyleOptions, nameof(vm.SelectedReplyStyleIndex),
                    s => s.SelectedReplyStyleIndex, (s, v) => s.SelectedReplyStyleIndex = v, width: 220)),
            Expander(Translator.SettingsComposerSpellCheck_Title, Translator.SettingsComposerSpellCheck_Description, WinoIconGlyph.TextProofingTools, spellCheckSwitch,
                autoCorrect, spellCheckLanguages),
            Expander(Translator.SettingsComposerMentions_Title, Translator.SettingsComposerMentions_Description, WinoIconGlyph.PersonTag, mentionsSwitch,
                mentionRecipient, mentionFormat),
            Card(Translator.SettingsRendering_PasteFormatting_Title, Translator.SettingsRendering_PasteFormatting_Description, WinoIconGlyph.ClipboardPaste,
                Bind.Switch(p, nameof(p.IsComposerPasteFormattingEnabled), s => s.IsComposerPasteFormattingEnabled, (s, v) => s.IsComposerPasteFormattingEnabled = v, Translator.SettingsRendering_PasteFormatting_Title)),
            Expander(Translator.SettingsRendering_DraftChecks_Title, Translator.SettingsRendering_DraftChecks_Description, WinoIconGlyph.Send, draftChecksSwitch,
                draftCheckOptions));

        AddGroup(Translator.SettingsRendering_RelatedHeader,
            CommandCard(Translator.PrivacySecurity_Title, Translator.SettingsRendering_RelatedPrivacy_Description, WinoIconGlyph.Shield, vm.OpenPrivacySettingsCommand),
            CommandCard(Translator.ReaderActions_Title, Translator.SettingsRendering_RelatedReaderActions_Description, WinoIconGlyph.ReOrderDotsVertical, vm.OpenReaderActionsCommand));
    }

    /// <summary>The shared font list uses Skia; fall back to the native font families when it is unavailable.</summary>
    private List<string> AvailableFonts()
    {
        try
        {
            var fonts = ViewModel.AvailableFonts;
            if (fonts is { Count: > 0 }) return fonts;
        }
        catch (Exception exception) { Logger.CaptureException(exception, nameof(ReadComposePanePageViewController)); }
        return NSFontManager.SharedFontManager.AvailableFontFamilies.OrderBy(name => name).ToList();
    }

    private static NSFont PreviewFont(string? family, int size)
    {
        var pointSize = Math.Clamp(size <= 0 ? 13 : size, 8, 48);
        return (string.IsNullOrWhiteSpace(family) ? null : NSFont.FromFontName(family, pointSize)) ?? NSFont.SystemFontOfSize(pointSize);
    }

    // A pull-down whose items carry check marks: a pop-up button picks only one language.
    private NSPopUpButton SpellCheckLanguagesPopUp(ReadComposePanePageViewModel vm)
    {
        var popup = new NSPopUpButton(new CoreGraphics.CGRect(0, 0, 220, 24), true)
        {
            TranslatesAutoresizingMaskIntoConstraints = false,
            ControlSize = NSControlSize.Small,
            Font = NSFont.SystemFontOfSize(NSFont.SmallSystemFontSize),
            AutoEnablesItems = false
        };
        popup.WidthAnchor.ConstraintGreaterThanOrEqualTo(220).Active = true;
        popup.WidthAnchor.ConstraintLessThanOrEqualTo(320).Active = true;
        WinoAccessibility.Label(popup, Translator.SettingsComposerSpellCheckLanguages_Title);

        var title = new NSMenuItem(string.Empty);
        popup.Menu!.AddItem(title);
        Bind.Bind(vm, nameof(vm.SpellCheckLanguagesSummary), s => s.SpellCheckLanguagesSummary, value => title.Title = value);

        var choices = vm.SpellCheckLanguageChoices;
        foreach (var choice in choices)
        {
            var item = new NSMenuItem(choice.DisplayName);
            popup.Menu.AddItem(item);
            Bind.Bind(choice, nameof(choice.IsSelected), s => s.IsSelected, value => item.State = value ? NSCellStateValue.On : NSCellStateValue.Off);
        }

        Bind.OnActivated(popup, () =>
        {
            var index = (int)popup.IndexOfSelectedItem - 1;
            if (index >= 0 && index < choices.Count)
                choices[index].IsSelected = !choices[index].IsSelected;
        });
        return popup;
    }
}
