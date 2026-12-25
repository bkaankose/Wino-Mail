using Android.Content;
using AndroidX.Core.Content;
using Wino.Platform.Android.Services;

namespace Wino.Mail.Android.Infrastructure;

/// <summary>
/// The system share sheet for a file Wino made. The bytes go to the shared-files folder the file provider serves, in a
/// folder of their own so the receiving app sees the real file name.
/// </summary>
internal static class AndroidShareSheet
{
    public static async Task ShareFileAsync(Context context, string fileName, byte[] content, string mimeType, string title)
    {
        var root = Path.Combine(context.CacheDir?.AbsolutePath ?? throw new InvalidOperationException("The cache folder is unavailable."), "shared-files");
        var folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, Path.GetFileName(fileName));
        await Task.Run(() =>
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, content);
        });

        var uri = FileProvider.GetUriForFile(context, AndroidExternalLauncher.GetFileProviderAuthority(context), new Java.IO.File(path))
            ?? throw new InvalidOperationException("The file cannot be shared.");
        var send = new Intent(Intent.ActionSend);
        send.SetType(mimeType);
        send.PutExtra(Intent.ExtraStream, uri);
        send.ClipData = ClipData.NewRawUri(fileName, uri);
        send.AddFlags(ActivityFlags.GrantReadUriPermission);
        var chooser = Intent.CreateChooser(send, title) ?? send;
        if (context is not global::Android.App.Activity) chooser.AddFlags(ActivityFlags.NewTask);
        context.StartActivity(chooser);
    }
}
