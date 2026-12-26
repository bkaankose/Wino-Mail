using System.Runtime.InteropServices;
using System.Text;

namespace Wino.Platform.Linux.Native;

/// <summary>
/// Files on the clipboard: a GdkFileList, which GDK offers as <c>text/uri-list</c> and through the file transfer portal,
/// and <c>x-special/gnome-copied-files</c>, which file managers before the GTK 4 generation paste from.
/// </summary>
internal static partial class FileClipboard
{
    private const string CopiedFilesType = "x-special/gnome-copied-files";

    /// <summary>Main thread only.</summary>
    public static bool Set(Gdk.Clipboard clipboard, string[] paths)
    {
        var files = paths.Select(Gio.FileHelper.NewForPath).ToArray();
        using var list = Gdk.FileList.NewFromArray(files, (nuint)files.Length);
        using var value = new GObject.Value(Gdk.FileList.GetGType());
        value.SetBoxed(list.Handle.DangerousGetHandle());
        var fileList = Gdk.ContentProvider.NewForValue(value);
        var copied = "copy\n" + string.Join('\n', files.Select(static file => file.GetUri()));
        var copiedFiles = Gdk.ContentProvider.NewForBytes(CopiedFilesType, GLib.Bytes.New(Encoding.UTF8.GetBytes(copied)));

        // The union takes one reference to each provider; the managed wrappers keep and release their own.
        nint[] providers = [g_object_ref(fileList.Handle.DangerousGetHandle()), g_object_ref(copiedFiles.Handle.DangerousGetHandle())];
        var union = gdk_content_provider_new_union(providers, (nuint)providers.Length);
        try { return gdk_clipboard_set_content(clipboard.Handle.DangerousGetHandle(), union) != 0; }
        finally { g_object_unref(union); }
    }

    // Gir.Core 0.8.1 does not bind it.
    [LibraryImport("libgtk-4.so.1")]
    private static partial nint gdk_content_provider_new_union(nint[] providers, nuint count);

    [LibraryImport("libgtk-4.so.1")]
    private static partial int gdk_clipboard_set_content(nint clipboard, nint provider);

    [LibraryImport("libgobject-2.0.so.0")]
    private static partial nint g_object_ref(nint instance);

    [LibraryImport("libgobject-2.0.so.0")]
    private static partial void g_object_unref(nint instance);
}
