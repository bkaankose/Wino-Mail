namespace Wino.Mail.Linux.Views.Mail.Compose;

/// <summary>
/// The suggestion strip of the draft (Windows ComposePage suggestions), above the body: what the on-device model found
/// in the user's own text. A task or an event picked on a chip is only chosen; the ViewModel creates it after the send.
/// </summary>
internal sealed partial class ComposeView
{
    private MailSuggestionStrip? _mailSuggestions;

    partial void InitializeMailSuggestions()
    {
        if (_mailSuggestions is not null) return;
        var strip = _mailSuggestions = new MailSuggestionStrip(ViewModel.Suggestions, Dispatcher, ReportError,
            action => Observe(ViewModel.InvokeSuggestionActionCommand.ExecuteAsync(action)),
            suggestion => ViewModel.DismissSuggestionCommand.Execute(suggestion),
            () => ViewModel.DismissAllSuggestionsCommand.Execute(null));
        MailSuggestionSlot.SetChild(strip.Root);
        Bind.Bind(nameof(ViewModel.HasSuggestions), static vm => vm.HasSuggestions, MailSuggestionSlot.SetVisible);
    }

    partial void DeactivateMailSuggestions()
    {
        if (_mailSuggestions is not { } strip) return;
        _mailSuggestions = null;
        MailSuggestionSlot.SetChild(null);
        strip.Dispose();
    }
}
