namespace Wino.Mail.Linux.Rendering;

/// <summary>
/// CSS classes on the focus widget of every mail view (reader, composer, event description, rich text editors).
/// <see cref="Infrastructure.ShortcutRouter"/> reads them: a mail body is text input, a read-only one only for copy gestures.
/// </summary>
internal static class EngineViewClasses
{
    public const string MailBody = "wino-mail-body";

    public const string ReadOnly = "wino-mail-readonly";

    public static void Mark(Gtk.Widget focusWidget, bool readOnly)
    {
        focusWidget.AddCssClass(MailBody);
        if (readOnly) focusWidget.AddCssClass(ReadOnly);
        else focusWidget.RemoveCssClass(ReadOnly);
    }
}
