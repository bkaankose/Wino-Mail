using System.Collections.Specialized;
using System.ComponentModel;
using AppKit;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using Wino.Mail.Controls.Core.IntelligenceTileBar;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Intelligence;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// The reader's one Wino Intelligence card (Windows MailRenderingPage with the compact WinoIntelligenceHeader). The shared
/// <see cref="WinoIntelligenceHeaderPresenter"/> owns the intelligence context, the snapshot and every request; the
/// ViewModel owns the suggestions (Wino Intelligence's stored actions first, then the device's). This partial merges
/// both into <see cref="ReaderIntelligenceCard"/>, routes its actions back and renders the translated body when the
/// presenter asks for it. Failures stay in the card (<see cref="WinoIntelligenceHeaderPresenter.ReportsErrorsInline"/>).
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private WinoIntelligenceHeaderPresenter? _intelligence;
    private ReaderIntelligenceCard? _intelligenceCard;
    private readonly List<MailSuggestionViewModel> _observedSuggestions = [];
    private string _summaryError = string.Empty;
    private bool _intelligenceSyncQueued;
    private bool _intelligenceDisposed;

    private ReaderIntelligenceCard IntelligenceCard => _intelligenceCard ??= new ReaderIntelligenceCard();

    /// <summary>The To line with the card's Translate and Summarize buttons at its end, used while the card has nothing to show.</summary>
    private NSView WithIntelligenceCorner(NSView recipientRows)
    {
        var corner = IntelligenceCard.CornerButtons;
        recipientRows.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        var line = WinoLayout.HStack(6, recipientRows, corner);
        line.Alignment = NSLayoutAttribute.Top;
        line.Distribution = NSStackViewDistribution.Fill;
        line.DetachesHiddenViews = true;
        line.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);
        return line;
    }

    private partial void BuildIntelligenceHeader(NSView host)
    {
        var presenter = _services.GetRequiredService<WinoIntelligenceHeaderPresenter>();
        // The device's verified code joins the suggestions, where it replaces a chip that read the same digits differently.
        presenter.OffersLocalCode = true;
        presenter.ReportsErrorsInline = true;
        // The card offers no dismiss, so suggestions dismissed elsewhere show again.
        ViewModel.IgnoresSuggestionDismissals = true;
        var card = IntelligenceCard;
        WinoLayout.Fill(card, host);
        _intelligence = presenter;

        card.LeadInvoked += (_, _) =>
        {
            if (ViewModel.PrimarySuggestion is { } primary) Observe(ViewModel.InvokeSuggestionActionCommand.ExecuteAsync(primary.PrimaryAction));
            else if (presenter.CanRequestProcessing) Observe(presenter.RequestProcessingCommand.ExecuteAsync(null));
        };
        card.ActionInvoked += (_, action) => Observe(ViewModel.InvokeSuggestionActionCommand.ExecuteAsync(action));
        card.SummaryRequested += (_, _) =>
        {
            _summaryError = string.Empty;
            Observe(presenter.RequestSummaryCommand.ExecuteAsync(null));
            QueueIntelligenceSync();
        };
        card.SummaryCancelRequested += (_, _) => presenter.CancelSummary();
        card.DeviceLineRemakeRequested += (_, _) => Observe(presenter.RemakeDeviceSummaryCommand.ExecuteAsync(null));
        card.DeviceLineReportRequested += (_, _) => Observe(presenter.ReportDeviceSummaryCommand.ExecuteAsync(null));
        card.CopyRequested += (_, text) => Observe(ViewModel.CopyClipboardCommand.ExecuteAsync(text));
        card.TranslateRequested += (_, _) => Observe(presenter.ShowSelectedTranslationAsync());
        card.TranslationToggleRequested += (_, _) => Observe(presenter.TranslateCommand.ExecuteAsync(null));
        card.TranslationRemoveRequested += (_, _) => Observe(presenter.RemoveTranslationAsync());
        card.TranslationCancelRequested += (_, _) => presenter.CancelTranslation();
        card.SourceLanguageChanged += (_, code) => presenter.SelectedSourceLanguage = code;
        card.TargetLanguageChanged += (_, code) => presenter.SelectedTargetLanguage = code;

        presenter.PropertyChanged += IntelligencePropertyChanged;
        presenter.RerenderRequested += IntelligenceRerenderAsync;
        presenter.SummaryFailed += IntelligenceSummaryFailed;
        WeakReferenceMessenger.Default.Register<MailRenderingPageViewController, LanguageChanged>(this, static (controller, _) => controller._intelligence?.OnLanguageChanged());

        SyncIntelligenceCard();
#if DEBUG
        RegisterIntelligenceDebugCommands();
#endif
    }

    /// <summary>Follows the ViewModel's suggestions; called once the page's bindings exist.</summary>
    private void InitializeSuggestions()
    {
        ViewModel.PropertyChanged += SuggestionStatePropertyChanged;
        ViewModel.Suggestions.CollectionChanged += SuggestionsChanged;
        ObserveSuggestions();
        QueueIntelligenceSync();
    }

    private void SuggestionsDispose()
    {
        ViewModel.PropertyChanged -= SuggestionStatePropertyChanged;
        ViewModel.Suggestions.CollectionChanged -= SuggestionsChanged;
        foreach (var suggestion in _observedSuggestions) suggestion.PropertyChanged -= SuggestionPropertyChanged;
        _observedSuggestions.Clear();
    }

    private void SuggestionsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        ObserveSuggestions();
        QueueIntelligenceSync();
    }

    private void ObserveSuggestions()
    {
        foreach (var suggestion in _observedSuggestions) suggestion.PropertyChanged -= SuggestionPropertyChanged;
        _observedSuggestions.Clear();
        foreach (var suggestion in ViewModel.Suggestions)
        {
            suggestion.PropertyChanged += SuggestionPropertyChanged;
            _observedSuggestions.Add(suggestion);
        }
    }

    private void SuggestionPropertyChanged(object? sender, PropertyChangedEventArgs args) => QueueIntelligenceSync();

    private void SuggestionStatePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ViewModel.HasSuggestions) or nameof(ViewModel.PrimarySuggestion) or nameof(ViewModel.HasExpandedSuggestions)
            or nameof(ViewModel.PrimaryActionLabel) or nameof(ViewModel.IsPrimaryActionStatus) or nameof(ViewModel.IsPrimaryLabelFact) or nameof(ViewModel.PrimaryActionGlyph))
            QueueIntelligenceSync();
    }

    private partial Task<string> ResolveActiveHtmlAsync(string html)
        => Task.FromResult(_intelligence is { } presenter && !_intelligenceDisposed ? presenter.ResolveActiveHtml(html) : html);

    private partial void IntelligenceBeginItem(MailItemViewModel? item)
    {
        if (_intelligence is not { } presenter || _intelligenceDisposed) return;
        presenter.Attach();
        // Everything after this point belongs to the new message, like the Windows reader's re-entry
        // (BeginMailItem also clears the previous context).
        presenter.ResetContent();
        presenter.BeginMailItem(item);
        _summaryError = string.Empty;
#if DEBUG
        _demoCard = null;
#endif
    }

    private partial Task IntelligenceHtmlRendered(string html)
        => _intelligence is { } presenter && !_intelligenceDisposed ? LoadIntelligenceContextAsync(presenter, html) : Task.CompletedTask;

    private async Task LoadIntelligenceContextAsync(WinoIntelligenceHeaderPresenter presenter, string html)
    {
        try
        {
            await presenter.OnHtmlRendered(html, ViewModel.Subject, ViewModel.FromAddress, ViewModel.CreationDate, ViewModel.IsSmimeEncrypted);
        }
        catch (Exception exception)
        {
            // The intelligence context is optional; a failure never blocks the message body.
            ReportError(exception);
        }
    }

    private partial void IntelligenceContentCleared()
    {
        if (_intelligence is { } presenter && !_intelligenceDisposed) presenter.ResetContent();
    }

    private partial void IntelligenceDispose()
    {
        if (_intelligenceDisposed) return;
        _intelligenceDisposed = true;
        WeakReferenceMessenger.Default.Unregister<LanguageChanged>(this);
        if (_intelligence is { } presenter)
        {
            presenter.PropertyChanged -= IntelligencePropertyChanged;
            presenter.RerenderRequested -= IntelligenceRerenderAsync;
            presenter.SummaryFailed -= IntelligenceSummaryFailed;
            presenter.Dispose();
        }
    }

    // LastSummaryError is only set while SummaryFailed runs.
    private void IntelligenceSummaryFailed(Guid requestId)
    {
        var error = _intelligence?.LastSummaryError;
        _summaryError = string.IsNullOrWhiteSpace(error) ? Wino.Core.Domain.Translator.WinoIntelligence_ActionFailed : error;
        QueueIntelligenceSync();
    }

    private void IntelligencePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        var name = args.PropertyName;
        _ = Dispatcher.ExecuteOnUIThread(() =>
        {
            if (_intelligenceDisposed || _intelligence is not { } presenter || Bindings.IsDisposed) return;
            switch (name)
            {
                case nameof(WinoIntelligenceHeaderPresenter.IsVisible):
                case nameof(WinoIntelligenceHeaderPresenter.ContentKey):
                case nameof(WinoIntelligenceHeaderPresenter.ProcessingState):
                    ViewModel.SetIntelligenceVisible(IsIntelligenceShown(presenter));
                    break;
                case nameof(WinoIntelligenceHeaderPresenter.VerificationCode):
                    ViewModel.SetVerifiedCode(presenter.VerificationCode);
                    break;
            }
            ViewModel.IsLeadBesideSummary = presenter.DeviceSummaryText.Length > 0
                || (IsIntelligenceShown(presenter) && !string.IsNullOrWhiteSpace(BriefingText(presenter)));
            QueueIntelligenceSync();
        });
    }

    /// <summary>The presenter applied or removed a translation: render the active body again.</summary>
    private async Task IntelligenceRerenderAsync()
    {
        Task render = Task.CompletedTask;
        await Dispatcher.ExecuteOnUIThread(() => render = RenderActiveContentAsync());
        await render;
    }

    private void QueueIntelligenceSync()
    {
        if (_intelligenceSyncQueued) return;
        _intelligenceSyncQueued = true;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            _intelligenceSyncQueued = false;
            SyncIntelligenceCard();
        });
    }

    private void SyncIntelligenceCard()
    {
        if (_intelligenceDisposed || _intelligence is not { } presenter || _intelligenceCard is not { } card || Bindings.IsDisposed) return;
        var vm = ViewModel;
        var visible = IsIntelligenceShown(presenter);
        var tiles = Tiles(presenter);
        // One fact, one control: the lead button already offers the action, so the action and copy labels leave the row.
        if (vm.HasSuggestions) tiles = [.. tiles.Where(static tile => !MailIntelligenceTileFactory.IsActionTile(tile))];
        var header = new WinoIntelligenceHeaderState(
            presenter.ContentKey ?? string.Empty,
            ProcessingState(presenter),
            presenter.IsSummaryAvailable || IsDemoCard,
            presenter.IsTranslateAvailable || IsDemoCard,
            presenter.IsProcessingAvailable || IsDemoCard,
            BriefingText(presenter),
            string.Empty,
            string.Empty,
            presenter.VerificationCode ?? string.Empty,
            tiles,
            presenter.SummaryText ?? string.Empty,
            presenter.SummaryState,
            presenter.TranslationLanguages,
            presenter.SelectedSourceLanguage ?? string.Empty,
            presenter.SelectedTargetLanguage ?? string.Empty,
            presenter.IsTranslationBusy,
            presenter.HasTranslationResult,
            presenter.IsTranslationApplied,
            presenter.TranslationStatusText ?? string.Empty);
        var leadLabel = vm.IsPrimaryLabelFact ? $"{vm.PrimaryLineKind}  {vm.PrimaryLineValue}" : vm.PrimaryActionLabel;
        card.Update(new ReaderIntelligenceCardState(
            header,
            visible,
            [.. vm.Suggestions],
            vm.HasExpandedSuggestions,
            leadLabel,
            vm.PrimaryActionGlyph,
            vm.PrimaryActionTooltip,
            vm.IsPrimaryActionStatus,
            vm.IsPrimaryLabelFact,
            presenter.TranslatedFromLanguage ?? string.Empty,
            presenter.TranslationErrorText ?? string.Empty,
            _summaryError)
        {
            DeviceLineText = presenter.DeviceSummaryText,
            IsDeviceLineBusy = presenter.IsDeviceSummaryBusy,
            DeviceLineSource = presenter.DeviceSummarySourceText
        });
        _intelligenceHost.Hidden = !card.HasContent;
    }

#if DEBUG
    /// <summary>Debug bridge <c>intel-card demo|empty|off</c>: invented Wino Intelligence state for the card, for checks without a subscription.</summary>
    private string? _demoCard;

    private bool IsDemoCard => _demoCard is not null;

    private bool IsIntelligenceShown(WinoIntelligenceHeaderPresenter presenter) => IsDemoCard || presenter.IsVisible;

    private string BriefingText(WinoIntelligenceHeaderPresenter presenter)
        => _demoCard == "demo" ? "Emma folded everyone's notes into one plan: the mobile release moves to May, with two weeks kept free for polish before launch." : presenter.BriefingFactText ?? string.Empty;

    private IReadOnlyList<WinoIntelligenceTile> Tiles(WinoIntelligenceHeaderPresenter presenter)
        => _demoCard == "demo"
            ? MailIntelligenceTileFactory.Create(new Wino.Core.Domain.Models.Intelligence.MailIntelligenceMetadata("demo", ["Action", "Finance", "Travel"], "high", true))
            : presenter.IntelligenceTiles ?? [];

    private WinoIntelligenceProcessingState ProcessingState(WinoIntelligenceHeaderPresenter presenter)
        => IsDemoCard ? WinoIntelligenceProcessingState.Processed : presenter.ProcessingState;
#else
    private static bool IsDemoCard => false;

    private static bool IsIntelligenceShown(WinoIntelligenceHeaderPresenter presenter) => presenter.IsVisible;

    private static string BriefingText(WinoIntelligenceHeaderPresenter presenter) => presenter.BriefingFactText ?? string.Empty;

    private static IReadOnlyList<WinoIntelligenceTile> Tiles(WinoIntelligenceHeaderPresenter presenter) => presenter.IntelligenceTiles ?? [];

    private static WinoIntelligenceProcessingState ProcessingState(WinoIntelligenceHeaderPresenter presenter) => presenter.ProcessingState;
#endif
}
