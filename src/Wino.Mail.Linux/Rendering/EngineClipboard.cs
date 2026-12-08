using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Rendering;

/// <summary>Puts what a mail view's menu copies (a table, an image) on the clipboard of the widget's display.</summary>
internal static class EngineClipboard
{
    // Gir.Core 0.8.1 does not bind gdk_content_provider_new_union, so a table goes out as its text without the HTML beside it.
    public static void SetText(Gtk.Widget widget, string? text)
    {
        if (!string.IsNullOrEmpty(text)) widget.GetClipboard().SetText(text);
    }

    /// <summary>False when the bytes are not an image GDK can decode.</summary>
    public static bool SetImage(Gtk.Widget widget, ReadOnlyMemory<byte> bytes)
    {
        if (bytes.IsEmpty || Textures.FromBytes(bytes.ToArray()) is not { } texture) return false;
        widget.GetClipboard().SetTexture(texture);
        return true;
    }
}
