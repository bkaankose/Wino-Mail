using Android.Content;
using AndroidX.Core.Content;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Platform;

namespace Wino.Platform.Android.Services;

/// <summary>
/// Plain text, or files as content URIs, on the primary clip. Success is read back from the clipboard, not assumed.
/// Files are copied to the shared-files folder the file provider serves, so another app can read them after a paste.
/// </summary>
public sealed class AndroidClipboardService(Context context, IDispatcher dispatcher, AndroidPaths paths) : IClipboardService
{
    private const string ClipLabel = "Wino Mail";

    public async Task<PlatformOperationResult> CopyTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        var copied = false;
        await dispatcher.ExecuteOnUIThread(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (context.GetSystemService(Context.ClipboardService) is not ClipboardManager clipboard) return;
            var clip = ClipData.NewPlainText(ClipLabel, text);
            if (clip is null) return;
            clipboard.PrimaryClip = clip;
            // HasPrimaryClip does not read the content, so it raises no clipboard access notice.
            copied = clipboard.HasPrimaryClip;
        });
        return new(copied ? PlatformOperationStatus.Succeeded : PlatformOperationStatus.Failed);
    }

    public async Task<PlatformOperationResult> CopyFilesAsync(IReadOnlyList<string> filePaths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        if (filePaths.Count == 0) return new(PlatformOperationStatus.Failed);

        var shared = await Task.Run(() => filePaths.Select(path => CopyToSharedFolder(path, cancellationToken)).ToList(), cancellationToken).ConfigureAwait(false);
        var copied = false;
        await dispatcher.ExecuteOnUIThread(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (context.GetSystemService(Context.ClipboardService) is not ClipboardManager clipboard) return;
            var authority = AndroidExternalLauncher.GetFileProviderAuthority(context);
            ClipData? clip = null;
            foreach (var path in shared)
            {
                var uri = FileProvider.GetUriForFile(context, authority, new Java.IO.File(path));
                if (uri is null) return;
                if (clip is null) clip = ClipData.NewUri(context.ContentResolver, Path.GetFileName(path), uri);
                else clip.AddItem(new ClipData.Item(uri));
            }
            if (clip is null) return;
            clipboard.PrimaryClip = clip;
            copied = clipboard.HasPrimaryClip;
        });
        return new(copied ? PlatformOperationStatus.Succeeded : PlatformOperationStatus.Failed);
    }

    private string CopyToSharedFolder(string source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var folder = Path.Combine(paths.SharedFilesRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var destination = Path.Combine(folder, Path.GetFileName(source));
        File.Copy(source, destination);
        return destination;
    }
}
