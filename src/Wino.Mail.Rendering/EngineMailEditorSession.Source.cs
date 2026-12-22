using System;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Tuval;

namespace Wino.Mail.Rendering;

/// <summary>
/// The HTML source of the user's own content (the quoted original is not in it), shown by the head in a text pane beside
/// the editor while <see cref="Wino.Editor.EditorState.IsSourceVisible"/> is set. The pane writes with
/// <see cref="EditSource"/> and shows what <see cref="SourceChanged"/> brings. Called on the UI thread.
/// </summary>
public sealed partial class EngineMailEditorSession
{
    private static readonly TimeSpan SourceDelay = TimeSpan.FromMilliseconds(400);

    private bool _isSourceVisible;
    private string? _pendingSource;

    // What the document gave after the last change from the pane. While it still gives that, the pane keeps the text as
    // the user typed it, not indented again under the caret.
    private string? _appliedSource;
    private CancellationTokenSource? _sourceTimer;

    /// <summary>The text of the pane, with \n line endings.</summary>
    public string Source { get; private set; } = string.Empty;

    /// <summary>The document gives another source than the pane shows.</summary>
    public event EventHandler? SourceChanged;

    /// <summary>Text typed in the pane. The document follows after a short pause, or as soon as it is read or edited.</summary>
    public void EditSource(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        text = text.ReplaceLineEndings("\n");
        if (_disposed || !_isSourceVisible || text == Source) return;

        Source = text;
        _pendingSource = text;
        StartSourceTimer();
    }

    /// <summary>The pane lost the focus: the document takes the text and the pane shows what it made of it.</summary>
    public void EndSourceEdit()
    {
        if (_disposed || !_isSourceVisible) return;

        CommitSource();
        _appliedSource = null;
        RefreshSource();
    }

    private void ToggleSource()
    {
        CommitSource();
        _isSourceVisible = !_isSourceVisible;
        _appliedSource = null;

        if (_isSourceVisible)
        {
            RefreshSource();
        }
        else
        {
            StopSourceTimer();
            _view.RequestFocus();
        }

        RaiseStateChanged();
    }

    private void CommitSource()
    {
        if (_pendingSource is not { } source || _view.Composer is not { } composer || !_view.IsEditing) return;

        _pendingSource = null;
        composer.SetSource(source);
        _appliedSource = composer.GetSource();
    }

    private void RefreshSource()
    {
        if (!_isSourceVisible || _pendingSource is not null || _view.Composer is not { } composer) return;

        var source = composer.GetSource();
        if (source == _appliedSource || source == Source) return;

        _appliedSource = null;
        Source = source;
        SourceChanged?.Invoke(this, EventArgs.Empty);
    }

    // The pane still holds the source of the previous document, so nothing typed there may reach the new one.
    private void ResetSource()
    {
        StopSourceTimer();
        _pendingSource = null;
        _appliedSource = null;
    }

    private void QueueSourceRefresh()
    {
        if (_isSourceVisible && _pendingSource is null) StartSourceTimer();
    }

    private void StopSourceTimer()
    {
        _sourceTimer?.Cancel();
        _sourceTimer = null;
    }

    private async void StartSourceTimer()
    {
        StopSourceTimer();
        var timer = _sourceTimer = new CancellationTokenSource();

        try
        {
            await Task.Delay(SourceDelay, timer.Token);
            if (_disposed || timer.IsCancellationRequested) return;

            if (_pendingSource is not null) CommitSource();
            else RefreshSource();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            Log.Error(exception, "The HTML source and the message could not be brought together.");
        }
        finally
        {
            timer.Dispose();
            if (ReferenceEquals(_sourceTimer, timer)) _sourceTimer = null;
        }
    }
}
