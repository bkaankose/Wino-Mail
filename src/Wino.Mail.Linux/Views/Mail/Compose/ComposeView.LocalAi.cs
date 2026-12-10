using Wino.Mail.Linux.Rendering;

namespace Wino.Mail.Linux.Views.Mail.Compose;

/// <summary>
/// The local model in the composer (Windows ComposePage): the engine marks dates and times in the user's own text, and
/// right-clicking one offers Add to calendar and Create task. The send-time checks (missing attachment, the task offer
/// for a promise) run in the ViewModel through the editor session.
/// </summary>
internal sealed partial class ComposeView
{
    private EventHandler<EditorDateAction>? _dateActionRequested;

    partial void InitializeLocalAi()
    {
        if (Editor is not { } editor) return;
        Observe(editor.Engine.EnableTextAnalysisAsync());
        _dateActionRequested = (_, action) =>
        {
            if (IsReleased) return;
            if (action.IsTask) ViewModel.CreateTaskForDateCommand.Execute(action.Date);
            else ViewModel.AddDateToCalendarCommand.Execute(action.Date);
        };
        editor.DateActionRequested += _dateActionRequested;
    }

    partial void DeactivateLocalAi()
    {
        if (Editor is { } editor && _dateActionRequested is { } handler) editor.DateActionRequested -= handler;
        _dateActionRequested = null;
    }
}
