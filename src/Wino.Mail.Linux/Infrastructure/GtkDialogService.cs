using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

/// <summary>
/// Dialogs of the Linux head. This file holds the shared presentation helpers, info bars (toasts) and the certificate
/// and open-link questions; <c>GtkDialogService.Basic.cs</c> the alerts and the text input, <c>GtkDialogService.Pickers.cs</c>
/// the file pickers, and <c>GtkDialogService.Dismissed.cs</c> every dialog whose package has not landed. A package moves
/// its own members out of <c>Dismissed.cs</c> into its own <c>GtkDialogService.&lt;Group&gt;.cs</c> and builds them on
/// <see cref="AlertAsync"/>, <see cref="PresentAsync{T}"/>, <see cref="FormDialog"/> and <see cref="FilePickers"/>.
/// </summary>
internal sealed partial class GtkDialogService(IDispatcher dispatcher, Func<Views.MainWindow?> window, IConfigurationService configuration, IServiceProvider services) : IMailDialogService
{
    private IDialogSurface? _surface;

    /// <summary>The window the user works in when it is not the main window (Settings); null returns to the main window. Main thread.</summary>
    public void SetSurface(IDialogSurface? surface) => _surface = surface;

    public IDialogSurface? Surface => _surface;

    public void InfoBarMessage(string title, string message, InfoBarMessageType messageType)
        => _ = dispatcher.ExecuteOnUIThread(() => MessageSurface()?.ShowMessage(title, message, messageType, null, null));

    public void InfoBarMessage(string title, string message, InfoBarMessageType messageType, string actionButtonText, Action action)
        => _ = dispatcher.ExecuteOnUIThread(() => MessageSurface()?.ShowMessage(title, message, messageType, actionButtonText, action));

    /// <summary>A message that <see cref="CloseInfoBar"/> closes by its key; it shows in the main window, where the composer is.</summary>
    public void InfoBarMessage(string title, string message, InfoBarMessageType messageType, string? actionButtonText, Action? action, string closeKey)
        => _ = dispatcher.ExecuteOnUIThread(() =>
        {
            if (window() is { } main) main.InfoBars.Show(title, message, messageType, actionButtonText, action, closeKey);
            else MessageSurface()?.ShowMessage(title, message, messageType, actionButtonText, action);
        });

    public void CloseInfoBar(string closeKey)
        => _ = dispatcher.ExecuteOnUIThread(() => window()?.InfoBars.Close(closeKey));

    private IDialogSurface? MessageSurface() => _surface ?? window();

    public async Task<bool> ShowServerCertificateTrustDialogAsync(ServerCertificateTrustPrompt prompt)
    {
        ServerCertificateTrustDialog? dialog = null;
        await dispatcher.ExecuteOnUIThread(() => dialog = new ServerCertificateTrustDialog(prompt));
        if (dialog is null) return false;
        try { return await AlertAsync(dialog.Request) == ServerCertificateTrustDialog.Trust; }
        finally { await dispatcher.ExecuteOnUIThread(dialog.Dispose); }
    }

    public Task<bool> ShowOpenLinkConfirmationAsync(string? linkText, Uri originalUri, Uri cleanedUri, int removedParameterCount, string? browserName)
        => ShowOpenLinkConfirmationAsync(linkText, originalUri, cleanedUri, removedParameterCount, browserName, null);

    /// <summary>A link the organization's safety tips distrust shows the warning in a bar under the address, as on Windows.</summary>
    public async Task<bool> ShowOpenLinkConfirmationAsync(string? linkText, Uri originalUri, Uri cleanedUri, int removedParameterCount, string? browserName, string? warning)
    {
        var body = OpenLinkConfirmationText.GetMessage(linkText, cleanedUri, removedParameterCount, browserName);
        if (string.IsNullOrWhiteSpace(warning)) return await AskAsync(Translator.OpenLinkDialog_Title, body, Translator.OpenLinkDialog_OpenLink, destructive: false);

        WinoInfoBar? bar = null;
        await dispatcher.ExecuteOnUIThread(() => bar = new WinoInfoBar(WinoInfoBarSeverity.Warning, null, warning) { IsClosable = false });
        if (bar is null) return false;
        try
        {
            return await AlertAsync(new AlertRequest(Translator.OpenLinkDialog_Title, body,
                [
                    new AlertResponse(Cancel, Translator.Buttons_Cancel),
                    new AlertResponse(Primary, Translator.OpenLinkDialog_OpenLink, Adw.ResponseAppearance.Suggested),
                ])
            {
                CloseResponse = Cancel,
                DefaultResponse = Cancel,
                ExtraChild = bar.Root,
            }) == Primary;
        }
        finally { await dispatcher.ExecuteOnUIThread(bar.Dispose); }
    }

    private async Task<bool> AskAsync(string title, string body, string acceptText, bool destructive)
        => await AlertAsync(new AlertRequest(title, body,
            [
                new AlertResponse(Cancel, Translator.Buttons_Cancel),
                new AlertResponse(Primary, acceptText, destructive ? Adw.ResponseAppearance.Destructive : Adw.ResponseAppearance.Suggested),
            ])
        {
            CloseResponse = Cancel,
            DefaultResponse = Cancel,
        }) == Primary;

    /// <summary>
    /// The window a dialog hangs from: the surface window (Settings) while it is visible, then the application's active
    /// window while it is visible (a dialog raised from a second window stays on it), else the main window. Main thread only.
    /// </summary>
    internal Gtk.Window? ResolveOwner()
    {
        if (_surface?.Owner is Gtk.Window surface && surface.GetVisible()) return surface;
        if ((Gio.Application.GetDefault() as Gtk.Application)?.GetActiveWindow() is { } active && active.GetVisible()) return active;
        return window()?.Window is { } main && main.GetVisible() ? main : null;
    }

    private Task<string> AlertAsync(AlertRequest request)
        => PresentAsync(owner => AlertPresenter.PresentAsync(owner, request), request.CloseResponse);

    /// <summary>
    /// Runs <paramref name="present"/> on the main thread with the owner window; <paramref name="dismissed"/> when there
    /// is none. <see cref="Adw.Dialog.Present"/> stacks over a dialog that is already open, so unlike macOS sheets no
    /// presentation gate is needed.
    /// </summary>
    private Task<T> PresentAsync<T>(Func<Gtk.Window, Task<T>> present, T dismissed)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = dispatcher.ExecuteOnUIThread(() => _ = CompleteAsync(completion, present, dismissed));
        return completion.Task;
    }

    private async Task CompleteAsync<T>(TaskCompletionSource<T> completion, Func<Gtk.Window, Task<T>> present, T dismissed)
    {
        try
        {
            if (ResolveOwner() is not { } owner)
            {
                Serilog.Log.Warning("A dialog was dismissed because no window can show it.");
                completion.TrySetResult(dismissed);
                return;
            }
            completion.TrySetResult(await present(owner));
        }
        catch (Exception exception) { completion.TrySetException(exception); }
    }
}
