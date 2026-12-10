using Wino.Mail.Controls.Linux.ToDo;
using Wino.Mail.Linux.Views.Common;
using Wino.Mail.ViewModels;

namespace Wino.Mail.Linux.Views.ToDo;

/// <summary>
/// What the local model read in the quick add text (due date and time, repeat, importance), shown on one line under the
/// entry (Windows ToDoPage <c>QuickAddSuggestionPresenter</c>). The space is kept while the composer is expanded, so the
/// line never moves the list or the Add button.
/// </summary>
internal sealed partial class ToDoPageView
{
    private SuggestionPresenter? _quickAddSuggestions;

    internal SuggestionPresenter? QuickAddSuggestions => _quickAddSuggestions;

    partial void BuildQuickAddSuggestions(WinoQuickAdd quickAdd)
    {
        var presenter = _quickAddSuggestions = Bindings.Own(new SuggestionPresenter("todo", ViewModel.QuickAddSuggestions, quickAdd.Entry, Dispatcher, ReportError));
        quickAdd.DetailSlot.SetChild(presenter.Root);
        Bind.Bind(nameof(ToDoPageViewModel.IsComposerExpanded), static vm => vm.IsComposerExpanded, expanded => presenter.ReserveSpace = expanded);
    }
}
