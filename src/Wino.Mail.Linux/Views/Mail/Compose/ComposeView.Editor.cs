using MimeKit;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models;
using Wino.Editor;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail.Compose;

internal sealed partial class ComposeView
{
    private bool _dark;
    private int _executingEditorShortcut;

    internal bool IsEditorDark => _dark;

    private void BindEditorTheme()
    {
        var style = Adw.StyleManager.GetDefault();
        _dark = style.Dark;
        Bindings.Own(GtkSignals.OnNotify(style, "dark", () =>
        {
            var dark = style.Dark;
            if (dark == _dark || IsReleased) return;
            ApplyEditorTheme(dark);
        }));
        EventHandler changed = (_, _) => RunOnUI(() => Observe(ApplySendShortcutAsync()));
        _shortcuts.KeyboardShortcutsChanged += changed;
        Bindings.Own(new ActionDisposable(() => _shortcuts.KeyboardShortcutsChanged -= changed));
    }

    partial void EditorThemeApplied();

    internal void ApplyEditorTheme(bool dark)
    {
        _dark = dark;
        EditorThemeApplied();
        if (Editor is { } editor && !_editorDisposed) Observe(editor.SetThemeAsync(dark));
    }

    private async Task<string> GetHtmlBodyAsync()
    {
        if (Editor is not { } editor || _editorDisposed) return ViewModel.CurrentMimeMessage?.HtmlBody ?? string.Empty;
        try { return await editor.GetHtmlBodyAsync() ?? string.Empty; }
        catch (ObjectDisposedException) { return ViewModel.CurrentMimeMessage?.HtmlBody ?? string.Empty; }
        catch (OperationCanceledException) { return ViewModel.CurrentMimeMessage?.HtmlBody ?? string.Empty; }
    }

    // The engine raises ContentChanged for edits only, never for loading a body, so it needs no render-echo filter.
    private async Task RenderBodyAsync(string html)
    {
        if (Editor is not { } editor || _editorDisposed) return;
        var preferences = ViewModel.PreferencesService;
        await editor.SetRemoteContentPolicyAsync(ViewModel.ShouldBlockRemoteContent ? RemoteContentPolicy.Blocked : RemoteContentPolicy.ImagesAndFontsAllowed);
        await editor.SetDefaultTypographyAsync(preferences.ComposerFont, preferences.ComposerFontSize);
        await editor.ApplyComposerPreferencesAsync(preferences);
        await editor.RenderHtmlAsync(html ?? string.Empty);
    }

    private bool ShouldFocusEditor()
    {
        var inReplyTo = ViewModel.CurrentMimeMessage?.InReplyTo;
        if (string.IsNullOrWhiteSpace(inReplyTo)) inReplyTo = ViewModel.CurrentMailDraftItem?.MailCopy?.InReplyTo;
        if (string.IsNullOrWhiteSpace(inReplyTo) && ViewModel.CurrentMimeMessage is { } mime && mime.Headers.Contains(HeaderId.InReplyTo))
            inReplyTo = mime.Headers[HeaderId.InReplyTo];
        return !string.IsNullOrWhiteSpace(inReplyTo);
    }

    private async Task ApplyInitialFocusAsync(bool requested)
    {
        if (Editor is not { } editor || _editorDisposed) return;
        var focusEditor = false;
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (IsReleased) return;
            if (requested && ShouldFocusEditor()) focusEditor = true;
            else if (requested || ViewModel.ToItems.Count == 0) FocusRecipients();
        });
        if (focusEditor) await editor.FocusEditorAsync(true);
    }

    // The engine view holds the keyboard, so the configured Send shortcut reaches the page through the editor session (Windows).
    private async Task ApplySendShortcutAsync()
    {
        if (Editor is not { } editor || _editorDisposed) return;
        var gestures = _shortcuts.EnabledShortcutsSnapshot
            .Where(static shortcut => shortcut.Mode == WinoApplicationMode.Mail && shortcut.Action == KeyboardShortcutAction.Send)
            .Where(static shortcut => !shortcut.ModifierKeys.HasFlag(ModifierKeys.Command))
            .Select(static shortcut => new EditorApplicationShortcutGesture(shortcut.Key,
                shortcut.ModifierKeys.HasFlag(ModifierKeys.Control),
                shortcut.ModifierKeys.HasFlag(ModifierKeys.Alt),
                shortcut.ModifierKeys.HasFlag(ModifierKeys.Shift)))
            .ToArray();
        await editor.SetApplicationShortcutsAsync(gestures);
        Serilog.Log.Debug("Composer send gestures: {Gestures}", string.Join(", ", gestures.Select(static g => $"{(g.Control ? "Ctrl+" : "")}{(g.Alt ? "Alt+" : "")}{(g.Shift ? "Shift+" : "")}{g.Key}")));
    }

    private async void EditorApplicationShortcutRequested(object? sender, EditorApplicationShortcutGesture gesture)
    {
        if (Interlocked.Exchange(ref _executingEditorShortcut, 1) != 0) return;
        var modifiers = ModifierKeys.None;
        if (gesture.Control) modifiers |= ModifierKeys.Control;
        if (gesture.Alt) modifiers |= ModifierKeys.Alt;
        if (gesture.Shift) modifiers |= ModifierKeys.Shift;
        var shortcut = _shortcuts.EnabledShortcutsSnapshot.FirstOrDefault(item =>
            item.Mode == WinoApplicationMode.Mail && item.Action == KeyboardShortcutAction.Send && item.ModifierKeys == modifiers
            && string.Equals(item.Key, gesture.Key, StringComparison.OrdinalIgnoreCase));
        try
        {
            if (shortcut is null || IsReleased) return;
            await SyncAllRecipientsAsync();
            await ViewModel.KeyboardShortcutHook(new KeyboardShortcutTriggerDetails
            {
                ShortcutId = shortcut.Id,
                Mode = shortcut.Mode,
                Action = shortcut.Action,
                Key = shortcut.Key,
                ModifierKeys = shortcut.ModifierKeys,
                InputContext = IsPoppedOut ? KeyboardShortcutInputContext.PopOutCompose : KeyboardShortcutInputContext.Compose,
                Sender = this,
                Origin = this
            });
        }
        catch (Exception exception) { if (!IsReleased) ReportError(exception); }
        finally { Volatile.Write(ref _executingEditorShortcut, 0); }
    }
}
