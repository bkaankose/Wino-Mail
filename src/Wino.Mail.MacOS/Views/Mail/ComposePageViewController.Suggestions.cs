using AppKit;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// The suggestion strip of the draft (Windows ComposePage suggestions), above the body: what the on-device model
/// found in the user's own text. A task or an event picked on a chip is only chosen; the ViewModel creates it after
/// the send.
/// </summary>
public sealed partial class ComposePageViewController
{
    private MailSuggestionStrip? _suggestionStrip;
    private NSView? _suggestionHost;

    private NSView BuildSuggestionStrip()
    {
        var strip = _suggestionStrip = new MailSuggestionStrip();
        strip.ActionInvoked += (_, action) => Observe(ViewModel.InvokeSuggestionActionCommand.ExecuteAsync(action));
        strip.DismissRequested += (_, suggestion) => ViewModel.DismissSuggestionCommand.Execute(suggestion);
        strip.DismissAllRequested += (_, _) => ViewModel.DismissAllSuggestionsCommand.Execute(null);

        var host = _suggestionHost = new NSView { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        WinoLayout.Fill(strip, host, 8, 12, 0, 12);
        return host;
    }

    private void InitializeSuggestions()
    {
        if (_suggestionStrip is not { } strip) return;
        ViewModel.Suggestions.CollectionChanged -= SuggestionsChanged;
        ViewModel.Suggestions.CollectionChanged += SuggestionsChanged;
        strip.Source = ViewModel.Suggestions;
        UpdateSuggestionHost();
    }

    private void SuggestionsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (NSThread.IsMain) UpdateSuggestionHost();
        else NSApplication.SharedApplication.BeginInvokeOnMainThread(UpdateSuggestionHost);
    }

    private void UpdateSuggestionHost()
    {
        if (_suggestionHost is { } host) host.Hidden = ViewModel.Suggestions.Count == 0;
    }

    private void SuggestionsDispose()
    {
        ViewModel.Suggestions.CollectionChanged -= SuggestionsChanged;
        if (_suggestionStrip is { } strip) strip.Source = null;
    }
}
