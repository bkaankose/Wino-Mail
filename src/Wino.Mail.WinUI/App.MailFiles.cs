using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Serilog;
using Windows.Storage;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels.Activation;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Models;
using Wino.Mail.WinUI.Views.Mail;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;
using WinRT;

namespace Wino.Mail.WinUI;

/// <summary>Saved messages (.eml), each in its own read-only reader window. They need no account and no shell window.</summary>
public partial class App
{
    private const string MailFilePreviewFolderName = "EmlPreview";
    private const string MailFileWindowNamePrefix = "eml-";

    private bool _isMailFilePreviewFolderCleaned;

    private async Task HandleMailFileActivationAsync(IReadOnlyList<string> filePaths)
    {
        var paths = filePaths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (paths.Count > ActivationRouter.MaxMailFileWindows)
            Log.Information("Opening the first {Count} of {Total} message files.", ActivationRouter.MaxMailFileWindows, paths.Count);

        List<string> failedPaths = [];
        var hasOpenedWindow = false;

        foreach (var path in paths.Take(ActivationRouter.MaxMailFileWindows))
        {
            var opened = false;

            try
            {
                opened = await OpenMailFileWindowAsync(path, await File.ReadAllBytesAsync(path));
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not open a message file.");
            }

            if (opened)
                hasOpenedWindow = true;
            else
                failedPaths.Add(path);
        }

        if (failedPaths.Count == 0)
            return;

        // The failure message needs a window to appear in.
        if (!hasOpenedWindow)
        {
            if (IsAppRunning())
                EnsureMainWindowVisibleAndForeground();
            else if (_hasConfiguredAccounts)
                await EnsureShellWindowAsync(WinoApplicationMode.Mail, activateWindow: true);
            else
                await LaunchWelcomeWindowAsync();
        }

        await WaitForDialogWindowAsync();

        var dialogService = Services.GetRequiredService<IMailDialogService>();
        foreach (var path in failedPaths)
        {
            await dialogService.ShowMessageAsync(
                string.Format(Translator.MacPlatform_EmlOpenFailedMessage, Path.GetFileName(path)),
                Translator.MacPlatform_EmlOpenFailedTitle,
                WinoCustomMessageDialogIcon.Warning);
        }
    }

    /// <summary>A window that has just been activated cannot show a dialog until its content is loaded.</summary>
    private async Task WaitForDialogWindowAsync()
    {
        var windowManager = Services.GetRequiredService<IWinoWindowManager>();
        for (var attempt = 0; attempt < 100 && windowManager.ActiveWindow is not { Visible: true, Content.XamlRoot: not null }; attempt++)
            await Task.Delay(50);
    }

    /// <summary>False when the bytes are not a readable message, so the caller can say why nothing opened.</summary>
    private async Task<bool> OpenMailFileWindowAsync(string path, byte[] content)
    {
        if (!HasActivationUiThreadAccess())
            return await ExecuteOnActivationUiThreadAsync(() => OpenMailFileWindowAsync(path, content));

        var windowName = MailFileWindowNamePrefix + path.ToUpperInvariant();
        var windowManager = Services.GetRequiredService<IWinoWindowManager>();
        if (windowManager.ActivateWindow(WinoWindowKind.HostedPopout, windowName))
            return true;

        var previewRoot = Path.Combine(ApplicationData.Current.TemporaryFolder.Path, MailFilePreviewFolderName);
        if (!_isMailFilePreviewFolderCleaned)
        {
            _isMailFilePreviewFolderCleaned = true;
            DeleteMailFilePreviewFolder(previewRoot);
        }

        var previewFolder = Path.Combine(previewRoot, Guid.NewGuid().ToString("N"));
        MimeMessageInformation? information;

        try
        {
            Directory.CreateDirectory(previewFolder);
            information = await Services.GetRequiredService<IMimeFileService>().GetMimeMessageInformationAsync(content, previewFolder);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not parse the opened message file.");
            DeleteMailFilePreviewFolder(previewFolder);
            return false;
        }

        // MimeKit is lenient: a file without a single header is not a message.
        if (information?.MimeMessage is not { } message || message.Headers.Count == 0)
        {
            DeleteMailFilePreviewFolder(previewFolder);
            return false;
        }

        // The same file can be opened again while the first request is still reading it.
        if (windowManager.ActivateWindow(WinoWindowKind.HostedPopout, windowName))
        {
            DeleteMailFilePreviewFolder(previewFolder);
            return true;
        }

        var title = string.IsNullOrWhiteSpace(message.Subject) ? Translator.MailItemNoSubject : message.Subject;
        var descriptor = new HostedPopoutDescriptor(windowName, title, 1080, 780, 640, 480, nameof(MailRenderingPage));

        var window = windowManager.CreateWindow(
            WinoWindowKind.HostedPopout,
            () => CreateMailFileWindow(descriptor, information, previewFolder),
            windowName);

        await NewThemeService.InitializeAsync();
        await ActivateWindowAsync(window);

        return true;
    }

    [DynamicWindowsRuntimeCast(typeof(MailRenderingPage))]
    private HostedContentPopoutWindow CreateMailFileWindow(HostedPopoutDescriptor descriptor, MimeMessageInformation information, string previewFolder)
    {
        // Only a frame can give the page its message. The page then moves into the window, as a popped-out reader does.
        var frame = new Frame();
        frame.Navigate(typeof(MailRenderingPage), information);
        var page = (MailRenderingPage)frame.Content;
        page.OnPopoutStateChanged(true);
        frame.Content = null;

        HostedContentPopoutWindow window = null!;

        void HostActionRequested(object? sender, PopoutHostActionRequestedEventArgs args)
        {
            if (args.ActionKind == PopoutHostActionKind.CloseHostedInstance)
                window.Close();
        }

        page.HostActionRequested += HostActionRequested;

        window = new HostedContentPopoutWindow(descriptor, () =>
        {
            page.HostActionRequested -= HostActionRequested;
            KeepRunningOrExitAfterMailFileWindow(window);

            page.DispatcherQueue.TryEnqueue(() =>
            {
                page.OnPopoutStateChanged(false);
                WindowCleanupHelper.CleanupObject(page);
                _ = Task.Run(() => DeleteMailFilePreviewFolder(previewFolder));
            });
        });

        window.SetHostedContent(page);
        return window;
    }

    /// <summary>
    /// A message window can be the only window. Closing it then does what closing the last shell window does: Wino stays
    /// in the background or exits, as the close setting says.
    /// </summary>
    private void KeepRunningOrExitAfterMailFileWindow(HostedContentPopoutWindow closingWindow)
    {
        if (_isExiting || Services.GetRequiredService<IWinoWindowManager>().GetWindows().Any(window => !ReferenceEquals(window, closingWindow)))
            return;

        var closeBehavior = Services.GetRequiredService<IPreferencesService>().AppCloseBehavior;
        if (_hasConfiguredAccounts && TryPrepareForBackgroundShellWindowClose(closeBehavior))
            return;

        // Closing the last window ends the dispatcher, and the exit sequence needs it until it completes.
        TryCreateBackgroundLifetimeWindow();
        ExitApplication();
    }

    private static void DeleteMailFilePreviewFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Could not delete a message preview folder.");
        }
    }
}
