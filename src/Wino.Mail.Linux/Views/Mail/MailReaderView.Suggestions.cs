using Wino.Mail.Controls.Linux.Suggestions;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The row of actions above the message for what the local model is sure it found (Windows MailRenderingPage
/// <c>ReaderSuggestionsBar</c>): Add to calendar, Create task, Copy code, and a close button that hides the row for that
/// message. The ViewModel builds the actions; the row never takes focus and is announced once per message.
/// </summary>
internal sealed partial class MailReaderView
{
    private WinoSuggestionActionRow? _suggestionRow;

    partial void BuildSuggestions()
    {
        var row = _suggestionRow = Bindings.Own(new WinoSuggestionActionRow());
        _suggestionsSlot.SetChild(row.Root);
        row.Invoked += index =>
        {
            if (!IsReleased && index >= 0 && index < ViewModel.ReaderSuggestions.Count)
                ViewModel.InvokeReaderSuggestionCommand.Execute(ViewModel.ReaderSuggestions[index]);
        };
        row.Dismissed += () =>
        {
            if (!IsReleased) ViewModel.DismissReaderSuggestionsCommand.Execute(null);
        };
        Bind.BindCollection(ViewModel.ReaderSuggestions, () => row.SetActions(ViewModel.ReaderSuggestions.Select(static suggestion => (suggestion.Glyph, suggestion.Label)).ToList()));
        Bind.Bind(nameof(MailRenderingPageViewModel.HasReaderSuggestions), static vm => vm.HasReaderSuggestions, _suggestionsSlot.SetVisible);
    }

    partial void InitializeSuggestions()
    {
        // The reader asks the local model once per shown message; the same pass underlines its dates.
        if (_reader is { } reader) reader.AnalyzeForSuggestions = true;

        var viewModel = ViewModel;
        EventHandler<string> announced = (_, text) => RunOnUI(() =>
        {
            if (!IsReleased) _root.Announce(text, Gtk.AccessibleAnnouncementPriority.Medium);
        });
        viewModel.ReaderSuggestionsAnnounced += announced;
        Bindings.Own(new ActionDisposable(() => viewModel.ReaderSuggestionsAnnounced -= announced));
#if DEBUG
        WhenDescribing(() => $"suggestions=[{string.Join(", ", _suggestionRow is { } row ? row.Labels : Array.Empty<string>())}] visible={_suggestionsSlot.GetVisible()}");
#endif
    }

#if DEBUG
    internal WinoSuggestionActionRow? DebugSuggestionRow => _suggestionRow;
#endif
}
