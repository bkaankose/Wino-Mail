using Wino.Core.Domain.Interfaces;
using Wino.Editor;
using Wino.Mail.Rendering;
using Wino.Presentation.Linux;
using Wino.Tuval;
using Wino.Tuval.Accessibility;
using Wino.Tuval.Editing;
using Wino.Tuval.Selection;
using EngineMailView = Wino.Tuval.Gtk.MailView;

namespace Wino.Mail.Linux.Rendering;

/// <summary>Which match <see cref="LinuxEngineEditor.FindAsync"/> makes current.</summary>
internal enum EditorFindDirection
{
    /// <summary>A new or changed query: the first match, or the current one when only the text changed.</summary>
    Start,
    Next,
    Previous
}

/// <summary>One-based current match and total; (0, 0) when nothing matches.</summary>
internal readonly record struct EditorFindResult(int Index, int Count);

/// <summary>
/// An editor body on Linux over the native renderer (macOS <c>MacEngineEditor</c>): the shared
/// <see cref="EngineMailEditorSession"/> on a GTK engine view, with the members the composer, the format toolbar and the
/// rich text editors use (find and replace, table commands, link opening, errors). The session is the
/// <see cref="IHtmlMailEditorSession"/> and the <see cref="Wino.Mail.ViewModels.IComposeBodyWriter"/>. Create, use and
/// dispose it on the main thread.
/// </summary>
internal sealed partial class LinuxEngineEditor : IAsyncDisposable
{
    private readonly EngineMailView _view;
    private readonly IDispatcher _dispatcher;
    private readonly EditorSourcePane _source;
    private readonly List<IDisposable> _subscriptions = [];
    private IExternalLauncher? _launcher;
    private bool _disposed;

    public LinuxEngineEditor(IDispatcher dispatcher, MailEngineHost engineHost, IMailDialogService dialogService, string accessibleLabel)
    {
        WinoLiveObjects.Track(this);
        _dispatcher = dispatcher;
        _view = new EngineMailView { AccessibilityContext = new AccessibilityContext { BodyName = accessibleLabel } };
        _view.Widget.SetVexpand(true);
        _view.Widget.SetHexpand(true);
        EngineViewClasses.Mark(_view.FocusWidget, readOnly: false);
        WinoA11y.Label(_view.FocusWidget, accessibleLabel);

        Engine = new EngineMailEditorSession(_view, dispatcher, engineHost, dialogService);
        _source = new EditorSourcePane(_view.Widget, Engine);
        Engine.LinkOpenRequested += Engine_LinkOpenRequested;
        Engine.ContentChanged += Engine_ContentChanged;
        Engine.StateChanged += Engine_StateChanged;
        Engine.ShortcutRequested += Engine_ShortcutRequested;
        Engine.ApplicationShortcutRequested += Engine_ApplicationShortcutRequested;
        _view.FilesReceived += View_FilesReceived;
        _view.ContextMenuRequested += View_ContextMenuRequested;

        var style = Adw.StyleManager.GetDefault();
        Engine.SetHighContrast(style.GetHighContrast());
        _subscriptions.Add(GtkSignals.OnNotify(style, "high-contrast", () =>
        {
            if (!_disposed) Engine.SetHighContrast(style.GetHighContrast());
        }));
    }

    public EngineMailEditorSession Engine { get; }
    public IHtmlMailEditorSession Session => Engine;
    public EngineMailView View => _view;

    /// <summary>The root to put in a container.</summary>
    public Gtk.Widget Widget => _source.Root;

    /// <summary>The focusable drawing surface: focus checks, key controllers and menus anchor here.</summary>
    public Gtk.Widget FocusWidget => _view.FocusWidget;

    public EditorState CurrentState => Engine.CurrentState;

    /// <summary>The caret or selection is inside a table, so the row and column commands apply.</summary>
    public bool IsInTable => !_disposed && _view.CanExecute(EditCommandKind.TableAddRow);

    public event EventHandler? ContentChanged;
    public event EventHandler<EditorState>? StateChanged;
    public event EventHandler<EditorShortcutKind>? ShortcutRequested;
    public event EventHandler<EditorApplicationShortcutGesture>? ApplicationShortcutRequested;

    /// <summary>Files pasted or dropped into the body that the engine does not insert itself.</summary>
    public event EventHandler<IReadOnlyList<string>>? FilesReceived;
    public event EventHandler<Exception>? OperationFailed;

    public void Configure(IExternalLauncher launcher) => _launcher = launcher;

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Engine.InitializeAsync(cancellationToken);
    public Task RenderHtmlAsync(string htmlBody, CancellationToken cancellationToken = default) => Engine.RenderHtmlAsync(htmlBody, cancellationToken);
    public Task<string?> GetHtmlBodyAsync(CancellationToken cancellationToken = default) => Engine.GetHtmlBodyAsync(cancellationToken);
    public Task SetDefaultTypographyAsync(string? fontFamily, int fontSize, CancellationToken cancellationToken = default) => Engine.SetDefaultTypographyAsync(fontFamily, fontSize, cancellationToken);
    public Task SetSignatureAsync(string? html, string? previousHtml, CancellationToken cancellationToken = default) => Engine.SetSignatureAsync(html, previousHtml, cancellationToken);
    public Task FocusEditorAsync(bool focusControlAsWell, CancellationToken cancellationToken = default) => Engine.FocusEditorAsync(focusControlAsWell, cancellationToken);
    public Task SetApplicationShortcutsAsync(IReadOnlyList<EditorApplicationShortcutGesture> shortcuts, CancellationToken cancellationToken = default) => Engine.SetApplicationShortcutsAsync(shortcuts, cancellationToken);
    public Task InsertImagesAsync(IEnumerable<EditorImageInfo> images, CancellationToken cancellationToken = default) => Engine.InsertImagesAsync(images, cancellationToken);
    public Task ExecuteCommandAsync(EditorCommand command) => Engine.ExecuteCommandAsync(command);
    public Task SetRemoteContentPolicyAsync(RemoteContentPolicy policy, CancellationToken cancellationToken = default) => Engine.SetRemoteContentPolicyAsync(policy, cancellationToken);
    public Task SetPasteFormattingAsync(bool keepFormatting, CancellationToken cancellationToken = default) => Engine.SetPasteFormattingAsync(keepFormatting, cancellationToken);

    public Task SetThemeAsync(bool isDarkMode, CancellationToken cancellationToken = default)
    {
        IsDarkTheme = isDarkMode;
        return Engine.SetThemeAsync(isDarkMode, cancellationToken);
    }

    public bool IsDarkTheme { get; private set; }

    /// <summary>Spell check and its language; an empty language keeps the engine's automatic choice.</summary>
    public async Task SetSpellCheckAsync(bool enabled, string? languageCode)
    {
        await Engine.ExecuteCommandAsync(EditorCommand.ToggleSpellCheck(enabled));
        if (!string.IsNullOrWhiteSpace(languageCode)) await Engine.ExecuteCommandAsync(EditorCommand.SetSpellCheckLanguage(languageCode));
    }

    /// <summary>Spell check, its language, autocorrect and paste formatting from the composer preferences.</summary>
    public async Task ApplyComposerPreferencesAsync(IPreferencesService preferences, bool spellCheck = true)
    {
        await SetSpellCheckAsync(spellCheck && preferences.IsComposerSpellCheckEnabled, preferences.ComposerSpellCheckLanguageCode);
        await Engine.ExecuteCommandAsync(EditorCommand.ToggleAutoCorrect(preferences.IsComposerAutoCorrectEnabled));
        await Engine.SetPasteFormattingAsync(preferences.IsComposerPasteFormattingEnabled);
    }

    /// <summary>A row or column command on the table that holds the caret (Windows table commands); false outside a table.</summary>
    public Task<bool> TableCommandAsync(string command)
    {
        var kind = command switch
        {
            "addRow" => EditCommandKind.TableAddRow,
            "removeRow" => EditCommandKind.TableRemoveRow,
            "addColumn" => EditCommandKind.TableAddColumn,
            "removeColumn" => EditCommandKind.TableRemoveColumn,
            "deleteTable" => EditCommandKind.TableDelete,
            _ => throw new ArgumentException($"'{command}' is not a table command.", nameof(command))
        };
        return OnMainAsync(() => !_disposed && _view.CanExecute(kind) && _view.Execute(kind));
    }

    public Task<EditorFindResult> FindAsync(string query, bool ignoreCase, bool wholeWords, EditorFindDirection direction, CancellationToken cancellationToken = default)
        => OnMainAsync<EditorFindResult>(() =>
        {
            if (_disposed) return default;
            if (string.IsNullOrEmpty(query))
            {
                _view.ClearFind();
                return default;
            }

            var result = _view.Find(new FindOptions(query, ignoreCase, wholeWords), direction switch
            {
                EditorFindDirection.Next => FindDirection.Next,
                EditorFindDirection.Previous => FindDirection.Previous,
                _ => FindDirection.Start,
            });
            return ToResult(result);
        });

    public Task<EditorFindResult> ReplaceAsync(string replacement, CancellationToken cancellationToken = default)
        => OnMainAsync<EditorFindResult>(() =>
        {
            if (_disposed || _view.Composer is not { } composer) return default;
            var result = composer.ReplaceCurrent(replacement);
            _view.Controller.Invalidate();
            return ToResult(result);
        });

    public Task<int> ReplaceAllAsync(string replacement, CancellationToken cancellationToken = default)
        => OnMainAsync(() =>
        {
            if (_disposed) return 0;
            var count = _view.Composer?.ReplaceAll(replacement) ?? 0;
            _view.Controller.Invalidate();
            return count;
        });

    public Task ClearFindAsync(CancellationToken cancellationToken = default)
        => _dispatcher.ExecuteOnUIThread(() =>
        {
            if (!_disposed) _view.ClearFind();
        });

#if DEBUG
    /// <summary>Types <paramref name="text"/> at the caret through the input method's commit path.</summary>
    internal bool DebugType(string text) => !_disposed && _view.Controller.InsertText(text);

    /// <summary>Backspace or Delete at the caret or on the selection, as the key runs it.</summary>
    internal bool DebugDelete(bool forward) => !_disposed && _view.Execute(forward ? EditCommandKind.DeleteForward : EditCommandKind.DeleteBackward);

    internal void DebugSelectAll()
    {
        if (!_disposed) _view.SelectAll();
    }

    /// <summary>A secondary press at (<paramref name="x"/>, <paramref name="y"/>) in the focus widget, as a right click sends it.</summary>
    internal void DebugSecondaryClick(double x, double y) => DebugClick(x, y, Wino.Tuval.Platform.PointerButtons.Right);

    /// <summary>A primary click at (<paramref name="x"/>, <paramref name="y"/>) in the focus widget: places the caret or selects a picture.</summary>
    internal void DebugPrimaryClick(double x, double y) => DebugClick(x, y, Wino.Tuval.Platform.PointerButtons.Left);

    private void DebugClick(double x, double y, Wino.Tuval.Platform.PointerButtons button)
    {
        if (_disposed) return;
        var point = new Wino.Tuval.Primitives.PxPoint((float)x, (float)y);
        _view.Controller.PointerPressed(point, button, Wino.Tuval.Platform.KeyModifiers.None, Wino.Tuval.Platform.PointerKind.Mouse, 1);
        _view.Controller.PointerReleased(point, button, Wino.Tuval.Platform.KeyModifiers.None);
    }
#endif

    private Task<T> OnMainAsync<T>(Func<T> read)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.ExecuteOnUIThread(() =>
        {
            try { completion.TrySetResult(read()); }
            catch (Exception exception) { completion.TrySetException(exception); }
        }).ContinueWith(task => completion.TrySetException(task.Exception?.GetBaseException() ?? new ObjectDisposedException(nameof(LinuxEngineEditor))),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return completion.Task;
    }

    private static EditorFindResult ToResult(FindResult result) => result.Count <= 0 ? default : new EditorFindResult(result.CurrentIndex + 1, result.Count);

    private async Task OpenLinkAsync(Uri uri)
    {
        try
        {
            if (_launcher is not null) await _launcher.LaunchUriAsync(uri);
        }
        catch (Exception exception)
        {
            OperationFailed?.Invoke(this, exception);
        }
    }

    private void Engine_LinkOpenRequested(object? sender, Uri uri) => _ = OpenLinkAsync(uri);
    private void Engine_ContentChanged(object? sender, EventArgs e) => ContentChanged?.Invoke(this, e);
    private void Engine_StateChanged(object? sender, EditorState state) => StateChanged?.Invoke(this, state);
    private void Engine_ShortcutRequested(object? sender, EditorShortcutKind kind) => ShortcutRequested?.Invoke(this, kind);
    private void Engine_ApplicationShortcutRequested(object? sender, EditorApplicationShortcutGesture gesture) => ApplicationShortcutRequested?.Invoke(this, gesture);
    private void View_FilesReceived(object? sender, IReadOnlyList<string> files) => FilesReceived?.Invoke(this, files);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        ContentChanged = null;
        StateChanged = null;
        ShortcutRequested = null;
        ApplicationShortcutRequested = null;
        FilesReceived = null;
        OperationFailed = null;
        Engine.LinkOpenRequested -= Engine_LinkOpenRequested;
        Engine.ContentChanged -= Engine_ContentChanged;
        Engine.StateChanged -= Engine_StateChanged;
        Engine.ShortcutRequested -= Engine_ShortcutRequested;
        Engine.ApplicationShortcutRequested -= Engine_ApplicationShortcutRequested;
        try
        {
            await Engine.DisposeAsync();
        }
        finally
        {
            await _dispatcher.ExecuteOnUIThread(() =>
            {
                _source.Dispose();
                CloseContextMenu();
                foreach (var subscription in _subscriptions) subscription.Dispose();
                _subscriptions.Clear();
                _view.FilesReceived -= View_FilesReceived;
                _view.ContextMenuRequested -= View_ContextMenuRequested;
                _view.Dispose();
            });
        }
    }
}
