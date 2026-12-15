namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The suggestion strip of the shown message (Windows MailRenderingPage suggestions): what the on-device model found,
/// above the intelligence header. The ViewModel builds and dismisses the chips; the strip only shows them.
/// </summary>
internal sealed partial class MailReaderView
{
    private MailSuggestionStrip? _suggestions;

    partial void BuildSuggestions()
    {
        var strip = _suggestions = new MailSuggestionStrip(ViewModel.Suggestions, Dispatcher, ReportError,
            action => Observe(ViewModel.InvokeSuggestionActionCommand.ExecuteAsync(action)),
            suggestion => ViewModel.DismissSuggestionCommand.Execute(suggestion),
            () => ViewModel.DismissAllSuggestionsCommand.Execute(null));
        _suggestionSlot.SetChild(strip.Root);
        Bindings.Own(strip);
        // An empty visible slot would still add its bottom margin above the body.
        Bind.Bind(nameof(ViewModel.HasSuggestions), static vm => vm.HasSuggestions, _suggestionSlot.SetVisible);
#if DEBUG
        WhenDescribing(() => "suggestions: " + strip.Describe());
#endif
    }
}
