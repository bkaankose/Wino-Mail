using System;
using Wino.Mail.ViewModels.Suggestions;

namespace Wino.Mail.WinUI.Views.Mail;

public sealed partial class ComposePage
{
    private void Suggestions_ActionInvoked(object? sender, MailSuggestionAction action)
        => ViewModel.InvokeSuggestionActionCommand.Execute(action);

    private void Suggestions_DismissRequested(object? sender, MailSuggestionViewModel suggestion)
        => ViewModel.DismissSuggestionCommand.Execute(suggestion);

    private void Suggestions_DismissAllRequested(object? sender, EventArgs e)
        => ViewModel.DismissAllSuggestionsCommand.Execute(null);
}
