using System.Collections.Specialized;
using AppKit;
using Wino.Core.Domain;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.MacOS.Views.Suggestions;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// The reader's suggestion row (Windows MailRenderingPage ReaderSuggestionsBar): what the local model is sure it found
/// in the shown message, as buttons (a meeting to add, a deadline to track, a code to copy), and a cross that hides
/// the row for this message. Nothing is created until a button is clicked. The row never takes focus; VoiceOver hears
/// it once per message.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private readonly NSStackView _readerSuggestionsHost = WinoLayout.HStack(8);
    private readonly NSStackView _readerSuggestionButtons = WinoLayout.HStack(8);
    private bool _readerSuggestionsBound;

    private NSView BuildReaderSuggestionsRow()
    {
        var sparkle = WinoStyle.SymbolView("sparkles", null, 13, WinoStyle.SecondaryText);
        sparkle.AccessibilityElement = false;

        var dismiss = new NSButton
        {
            Bordered = false,
            Title = string.Empty,
            Image = WinoStyle.Symbol("xmark", Translator.ReaderSuggestion_Dismiss, 10, NSFontWeight.Semibold),
            ImagePosition = NSCellImagePosition.ImageOnly,
            ContentTintColor = WinoStyle.SecondaryText,
            ToolTip = Translator.ReaderSuggestion_Dismiss,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(dismiss, Translator.ReaderSuggestion_Dismiss);
        WinoLayout.Size(dismiss, 24, 24);
        dismiss.Activated += (_, _) => ViewModel.DismissReaderSuggestionsCommand.Execute(null);

        _readerSuggestionButtons.Alignment = NSLayoutAttribute.CenterY;
        _readerSuggestionButtons.SetClippingResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        _readerSuggestionsHost.Alignment = NSLayoutAttribute.CenterY;
        foreach (var view in new NSView[] { sparkle, _readerSuggestionButtons, WinoLayout.Spacer(), dismiss })
            _readerSuggestionsHost.AddArrangedSubview(view);

#if DEBUG
        MacDebugBridge.Register("reader-suggestions", args => ReaderDebugAsync(() =>
        {
            if (args.Length > 0 && args[0] == "dismiss") ViewModel.DismissReaderSuggestionsCommand.Execute(null);
            return DescribeReaderSuggestions();
        }));
#endif
        WinoAccessibility.Label(_readerSuggestionsHost, Translator.ReaderSuggestion_Header);
        _readerSuggestionsHost.AccessibilityRole = NSAccessibilityRoles.GroupRole;
        _readerSuggestionsHost.Hidden = true;
        return _readerSuggestionsHost;
    }

    private void InitializeReaderSuggestions()
    {
        if (_readerSuggestionsBound) return;
        _readerSuggestionsBound = true;

        NotifyCollectionChangedEventHandler changed = (_, _) => RebuildReaderSuggestions();
        EventHandler<string> announced = (_, text) => SuggestionPresenter.Announce(View, text);
        ViewModel.ReaderSuggestions.CollectionChanged += changed;
        ViewModel.ReaderSuggestionsAnnounced += announced;
        Bindings.Own(new ActionDisposable(() =>
        {
            ViewModel.ReaderSuggestions.CollectionChanged -= changed;
            ViewModel.ReaderSuggestionsAnnounced -= announced;
        }));
        RebuildReaderSuggestions();
    }

    private void RebuildReaderSuggestions()
    {
        foreach (var view in _readerSuggestionButtons.ArrangedSubviews)
        {
            _readerSuggestionButtons.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
            view.Dispose();
        }

        foreach (var suggestion in ViewModel.ReaderSuggestions)
        {
            var button = new NSButton
            {
                Title = suggestion.Label,
                Image = WinoIcons.Image(suggestion.Glyph, 14),
                ImagePosition = NSCellImagePosition.ImageLeading,
                BezelStyle = NSBezelStyle.Push,
                ToolTip = suggestion.Label,
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            button.Cell.LineBreakMode = NSLineBreakMode.TruncatingTail;
            button.WidthAnchor.ConstraintLessThanOrEqualTo(340).Active = true;
            button.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            WinoAccessibility.Label(button, suggestion.Label);
            var item = suggestion;
            button.Activated += (_, _) => Observe(ViewModel.InvokeReaderSuggestionCommand.ExecuteAsync(item));
            _readerSuggestionButtons.AddArrangedSubview(button);
        }

        _readerSuggestionsHost.Hidden = ViewModel.ReaderSuggestions.Count == 0;
    }

    /// <summary>The row's labels, for the debug bridge.</summary>
    internal string DescribeReaderSuggestions()
        => _readerSuggestionsHost.Hidden ? "hidden" : string.Join(" | ", ViewModel.ReaderSuggestions.Select(static item => $"{item.Kind}: {item.Label}"));
}
