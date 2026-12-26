using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Wino.Editor;

public interface IEditorCommandTarget
{
    EditorState CurrentState { get; }
    EditorCommandCapabilities Capabilities { get; }
    event EventHandler<EditorState>? StateChanged;
    event EventHandler<EditorShortcutKind>? ShortcutRequested;
    Task ExecuteCommandAsync(EditorCommand command);
}

public sealed record class EditorApplicationShortcutGesture(
    string Key,
    bool Control,
    bool Alt,
    bool Shift,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Command = null);

public interface IEditorCommandControl
{
    IEditorCommandTarget? CommandTarget { get; set; }
    void AttachCommandTarget(IEditorCommandTarget? target);
    void DetachCommandTarget();
}

public enum EditorCommandKind
{
    ToggleBold,
    ToggleItalic,
    ToggleUnderline,
    ToggleStrikethrough,
    ToggleOrderedList,
    ToggleUnorderedList,
    Indent,
    Outdent,
    SetAlignment,
    SetFontFamily,
    SetFontSize,
    SetParagraphStyle,
    SetTextColor,
    SetHighlightColor,
    SetLineHeight,
    ClearFormatting,
    InsertImage,
    SetImageProperties,
    InsertLink,
    RemoveLink,
    InsertEmoji,
    InsertTable,
    ToggleBuiltInToolbar,
    ToggleTheme,
    ToggleSpellCheck,
    SetSpellCheckLanguage,
    ToggleAutoCorrect,
    Undo,
    Redo,
    SetTextDirection,
    ToggleFormatPainter,
    ToggleSource
}

public enum EditorTextAlignment
{
    Left,
    Center,
    Right,
    Justify
}

public enum EditorTextDirection
{
    LeftToRight,
    RightToLeft
}

public sealed record class EditorCommand(EditorCommandKind Kind, object? Value = null)
{
    public static EditorCommand ToggleBold() => new(EditorCommandKind.ToggleBold);
    public static EditorCommand ToggleItalic() => new(EditorCommandKind.ToggleItalic);
    public static EditorCommand ToggleUnderline() => new(EditorCommandKind.ToggleUnderline);
    public static EditorCommand ToggleStrikethrough() => new(EditorCommandKind.ToggleStrikethrough);
    public static EditorCommand ToggleOrderedList() => new(EditorCommandKind.ToggleOrderedList);
    public static EditorCommand ToggleUnorderedList() => new(EditorCommandKind.ToggleUnorderedList);
    public static EditorCommand Indent() => new(EditorCommandKind.Indent);
    public static EditorCommand Outdent() => new(EditorCommandKind.Outdent);
    public static EditorCommand SetAlignment(EditorTextAlignment alignment) => new(EditorCommandKind.SetAlignment, alignment);
    public static EditorCommand SetTextDirection(EditorTextDirection direction) => new(EditorCommandKind.SetTextDirection, direction);
    public static EditorCommand SetFontFamily(string fontFamily) => new(EditorCommandKind.SetFontFamily, fontFamily);
    public static EditorCommand SetFontSize(int fontSize) => new(EditorCommandKind.SetFontSize, fontSize);
    public static EditorCommand SetParagraphStyle(string tagName) => new(EditorCommandKind.SetParagraphStyle, tagName);
    public static EditorCommand SetTextColor(string color) => new(EditorCommandKind.SetTextColor, color);
    public static EditorCommand SetHighlightColor(string color) => new(EditorCommandKind.SetHighlightColor, color);
    public static EditorCommand SetLineHeight(string lineHeight) => new(EditorCommandKind.SetLineHeight, lineHeight);
    public static EditorCommand ClearFormatting() => new(EditorCommandKind.ClearFormatting);
    /// <summary>Copies the formatting at the selection to the next text the user selects; run again, it cancels.</summary>
    public static EditorCommand ToggleFormatPainter() => new(EditorCommandKind.ToggleFormatPainter);
    /// <summary>Shows or hides the HTML source beside the editor.</summary>
    public static EditorCommand ToggleSource() => new(EditorCommandKind.ToggleSource);
    public static EditorCommand InsertImage() => new(EditorCommandKind.InsertImage);
    public static EditorCommand SetImageProperties(EditorImagePropertiesCommandArgs args) => new(EditorCommandKind.SetImageProperties, args);
    public static EditorCommand InsertEmoji() => new(EditorCommandKind.InsertEmoji);
    public static EditorCommand InsertLink(EditorLinkCommandArgs args) => new(EditorCommandKind.InsertLink, args);
    public static EditorCommand RemoveLink() => new(EditorCommandKind.RemoveLink);
    public static EditorCommand InsertTable(EditorTableCommandArgs args) => new(EditorCommandKind.InsertTable, args);
    public static EditorCommand ToggleBuiltInToolbar(bool isVisible) => new(EditorCommandKind.ToggleBuiltInToolbar, isVisible);
    public static EditorCommand ToggleTheme(bool isDarkMode) => new(EditorCommandKind.ToggleTheme, isDarkMode);
    public static EditorCommand ToggleSpellCheck(bool isEnabled) => new(EditorCommandKind.ToggleSpellCheck, isEnabled);
    public static EditorCommand SetSpellCheckLanguage(string languageCode) => new(EditorCommandKind.SetSpellCheckLanguage, languageCode);
    public static EditorCommand Undo() => new(EditorCommandKind.Undo);
    public static EditorCommand Redo() => new(EditorCommandKind.Redo);
    public static EditorCommand ToggleAutoCorrect(bool isEnabled) => new(EditorCommandKind.ToggleAutoCorrect, isEnabled);
}

public sealed record class EditorLinkCommandArgs(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("text")] string? Text = null,
    [property: JsonPropertyName("openInNewWindow")] bool OpenInNewWindow = true);

public sealed record class EditorTableCommandArgs(
    [property: JsonPropertyName("rows")] int Rows,
    [property: JsonPropertyName("columns")] int Columns);

public sealed record class EditorImagePropertiesCommandArgs(
    [property: JsonPropertyName("altText")] string? AltText,
    [property: JsonPropertyName("linkUrl")] string? LinkUrl = null,
    [property: JsonPropertyName("openInNewWindow")] bool OpenInNewWindow = true);

public sealed record class EditorImageInfo(string Data, string Name);

public enum EditorShortcutKind
{
    OpenLinkDialog
}

public sealed record class EditorParagraphStyleOption(string Name, string Tag);

public sealed record class EditorState
{
    public bool IsBold { get; init; }
    public bool IsItalic { get; init; }
    public bool IsUnderline { get; init; }
    public bool IsStrikethrough { get; init; }
    public bool IsFormatPainterArmed { get; init; }
    public bool IsOrderedList { get; init; }
    public bool IsUnorderedList { get; init; }
    public bool CanIndent { get; init; } = true;
    public bool CanOutdent { get; init; }
    public bool HasSelection { get; init; }
    public bool IsImageSelected { get; init; }
    public bool IsDarkMode { get; init; }
    public bool IsBuiltInToolbarVisible { get; init; }
    public bool IsSpellCheckEnabled { get; init; } = true;
    public bool IsSourceVisible { get; init; }
    public EditorTextAlignment Alignment { get; init; } = EditorTextAlignment.Left;
    public EditorTextDirection TextDirection { get; init; } = EditorTextDirection.LeftToRight;
    public string? FontFamily { get; init; }
    public int? FontSize { get; init; }
    public string? ParagraphStyle { get; init; }
    public string? TextColor { get; init; }
    public string? HighlightColor { get; init; }
    public string? LineHeight { get; init; }
    public string? LinkUrl { get; init; }
    public string? ImageAltText { get; init; }
    public string? ImageLinkUrl { get; init; }
    public string? SelectedText { get; init; }
}

/// <summary>Which link dialog the selection asks for (its title): a selected image's link, a new link or the link under the caret.</summary>
public enum EditorLinkDialogKind
{
    InsertLink,
    EditLink,
    EditImageLink
}

/// <summary>
/// The insert/edit link and image-link rules every composer shares (Windows ShowLinkDialogAsync, the Mac, iOS and Android
/// link dialogs): which dialog the selection needs, what it starts with, and the command it produces.
/// </summary>
public static class EditorLinkRules
{
    public static EditorLinkDialogKind Kind(EditorState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.IsImageSelected ? EditorLinkDialogKind.EditImageLink
            : string.IsNullOrWhiteSpace(state.LinkUrl) ? EditorLinkDialogKind.InsertLink : EditorLinkDialogKind.EditLink;
    }

    /// <summary>The URL the dialog starts with: the selected image's link or the link under the caret.</summary>
    public static string? InitialUrl(EditorState state) => state.IsImageSelected ? state.ImageLinkUrl : state.LinkUrl;

    /// <summary>True when the dialog asks for link text (not for an image link).</summary>
    public static bool HasTextField(EditorState state) => !state.IsImageSelected;

    /// <summary>A typed address as a link: <c>https://</c> unless it already has a scheme or is a mailto link.</summary>
    public static string NormalizeUrl(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var address = value.Trim();
        if (!address.Contains("://", StringComparison.Ordinal) && !address.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) address = "https://" + address;
        return address;
    }

    /// <summary>The link command for the dialog's values; null when the URL is empty. An image link has no text.</summary>
    public static EditorLinkCommandArgs? CreateLink(EditorState state, string? url, string? text, bool openInNewWindow = true)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (string.IsNullOrWhiteSpace(url)) return null;
        var linkText = state.IsImageSelected || string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return new EditorLinkCommandArgs(NormalizeUrl(url), linkText, openInNewWindow);
    }
}
