using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.WinUI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Settings;
using Wino.Editor;
using Wino.Mail.WinUI;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.Rendering;
using WinRT;

namespace Wino.Mail.WinUI.Controls;

public sealed partial class EditorTabbedCommandBarControl : UserControl, IEditorCommandControl
{
    [GeneratedDependencyProperty]
    public partial IEditorCommandTarget? CommandTarget { get; set; }

    [GeneratedDependencyProperty]
    public partial object? PaneCustomContent { get; set; }

    [GeneratedDependencyProperty]
    public partial object? InsertCustomContent { get; set; }

    [GeneratedDependencyProperty]
    public partial object? OptionsCustomContent { get; set; }

    [GeneratedDependencyProperty]
    public partial EditorColorOption? SelectedTextColorOption { get; set; }

    [GeneratedDependencyProperty]
    public partial EditorColorOption? SelectedHighlightColorOption { get; set; }

    private const string LineSpacingGroupName = "ComposerLineSpacing";

    private bool _isApplyingState;
    private IEditorCommandTarget? _subscribedTarget;
    private static readonly SolidColorBrush TransparentBrush = new(EditorColorOption.ParseColorValue(null));
    private EditorColorOption[] _textColorOptions = [];
    private EditorColorOption[] _highlightColorOptions = [];
    private readonly List<ICommandBarElement> _injectedInsertCommands = [];
    private readonly List<ICommandBarElement> _injectedOptionsCommands = [];
    private List<string> _selectedSpellCheckLanguageCodes = [];
    private bool _areSpellCheckLanguagesConfigured;
    private readonly List<object> _unloadedTabs = [];
    private object? _unloadedSelectedTab;
    private bool _isEditorDialogOpen;

    public event EventHandler<SpellCheckEnabledChangedEventArgs>? SpellCheckEnabledChanged;
    public event EventHandler<SpellCheckLanguageChangedEventArgs>? SpellCheckLanguageChanged;

    public Brush SelectedTextColorBrush => SelectedTextColorOption?.Brush ?? TransparentBrush;
    public Brush SelectedHighlightColorBrush => SelectedHighlightColorOption?.Brush ?? TransparentBrush;
    public string SelectedTextColorName => SelectedTextColorOption?.Name ?? string.Empty;
    public string SelectedHighlightColorName => SelectedHighlightColorOption?.Name ?? string.Empty;

    // Shortcuts are part of the tooltip so the toolbar teaches them instead of hiding them.
    public string BoldTooltip => $"{Translator.Composer_Bold} (Ctrl+B)";
    public string ItalicTooltip => $"{Translator.Composer_Italic} (Ctrl+I)";
    public string UnderlineTooltip => $"{Translator.Composer_Underline} (Ctrl+U)";
    public string LinkTooltip => $"{Translator.Composer_InsertLink} (Ctrl+K)";
    public string TextDirectionLeftToRightTooltip => $"{Translator.Composer_TextDirectionLeftToRight} (Ctrl+Left Shift)";
    public string TextDirectionRightToLeftTooltip => $"{Translator.Composer_TextDirectionRightToLeft} (Ctrl+Right Shift)";

    public EditorTabbedCommandBarControl()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public void AttachCommandTarget(IEditorCommandTarget? target)
    {
        if (_subscribedTarget == target)
        {
            return;
        }

        if (_subscribedTarget != null)
        {
            _subscribedTarget.StateChanged -= CommandTarget_StateChanged;
            _subscribedTarget.ShortcutRequested -= CommandTarget_ShortcutRequested;
        }

        _subscribedTarget = target;

        if (_subscribedTarget != null)
        {
            _subscribedTarget.StateChanged += CommandTarget_StateChanged;
            _subscribedTarget.ShortcutRequested += CommandTarget_ShortcutRequested;
            ApplyCapabilities(_subscribedTarget.Capabilities);
            ApplyState(_subscribedTarget.CurrentState);
        }
    }

    public void DetachCommandTarget()
    {
        if (_subscribedTarget == null)
        {
            return;
        }

        _subscribedTarget.StateChanged -= CommandTarget_StateChanged;
        _subscribedTarget.ShortcutRequested -= CommandTarget_ShortcutRequested;
        _subscribedTarget = null;
    }

    partial void OnCommandTargetChanged(IEditorCommandTarget? newValue)
    {
        AttachCommandTarget(newValue);
    }

    partial void OnInsertCustomContentChanged(object? newValue)
        => ApplyInjectedCommands(InsertTabItem, _injectedInsertCommands, newValue);

    partial void OnOptionsCustomContentChanged(object? newValue)
    {
        ApplyInjectedCommands(OptionsTabItem, _injectedOptionsCommands, newValue);

        // Nothing injected means nothing to separate from.
        OptionsInjectedCommandsSeparator.Visibility = _injectedOptionsCommands.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>
    /// The composer owns these commands, but they have to sit directly in the command bar. A command bar only
    /// lays out labels and builds its overflow menu for its own children, so anything nested in a container
    /// would show up with the wrong label position and never collapse when the window gets narrow.
    /// </summary>
    [DynamicWindowsRuntimeCast(typeof(Panel))]
    [DynamicWindowsRuntimeCast(typeof(UIElement))]
    private static void ApplyInjectedCommands(CommandBar tabItem, List<ICommandBarElement> injectedCommands, object? content)
    {
        foreach (var injectedCommand in injectedCommands)
        {
            tabItem.PrimaryCommands.Remove(injectedCommand);
        }

        injectedCommands.Clear();

        if (content is not Panel panel)
        {
            return;
        }

        var commands = panel.Children.OfType<ICommandBarElement>().ToList();

        foreach (var command in commands)
        {
            panel.Children.Remove((UIElement)command);
            tabItem.PrimaryCommands.Insert(injectedCommands.Count, command);
            injectedCommands.Add(command);
        }
    }

    partial void OnSelectedTextColorOptionChanged(EditorColorOption? newValue) => Bindings.Update();

    partial void OnSelectedHighlightColorOptionChanged(EditorColorOption? newValue) => Bindings.Update();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RestoreTabs();
        AttachCommandTarget(CommandTarget);
        EnsureSpellCheckLanguages();
        RemoveContentHostTabStop();
    }

    // The toolkit's template hosts the selected tab's commands in a ContentControl that stays a tab stop. It has no
    // automation peer, so screen readers stop on it in silence between the tab row and the first command.
    private void RemoveContentHostTabStop()
    {
        if (TabbedBar.FindDescendants<ContentControl>().FirstOrDefault(host => host.Name == "PART_TabbedCommandBarContent") is { } contentHost)
            contentHost.IsTabStop = false;
    }

    // A host may configure the languages itself. Every other host gets the saved composer choice,
    // so the split button menu is never left unconfigured.
    private void EnsureSpellCheckLanguages()
    {
        if (_areSpellCheckLanguagesConfigured)
        {
            return;
        }

        if (GetPreferencesService() is { } preferencesService)
        {
            ConfigureSpellCheckLanguages(preferencesService.ComposerSpellCheckLanguageCode);
        }
    }

    private static IPreferencesService? GetPreferencesService()
        => WinoApplication.Current?.Services?.GetService<IPreferencesService>();

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // Moving the page into a pop-out window raises Loaded for the new tree before the Unloaded of the old one
        // arrives. Detaching then would leave the bar in the live tree without the editor's state.
        if (IsLoaded)
        {
            return;
        }

        DetachCommandTarget();
        ReleaseTabs();
    }

    // The toolkit's TabbedCommandBar is never collected once it was loaded with tabs in it. The tabs' commands hold this
    // control through their handlers, and with it the whole composer page, so the tabs leave the bar while it is unloaded.
    private void ReleaseTabs()
    {
        if (TabbedBar.MenuItems.Count == 0)
        {
            return;
        }

        _unloadedSelectedTab = TabbedBar.SelectedItem;
        _unloadedTabs.AddRange(TabbedBar.MenuItems);
        TabbedBar.MenuItems.Clear();
    }

    private void RestoreTabs()
    {
        if (_unloadedTabs.Count == 0)
        {
            return;
        }

        foreach (var tab in _unloadedTabs)
        {
            TabbedBar.MenuItems.Add(tab);
        }

        TabbedBar.SelectedItem = _unloadedSelectedTab ?? _unloadedTabs[0];
        _unloadedTabs.Clear();
        _unloadedSelectedTab = null;
    }

    private void CommandTarget_StateChanged(object? sender, EditorState e)
    {
        ApplyState(e);
    }

    private void CommandTarget_ShortcutRequested(object? sender, EditorShortcutKind shortcut)
    {
        if (shortcut == EditorShortcutKind.OpenLinkDialog)
        {
            _ = ShowLinkDialogAsync();
        }
    }

    private void ApplyCapabilities(EditorCommandCapabilities capabilities)
    {
        var wasApplyingState = _isApplyingState;
        _isApplyingState = true;

        try
        {
            var fontSizes = capabilities.FontSizes.ToArray();
            var paragraphStyles = capabilities.ParagraphStyles.ToArray();

            ApplyFontItems(capabilities.Fonts);

            // Each list is new, so every assignment is a change. The concrete array types let Native AOT project them.
            FontSizeComboBox.ItemsSource = fontSizes;
            ParagraphStyleComboBox.ItemsSource = paragraphStyles;
            _textColorOptions = capabilities.TextColors.Select(color => new EditorColorOption(color.Name, color.Value)).ToArray();
            _highlightColorOptions = capabilities.HighlightColors.Select(color => new EditorColorOption(color.Name, color.Value)).ToArray();
            TextColorGridView.ItemsSource = _textColorOptions;
            HighlightColorGridView.ItemsSource = _highlightColorOptions;

            BuildLineSpacingMenu(capabilities.LineHeights);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error applying capabilities: {ex}");
        }
        finally
        {
            _isApplyingState = wasApplyingState;
        }
    }

    private void BuildLineSpacingMenu(IReadOnlyList<string> lineHeights)
    {
        if (LineSpacingMenuFlyout.Items.Count == lineHeights.Count)
        {
            return;
        }

        LineSpacingMenuFlyout.Items.Clear();

        foreach (var lineHeight in lineHeights)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = GetLineSpacingName(lineHeight),
                GroupName = LineSpacingGroupName,
                Tag = lineHeight
            };

            item.Click += LineSpacingMenuItem_Click;
            LineSpacingMenuFlyout.Items.Add(item);
        }
    }

    private EditorTextAlignment GetAlignment(AppBarToggleButton button)
    {
        if (button == AlignCenterButton) return EditorTextAlignment.Center;
        if (button == AlignRightButton) return EditorTextAlignment.Right;
        if (button == AlignJustifyButton) return EditorTextAlignment.Justify;

        return EditorTextAlignment.Left;
    }

    /// <summary>
    /// The editor reports the raw CSS line-height, which is not something to show to a person as is.
    /// </summary>
    private static string GetLineSpacingName(string lineHeight)
        => string.IsNullOrWhiteSpace(lineHeight) || string.Equals(lineHeight, "normal", StringComparison.OrdinalIgnoreCase)
            ? Translator.Composer_LineSpacingDefault
            : lineHeight;

    private void ApplyState(EditorState state)
    {
        _isApplyingState = true;

        try
        {
            ApplyStateCore(state);
        }
        catch (Exception ex)
        {
            // A failure here must not leave _isApplyingState stuck, which would silently swallow every command.
            Debug.WriteLine($"Error applying editor state: {ex}");
        }
        finally
        {
            _isApplyingState = false;
        }
    }

    private void ApplyStateCore(EditorState state)
    {
        BoldButton.IsChecked = state.IsBold;
        ItalicButton.IsChecked = state.IsItalic;
        UnderlineButton.IsChecked = state.IsUnderline;
        StrikeButton.IsChecked = state.IsStrikethrough;
        FormatPainterButton.IsChecked = state.IsFormatPainterArmed;
        HtmlSourceButton.IsChecked = state.IsSourceVisible;
        BulletListButton.IsChecked = state.IsUnorderedList;
        OrderedListButton.IsChecked = state.IsOrderedList;
        IndentButton.IsEnabled = state.CanIndent;
        OutdentButton.IsEnabled = state.CanOutdent;

        // Contextual commands stay in place and grey out. Hiding them would make the row jump under the pointer.
        RemoveLinkButton.IsEnabled = !string.IsNullOrWhiteSpace(state.LinkUrl) ||
            (state.IsImageSelected && !string.IsNullOrWhiteSpace(state.ImageLinkUrl));
        ImagePropertiesButton.IsEnabled = state.IsImageSelected;

        SpellCheckButton.IsChecked = state.IsSpellCheckEnabled;

        ApplyAlignmentState(state.Alignment);
        ApplyTextDirectionState(state.TextDirection);
        ApplyLineSpacingState(state.LineHeight);

        FontFamilyComboBox.SelectedItem = MatchFontItem(state.FontFamily);
        FontSizeComboBox.SelectedItem = MatchValueItem<int>(FontSizeComboBox.ItemsSource, state.FontSize);
        ParagraphStyleComboBox.SelectedItem = MatchParagraphItem(state.ParagraphStyle);
        SelectedTextColorOption = ResolveColorOption(_textColorOptions, state.TextColor);
        SelectedHighlightColorOption = ResolveColorOption(_highlightColorOptions, state.HighlightColor);
        TextColorGridView.SelectedItem = SelectedTextColorOption;
        HighlightColorGridView.SelectedItem = SelectedHighlightColorOption;
    }

    private void ApplyAlignmentState(EditorTextAlignment alignment)
    {
        AlignLeftButton.IsChecked = alignment == EditorTextAlignment.Left;
        AlignCenterButton.IsChecked = alignment == EditorTextAlignment.Center;
        AlignRightButton.IsChecked = alignment == EditorTextAlignment.Right;
        AlignJustifyButton.IsChecked = alignment == EditorTextAlignment.Justify;
    }

    private void ApplyTextDirectionState(EditorTextDirection direction)
    {
        TextDirectionLeftToRightButton.IsChecked = direction == EditorTextDirection.LeftToRight;
        TextDirectionRightToLeftButton.IsChecked = direction == EditorTextDirection.RightToLeft;
    }

    private void ApplyLineSpacingState(string? lineHeight)
    {
        foreach (var item in LineSpacingMenuFlyout.Items.OfType<RadioMenuFlyoutItem>())
        {
            item.IsChecked = item.Tag is string itemValue && string.Equals(itemValue, lineHeight, StringComparison.OrdinalIgnoreCase);
        }
    }

    // Capabilities carry font names as strings. Each name becomes a ComboBoxItem previewed in its own typeface;
    // a template typed for a font option class cannot cast those strings and rendered blank rows in Native AOT.
    private void ApplyFontItems(IEnumerable<string> fontNames)
    {
        FontFamilyComboBox.Items.Clear();

        foreach (var fontName in fontNames)
        {
            var item = new ComboBoxItem
            {
                Content = fontName,
                Tag = fontName
            };

            AutomationProperties.SetName(item, fontName);

            try
            {
                item.FontFamily = new FontFamily(fontName);
            }
            catch (Exception ex)
            {
                // The name stays readable in the default typeface when a preview font cannot be applied.
                Debug.WriteLine($"Error applying preview font '{fontName}': {ex}");
            }

            FontFamilyComboBox.Items.Add(item);
        }
    }

    private object? MatchFontItem(string? value)
    {
        return FontFamilyComboBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => item.Tag is string name && string.Equals(name, value, StringComparison.OrdinalIgnoreCase));
    }

    private static object? MatchValueItem<T>(object? itemsSource, T? value) where T : struct
    {
        if (!value.HasValue || itemsSource is not IEnumerable<T> values)
        {
            return null;
        }

        foreach (var item in values)
        {
            if (EqualityComparer<T>.Default.Equals(item, value.Value))
            {
                return item;
            }
        }

        return null;
    }

    private object? MatchParagraphItem(string? tag)
    {
        if (ParagraphStyleComboBox.ItemsSource is not IEnumerable<EditorParagraphStyleOption> styles)
        {
            return null;
        }

        return styles.FirstOrDefault(item => string.Equals(item.Tag, tag, StringComparison.OrdinalIgnoreCase));
    }

    private static EditorColorOption? MatchColorItem(IEnumerable<EditorColorOption> colors, string? value)
    {
        var normalizedValue = value ?? string.Empty;
        var matchedByValue = colors.FirstOrDefault(item => string.Equals(item.Value, normalizedValue, StringComparison.OrdinalIgnoreCase));
        if (matchedByValue != null)
        {
            return matchedByValue;
        }

        var targetColor = EditorColorOption.ParseColorValue(value);
        return colors.FirstOrDefault(item => item.Brush.Color.Equals(targetColor));
    }

    private static EditorColorOption? ResolveColorOption(IEnumerable<EditorColorOption> colors, string? value)
    {
        var colorOptions = colors.ToList();
        var matchedColor = MatchColorItem(colors, value);
        if (matchedColor != null)
        {
            return matchedColor;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            return colorOptions.FirstOrDefault(item => string.IsNullOrWhiteSpace(item.Value));
        }

        var targetColor = EditorColorOption.ParseColorValue(value);
        var selectableColors = colorOptions
            .Where(item => !string.IsNullOrWhiteSpace(item.Value))
            .ToList();

        if (selectableColors.Count == 0)
        {
            return colorOptions.FirstOrDefault();
        }

        return selectableColors
            .OrderBy(item => GetColorDistance(item.Brush.Color, targetColor))
            .First();
    }

    private static int GetColorDistance(Color left, Color right)
    {
        var redDiff = left.R - right.R;
        var greenDiff = left.G - right.G;
        var blueDiff = left.B - right.B;
        return (redDiff * redDiff) + (greenDiff * greenDiff) + (blueDiff * blueDiff);
    }

    private async Task ExecuteAsync(EditorCommand command)
    {
        if (_isApplyingState || CommandTarget is not { } target)
        {
            return;
        }

        try
        {
            await target.ExecuteCommandAsync(command);
        }
        catch (ObjectDisposedException)
        {
            // The composer closed the editor while the command was pending.
        }
        catch (Exception exception)
        {
            // Toolbar handlers are async void, so a command the editor could not run must not escape.
            Serilog.Log.Error(exception, "Editor command {Command} failed.", command.Kind);
        }
    }

    private async void BoldButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.ToggleBold());
    private async void ItalicButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.ToggleItalic());
    private async void UnderlineButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.ToggleUnderline());
    private async void StrikeButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.ToggleStrikethrough());
    private async void FormatPainterButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.ToggleFormatPainter());
    private async void HtmlSourceButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.ToggleSource());
    private async void ClearFormattingButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.ClearFormatting());
    private async void BulletListButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.ToggleUnorderedList());
    private async void OrderedListButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.ToggleOrderedList());
    private async void IndentButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.Indent());
    private async void OutdentButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.Outdent());
    private async void ImageButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.InsertImage());
    private async void ImagePropertiesButton_Click(object sender, RoutedEventArgs e) => await ShowImagePropertiesDialogAsync();
    private async void EmojiButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.InsertEmoji());
    private async void RemoveLinkButton_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(EditorCommand.RemoveLink());

    [DynamicWindowsRuntimeCast(typeof(AppBarToggleButton))]
    private async void AlignmentButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isApplyingState || sender is not AppBarToggleButton button)
        {
            return;
        }

        // Alignment is a choice, not a switch: clicking the checked button must not turn alignment off.
        button.IsChecked = true;

        await ExecuteAsync(EditorCommand.SetAlignment(GetAlignment(button)));
    }

    [DynamicWindowsRuntimeCast(typeof(AppBarToggleButton))]
    private async void TextDirectionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isApplyingState || sender is not AppBarToggleButton button)
        {
            return;
        }

        button.IsChecked = true;

        var direction = button == TextDirectionRightToLeftButton ? EditorTextDirection.RightToLeft : EditorTextDirection.LeftToRight;
        await ExecuteAsync(EditorCommand.SetTextDirection(direction));
    }

    private async void LineSpacingMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_isApplyingState || sender is not RadioMenuFlyoutItem { Tag: string lineHeight } || string.IsNullOrWhiteSpace(lineHeight))
        {
            return;
        }

        await ExecuteAsync(EditorCommand.SetLineHeight(lineHeight));
    }

    private async void FontFamilyComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingState || FontFamilyComboBox.SelectedItem is not ComboBoxItem { Tag: string fontFamily })
        {
            return;
        }

        await ExecuteAsync(EditorCommand.SetFontFamily(fontFamily));
    }

    private async void FontSizeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingState || e.AddedItems.FirstOrDefault() is not int fontSize)
        {
            return;
        }

        await ExecuteAsync(EditorCommand.SetFontSize(fontSize));
    }

    private async void ParagraphStyleComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingState || ParagraphStyleComboBox.SelectedItem is not EditorParagraphStyleOption paragraphStyle)
        {
            return;
        }

        await ExecuteAsync(EditorCommand.SetParagraphStyle(paragraphStyle.Tag));
    }

    private async void TextColorGridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (_isApplyingState || e.ClickedItem is not EditorColorOption color)
        {
            return;
        }

        SelectedTextColorOption = color;
        TextColorGridView.SelectedItem = color;
        TextColorFlyout.Hide();

        await ExecuteAsync(EditorCommand.SetTextColor(color.Value));
    }

    /// <summary>
    /// Fills the language menu with the spell-check languages installed in Windows and checks the ones the saved
    /// choice stands for. Nothing is checked when Windows has no checker for them; the editor then uses the system language.
    /// </summary>
    public void ConfigureSpellCheckLanguages(string savedLanguageCodes)
    {
        var languages = EngineSpellCheckLanguages.GetInstalled(WinoApplication.Current.Services.GetRequiredService<MailEngineHost>());

        _selectedSpellCheckLanguageCodes = [.. EngineSpellCheckLanguages.ResolveAll(savedLanguageCodes, languages.Select(language => language.Code).ToArray())];
        _areSpellCheckLanguagesConfigured = true;
        SpellCheckLanguageFlyout.Items.Clear();

        foreach (var language in languages)
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = language.DisplayName,
                Tag = language.Code,
                IsChecked = _selectedSpellCheckLanguageCodes.Contains(language.Code, StringComparer.OrdinalIgnoreCase)
            };

            AutomationProperties.SetAutomationId(item, $"SpellCheckLanguage_{language.Code}");
            AutomationProperties.SetName(item, language.DisplayName);
            item.Click += SpellCheckLanguageMenuItem_Click;
            SpellCheckLanguageFlyout.Items.Add(item);
        }
    }

    private async void HighlightColorGridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (_isApplyingState || e.ClickedItem is not EditorColorOption color)
        {
            return;
        }

        SelectedHighlightColorOption = color;
        HighlightColorGridView.SelectedItem = color;
        HighlightColorFlyout.Hide();

        await ExecuteAsync(EditorCommand.SetHighlightColor(color.Value));
    }

    // The primary half of the split button re-applies the color that is already shown on it.
    private async void TextColorSplitButton_Click(SplitButton sender, SplitButtonClickEventArgs args)
    {
        if (SelectedTextColorOption == null)
        {
            return;
        }

        await ExecuteAsync(EditorCommand.SetTextColor(SelectedTextColorOption.Value));
    }

    private async void HighlightColorSplitButton_Click(SplitButton sender, SplitButtonClickEventArgs args)
    {
        if (SelectedHighlightColorOption == null)
        {
            return;
        }

        await ExecuteAsync(EditorCommand.SetHighlightColor(SelectedHighlightColorOption.Value));
    }

    private async void SpellCheckButton_Click(SplitButton sender, SplitButtonClickEventArgs e)
    {
        var isEnabled = SpellCheckButton.IsChecked == true;
        await ExecuteAsync(EditorCommand.ToggleSpellCheck(isEnabled));

        var preferencesService = GetPreferencesService();
        if (preferencesService != null)
        {
            preferencesService.IsComposerSpellCheckEnabled = isEnabled;
        }

        SpellCheckEnabledChanged?.Invoke(this, new SpellCheckEnabledChangedEventArgs(isEnabled));
    }

    // Each language toggles on its own; a word is accepted when any checked language knows it. The last checked
    // language cannot be unchecked, since the editor would then quietly use the system language.
    private async void SpellCheckLanguageMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleMenuFlyoutItem { Tag: string languageCode } item)
        {
            return;
        }

        _selectedSpellCheckLanguageCodes.RemoveAll(code => string.Equals(code, languageCode, StringComparison.OrdinalIgnoreCase));

        if (item.IsChecked)
        {
            _selectedSpellCheckLanguageCodes.Add(languageCode);
        }
        else if (_selectedSpellCheckLanguageCodes.Count == 0)
        {
            _selectedSpellCheckLanguageCodes.Add(languageCode);
            item.IsChecked = true;
            return;
        }

        var languageCodes = SpellCheckLanguageCodes.Join(_selectedSpellCheckLanguageCodes);
        await ExecuteAsync(EditorCommand.SetSpellCheckLanguage(languageCodes));

        var preferencesService = GetPreferencesService();
        if (preferencesService != null)
        {
            preferencesService.ComposerSpellCheckLanguageCode = languageCodes;
        }

        SpellCheckLanguageChanged?.Invoke(this, new SpellCheckLanguageChangedEventArgs(languageCodes));
    }

    private async void LinkButton_Click(object sender, RoutedEventArgs e) => await ShowLinkDialogAsync();

    private static IWinoDialogService? GetDialogService()
        => WinoApplication.Current?.Services?.GetService<IWinoDialogService>();

    /// <summary>
    /// A second click or Ctrl+K while an editor dialog is open would only queue a duplicate behind it.
    /// </summary>
    private async Task ShowEditorDialogAsync(Func<IWinoDialogService, Task> showAsync)
    {
        if (_isEditorDialogOpen || GetDialogService() is not { } dialogService)
        {
            return;
        }

        _isEditorDialogOpen = true;

        try
        {
            await showAsync(dialogService);
        }
        finally
        {
            _isEditorDialogOpen = false;
        }
    }

    private Task ShowLinkDialogAsync() => ShowEditorDialogAsync(async dialogService =>
    {
        if (CommandTarget == null)
        {
            return;
        }

        var currentState = CommandTarget.CurrentState;
        var url = currentState.IsImageSelected ? currentState.ImageLinkUrl : currentState.LinkUrl;
        var link = await dialogService.ShowEditorLinkDialogAsync(url ?? string.Empty, currentState.SelectedText ?? string.Empty, currentState.IsImageSelected);

        if (link != null)
        {
            await ExecuteAsync(EditorCommand.InsertLink(link));
        }
    });

    private Task ShowImagePropertiesDialogAsync() => ShowEditorDialogAsync(async dialogService =>
    {
        if (CommandTarget?.CurrentState is not { IsImageSelected: true } currentState)
        {
            return;
        }

        var properties = await dialogService.ShowEditorImagePropertiesDialogAsync(currentState.ImageAltText ?? string.Empty, currentState.ImageLinkUrl ?? string.Empty);

        if (properties != null)
        {
            await ExecuteAsync(EditorCommand.SetImageProperties(properties));
        }
    });

    private async void TableButton_Click(object sender, RoutedEventArgs e) => await ShowEditorDialogAsync(async dialogService =>
    {
        var table = await dialogService.ShowEditorTableDialogAsync();

        if (table != null)
        {
            await ExecuteAsync(EditorCommand.InsertTable(table));
        }
    });
}

public sealed class SpellCheckEnabledChangedEventArgs(bool isEnabled) : EventArgs
{
    public bool IsEnabled { get; } = isEnabled;
}

public sealed class SpellCheckLanguageChangedEventArgs(string languageCode) : EventArgs
{
    public string LanguageCode { get; } = languageCode;
}



