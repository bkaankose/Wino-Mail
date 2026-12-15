namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// The suggestion strip of the shown message (Windows MailRenderingPage suggestions): what the on-device model found,
/// above the intelligence header. The ViewModel builds and dismisses the chips; the strip only shows them.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private MailSuggestionStrip? _suggestionStrip;

    private MailSuggestionStrip BuildSuggestionStrip()
    {
        var strip = _suggestionStrip = new MailSuggestionStrip();
        strip.ActionInvoked += (_, action) => Observe(ViewModel.InvokeSuggestionActionCommand.ExecuteAsync(action));
        strip.DismissRequested += (_, suggestion) => ViewModel.DismissSuggestionCommand.Execute(suggestion);
        strip.DismissAllRequested += (_, _) => ViewModel.DismissAllSuggestionsCommand.Execute(null);
        return strip;
    }

    private void InitializeSuggestions()
    {
        if (_suggestionStrip is { } strip) strip.Source = ViewModel.Suggestions;
    }

    private void SuggestionsDispose()
    {
        if (_suggestionStrip is { } strip) strip.Source = null;
    }
}
