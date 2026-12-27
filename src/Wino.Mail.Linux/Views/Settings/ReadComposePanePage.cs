using System.Globalization;
using System.Text;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.Linux.Rendering;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Rendering: reading, smart content, writing and related settings in the Windows order (Windows ReadComposePanePage,
/// macOS <c>ReadComposePanePageViewController</c>). A switch that turns a feature off dims the rows that depend on it.
/// </summary>
internal sealed class ReadComposePanePage(ReadComposePanePageViewModel viewModel, WinoViewServices services, MailEngineHost engineHost, LinuxEngineSystemSettings systemSettings)
    : SettingsPageView<ReadComposePanePageViewModel>(viewModel, services)
{
    private static readonly string[] FallbackFonts =
        ["Arial", "Calibri", "Cantarell", "Courier New", "DejaVu Sans", "Georgia", "Noto Sans", "Noto Serif", "Tahoma", "Times New Roman", "Trebuchet MS", "Verdana"];

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;
        var fonts = AvailableFonts(vm.CurrentReaderFont, vm.CurrentComposerFont);

        var readerPreview = WinoSettingsRows.Caption(null);
        readerPreview.RemoveCssClass("dim-label");
        void UpdateReader() => readerPreview.SetMarkup(PreviewMarkup(Translator.SettingsRendering_FontPreviewText, vm.CurrentReaderFont, vm.CurrentReaderFontSize));
        Settings.Bind(vm, nameof(vm.CurrentReaderFont), static s => s.CurrentReaderFont, _ => UpdateReader());
        Settings.Bind(vm, nameof(vm.CurrentReaderFontSize), static s => s.CurrentReaderFontSize, _ => UpdateReader());

        var composerPreview = WinoSettingsRows.Caption(null);
        composerPreview.RemoveCssClass("dim-label");
        void UpdateComposer() => composerPreview.SetMarkup(PreviewMarkup(Translator.SettingsRendering_ComposerFontPreviewText, vm.CurrentComposerFont, vm.CurrentComposerFontSize));
        Settings.Bind(vm, nameof(vm.CurrentComposerFont), static s => s.CurrentComposerFont, _ => UpdateComposer());
        Settings.Bind(vm, nameof(vm.CurrentComposerFontSize), static s => s.CurrentComposerFontSize, _ => UpdateComposer());

        var replyPreview = new ReplyStylePreview(engineHost, systemSettings, p, Dispatcher);
        Settings.Own(replyPreview);

        AddGroup(Translator.SettingsRendering_ReadingHeader,
            WinoSettingsRows.Expander(Translator.SettingsRendering_ReaderFont_Title, Translator.SettingsRendering_ReaderFont_Description, WinoIconGlyph.TextFont, false,
                Settings.Choice<ReadComposePanePageViewModel, string>(vm, Translator.SettingsFontFamily_Title, null, WinoIconGlyph.None,
                    _ => fonts, static font => font,
                    nameof(vm.CurrentReaderFont), static s => s.CurrentReaderFont, static (s, v) => s.CurrentReaderFont = v),
                Settings.Number(vm, Translator.SettingsFontSize_Title, null, WinoIconGlyph.None,
                    nameof(vm.CurrentReaderFontSize), static s => s.CurrentReaderFontSize, static (s, v) => s.CurrentReaderFontSize = v, 8, 72),
                PreviewRow(readerPreview)),
            WinoSettingsRows.Expander(Translator.SettingsReaderDarkMode_Title, Translator.SettingsReaderDarkMode_Description, WinoIconGlyph.DarkEditor, false,
                Settings.Choice(vm, Translator.SettingsReaderMessageColors_Title, Translator.SettingsReaderMessageColors_Description, WinoIconGlyph.None, [.. vm.ReaderContentThemeOptions],
                    nameof(vm.SelectedReaderContentThemeIndex), static s => s.SelectedReaderContentThemeIndex, static (s, v) => s.SelectedReaderContentThemeIndex = v),
                Settings.Choice(vm, Translator.SettingsReaderDarkModeMethod_Title, Translator.SettingsReaderDarkModeMethod_Description, WinoIconGlyph.None,
                    [Translator.SettingsReaderDarkModeMethod_Adaptive, Translator.SettingsReaderDarkModeMethod_Inverted],
                    nameof(vm.SelectedReaderDarkModeMethodIndex), static s => s.SelectedReaderDarkModeMethodIndex, static (s, v) => s.SelectedReaderDarkModeMethodIndex = v)),
            SwitchExpander(Translator.SettingsRendering_Folding_Title, Translator.SettingsRendering_Folding_Description, WinoIconGlyph.TextQuote,
                p, nameof(p.IsReaderFoldingEnabled), static s => s.IsReaderFoldingEnabled, static (s, v) => s.IsReaderFoldingEnabled = v,
                Settings.Switch(p, Translator.SettingsRendering_ConversationFolding_Title, Translator.SettingsRendering_ConversationFolding_Description, WinoIconGlyph.None,
                    nameof(p.IsConversationFoldingEnabled), static s => s.IsConversationFoldingEnabled, static (s, v) => s.IsConversationFoldingEnabled = v),
                ShownWithBubbles(p, Settings.Choice(vm, Translator.SettingsRendering_ConversationStyle_Title, Translator.SettingsRendering_ConversationStyle_Description, WinoIconGlyph.None,
                    [.. vm.ConversationStyleOptions],
                    nameof(vm.SelectedConversationStyleIndex), static s => s.SelectedConversationStyleIndex, static (s, v) => s.SelectedConversationStyleIndex = v)),
                ShownWithBubbles(p, WinoSettingsRows.Custom(replyPreview.Root, Translator.SettingsRendering_ConversationStyle_Preview))),
            Settings.Switch(p, Translator.SettingsRendering_Linkify_Title, Translator.SettingsRendering_Linkify_Description, WinoIconGlyph.Link,
                nameof(p.RenderPlaintextLinks), static s => s.RenderPlaintextLinks, static (s, v) => s.RenderPlaintextLinks = v),
            WinoSettingsRows.Expander(Translator.SettingsAttachmentSave_Title, Translator.SettingsAttachmentSave_Description, WinoIconGlyph.Attachment, false,
                Settings.Choice(vm, Translator.SettingsAttachmentSave_Title, null, WinoIconGlyph.None, [.. vm.AttachmentSaveModeOptions],
                    nameof(vm.SelectedAttachmentSaveModeIndex), static s => s.SelectedAttachmentSaveModeIndex, static (s, v) => s.SelectedAttachmentSaveModeIndex = v),
                Settings.Enabled(
                    Settings.Subtitle(
                        Settings.Command(Translator.SettingsAttachmentSave_Folder_Title, null, WinoIconGlyph.Folder, vm.BrowseAttachmentSaveFolderCommand),
                        vm, nameof(vm.AttachmentSaveFolderText), static s => s.AttachmentSaveFolderText),
                    vm, nameof(vm.IsAttachmentSaveFolderMode), static s => s.IsAttachmentSaveFolderMode)));

        AddGroup(Translator.SettingsRendering_SmartContentHeader,
            SwitchExpander(Translator.SettingsRendering_ActionCards_Title, Translator.SettingsRendering_ActionCards_Description, WinoIconGlyph.Ticket,
                p, nameof(p.IsActionCardsEnabled), static s => s.IsActionCardsEnabled, static (s, v) => s.IsActionCardsEnabled = v,
                Settings.Switch(p, Translator.SettingsRendering_ActionCardConfirmation_Title, Translator.SettingsRendering_ActionCardConfirmation_Description, WinoIconGlyph.None,
                    nameof(p.IsActionCardConfirmationEnabled), static s => s.IsActionCardConfirmationEnabled, static (s, v) => s.IsActionCardConfirmationEnabled = v)),
            Settings.Switch(p, Translator.SettingsRendering_Dates_Title, Translator.SettingsRendering_Dates_Description, WinoIconGlyph.Calendar,
                nameof(p.IsDateDetectionEnabled), static s => s.IsDateDetectionEnabled, static (s, v) => s.IsDateDetectionEnabled = v));

        AddGroup(Translator.SettingsRendering_WritingHeader,
            WinoSettingsRows.Expander(Translator.SettingsRendering_ComposerFont_Title, Translator.SettingsRendering_ComposerFont_Description, WinoIconGlyph.TextFont, false,
                Settings.Choice<ReadComposePanePageViewModel, string>(vm, Translator.SettingsFontFamily_Title, null, WinoIconGlyph.None,
                    _ => fonts, static font => font,
                    nameof(vm.CurrentComposerFont), static s => s.CurrentComposerFont, static (s, v) => s.CurrentComposerFont = v),
                Settings.Number(vm, Translator.SettingsFontSize_Title, null, WinoIconGlyph.None,
                    nameof(vm.CurrentComposerFontSize), static s => s.CurrentComposerFontSize, static (s, v) => s.CurrentComposerFontSize = v, 8, 72),
                PreviewRow(composerPreview)),
            ReplyStyleRow(vm),
            SwitchExpander(Translator.SettingsComposerSpellCheck_Title, Translator.SettingsComposerSpellCheck_Description, WinoIconGlyph.TextProofingTools,
                p, nameof(p.IsComposerSpellCheckEnabled), static s => s.IsComposerSpellCheckEnabled, static (s, v) => s.IsComposerSpellCheckEnabled = v,
                [Settings.Switch(p, Translator.SettingsComposerAutoCorrect_Title, Translator.SettingsComposerAutoCorrect_Description, WinoIconGlyph.None,
                    nameof(p.IsComposerAutoCorrectEnabled), static s => s.IsComposerAutoCorrectEnabled, static (s, v) => s.IsComposerAutoCorrectEnabled = v),
                SpellCheckLanguagesRow(vm)]),
            SwitchExpander(Translator.SettingsComposerMentions_Title, Translator.SettingsComposerMentions_Description, WinoIconGlyph.PersonTag,
                p, nameof(p.IsComposerMentionSuggestionEnabled), static s => s.IsComposerMentionSuggestionEnabled, static (s, v) => s.IsComposerMentionSuggestionEnabled = v,
                Settings.Choice(vm, Translator.SettingsComposerMentions_AddTo, Translator.SettingsComposerMentions_AddTo_Description, WinoIconGlyph.None, [.. vm.MentionRecipientOptions],
                    nameof(vm.SelectedMentionRecipientIndex), static s => s.SelectedMentionRecipientIndex, static (s, v) => s.SelectedMentionRecipientIndex = v),
                Settings.Choice(vm, Translator.SettingsComposerMentions_Format, Translator.SettingsComposerMentions_Format_Description, WinoIconGlyph.None, [.. vm.MentionFormatOptions],
                    nameof(vm.SelectedMentionFormatIndex), static s => s.SelectedMentionFormatIndex, static (s, v) => s.SelectedMentionFormatIndex = v)),
            Settings.Switch(p, Translator.SettingsRendering_PasteFormatting_Title, Translator.SettingsRendering_PasteFormatting_Description, WinoIconGlyph.ClipboardPaste,
                nameof(p.IsComposerPasteFormattingEnabled), static s => s.IsComposerPasteFormattingEnabled, static (s, v) => s.IsComposerPasteFormattingEnabled = v),
            SwitchExpander(Translator.SettingsRendering_DraftChecks_Title, Translator.SettingsRendering_DraftChecks_Description, WinoIconGlyph.Send,
                p, nameof(p.IsDraftCheckEnabled), static s => s.IsDraftCheckEnabled, static (s, v) => s.IsDraftCheckEnabled = v,
                Settings.Switch(p, Translator.SettingsRendering_DraftCheckImages, null, WinoIconGlyph.None,
                    nameof(p.IsDraftImageDescriptionCheckEnabled), static s => s.IsDraftImageDescriptionCheckEnabled, static (s, v) => s.IsDraftImageDescriptionCheckEnabled = v),
                Settings.Switch(p, Translator.SettingsRendering_DraftCheckReadableText, null, WinoIconGlyph.None,
                    nameof(p.IsDraftReadableTextCheckEnabled), static s => s.IsDraftReadableTextCheckEnabled, static (s, v) => s.IsDraftReadableTextCheckEnabled = v),
                Settings.Switch(p, Translator.SettingsRendering_DraftCheckSize, null, WinoIconGlyph.None,
                    nameof(p.IsDraftMessageSizeCheckEnabled), static s => s.IsDraftMessageSizeCheckEnabled, static (s, v) => s.IsDraftMessageSizeCheckEnabled = v),
                Settings.Switch(p, Translator.SettingsRendering_DraftCheckReplyAll, null, WinoIconGlyph.None,
                    nameof(p.IsDraftReplyAllCheckEnabled), static s => s.IsDraftReplyAllCheckEnabled, static (s, v) => s.IsDraftReplyAllCheckEnabled = v)));

        AddGroup(Translator.SettingsRendering_RelatedHeader,
            Settings.Command(Translator.PrivacySecurity_Title, Translator.SettingsRendering_RelatedPrivacy_Description, WinoIconGlyph.Shield, vm.OpenPrivacySettingsCommand),
            Settings.Command(Translator.ReaderActions_Title, Translator.SettingsRendering_RelatedReaderActions_Description, WinoIconGlyph.ReOrderDotsVertical, vm.OpenReaderActionsCommand));
    }

    /// <summary>An expander whose header switch turns the feature on; the rows inside dim while it is off.</summary>
    private Adw.ExpanderRow SwitchExpander(string title, string description, WinoIconGlyph icon, IPreferencesService preferences,
        string property, Func<IPreferencesService, bool> read, Action<IPreferencesService, bool> write, params Gtk.Widget[] rows)
    {
        Gtk.Widget?[] children = [.. rows.Select(row => Settings.Enabled(row, preferences, property, read))];
        var expander = WinoSettingsRows.Expander(title, description, icon, false, children);
        WinoSettingsRows.Suffix(expander, Settings.SwitchSuffix(preferences, title, property, read, write));
        return expander;
    }

    // The style and its preview mean nothing until both folding switches are on.
    private TWidget ShownWithBubbles<TWidget>(IPreferencesService preferences, TWidget row) where TWidget : Gtk.Widget
    {
        void Update() => row.SetVisible(preferences.IsReaderFoldingEnabled && preferences.IsConversationFoldingEnabled);
        Settings.Bind(preferences, nameof(preferences.IsReaderFoldingEnabled), static s => s.IsReaderFoldingEnabled, _ => Update());
        Settings.Bind(preferences, nameof(preferences.IsConversationFoldingEnabled), static s => s.IsConversationFoldingEnabled, _ => Update());
        return row;
    }

    // A drop-down suffix keeps the whole value readable; a combo row ellipsized it beside the long subtitle.
    private Adw.ActionRow ReplyStyleRow(ReadComposePanePageViewModel vm)
    {
        var row = WinoSettingsRows.Action(Translator.SettingsComposer_ReplyStyle_Title, Translator.SettingsComposer_ReplyStyle_Description, WinoIconGlyph.TextQuote);
        var choice = WinoSettingsRows.Suffix(row, Settings.ChoiceSuffix(vm, Translator.SettingsComposer_ReplyStyle_Title, [.. vm.ReplyStyleOptions],
            nameof(vm.SelectedReplyStyleIndex), static s => s.SelectedReplyStyleIndex, static (s, v) => s.SelectedReplyStyleIndex = v));
        row.SetActivatableWidget(choice);
        return row;
    }

    // A menu button with a check box per language: a combo row picks only one.
    private Adw.ActionRow SpellCheckLanguagesRow(ReadComposePanePageViewModel vm)
    {
        var row = WinoSettingsRows.Action(Translator.SettingsComposerSpellCheckLanguages_Title, Translator.SettingsComposerSpellCheckLanguages_Description);
        var label = Gtk.Label.New(null);
        label.SetEllipsize(Pango.EllipsizeMode.End);
        label.SetMaxWidthChars(28);
        label.SetXalign(0);
        Settings.Bind(vm, nameof(vm.SpellCheckLanguagesSummary), static s => s.SpellCheckLanguagesSummary, value => label.SetText(value));

        var choices = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        foreach (var choice in vm.SpellCheckLanguageChoices)
        {
            var check = Gtk.CheckButton.NewWithLabel(choice.DisplayName);
            Settings.Bind(choice, nameof(choice.IsSelected), static s => s.IsSelected, value =>
            {
                if (check.GetActive() != value) check.SetActive(value);
            });
            Settings.Own(GtkSignals.OnToggled(check, () =>
            {
                choice.IsSelected = check.GetActive();
                if (check.GetActive() != choice.IsSelected) check.SetActive(choice.IsSelected);
            }));
            choices.Append(check);
        }

        var scroller = Gtk.ScrolledWindow.New();
        scroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroller.SetPropagateNaturalHeight(true);
        scroller.SetMaxContentHeight(360);
        scroller.SetChild(choices);
        var popover = Gtk.Popover.New();
        popover.SetChild(scroller);

        var button = Gtk.MenuButton.New();
        button.SetChild(label);
        button.SetValign(Gtk.Align.Center);
        button.SetPopover(popover);
        WinoA11y.Label(button, Translator.SettingsComposerSpellCheckLanguages_Title);
        WinoSettingsRows.Suffix(row, button);
        row.SetActivatableWidget(button);
        return row;
    }

    private static Adw.PreferencesRow PreviewRow(Gtk.Label preview)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        var title = Gtk.Label.New(Translator.SettingsFontPreview_Title);
        title.SetXalign(0);
        title.AddCssClass("dim-label");
        box.Append(title);
        box.Append(preview);
        return WinoSettingsRows.Custom(box, Translator.SettingsFontPreview_Title);
    }

    /// <summary>
    /// The renderer's families (<c>IMailFontSource</c>, through the ViewModel) with common Linux families and the stored
    /// choices added, so a stored font stays listed when the renderer does not see it.
    /// </summary>
    private List<string> AvailableFonts(params string?[] stored)
    {
        List<string> fonts = [.. ViewModel.AvailableFonts];
        foreach (var font in FallbackFonts.Concat(stored))
        {
            if (!string.IsNullOrWhiteSpace(font) && !fonts.Contains(font)) fonts.Add(font);
        }
        fonts.Sort(StringComparer.CurrentCultureIgnoreCase);
        return fonts;
    }

    private static string PreviewMarkup(string sample, string? family, int size)
    {
        var points = Math.Clamp(size <= 0 ? 13 : size, 8, 72);
        var font = string.IsNullOrWhiteSpace(family) ? string.Empty : $" font_family='{Escape(family)}'";
        return string.Create(CultureInfo.InvariantCulture, $"<span{font} size='{points}pt'>{Escape(sample)}</span>");
    }

    private static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            builder.Append(character switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '\'' => "&apos;",
                '"' => "&quot;",
                _ => character.ToString(),
            });
        }
        return builder.ToString();
    }
}
