using System.ComponentModel;
using Android.Content;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using CommunityToolkit.Mvvm.Messaging;
using Google.Android.Material.Button;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Android.Views.PersonHub;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using Wino.Mail.Controls.Core.IntelligenceTileBar;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Intelligence;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Core.Domain.Messaging.Client.Shell;
using PopupMenu = AndroidX.AppCompat.Widget.PopupMenu;

namespace Wino.Mail.Android.Views.Mail;

/// <summary>
/// The reader header's extras that the Mac and iOS readers bind: Unsubscribe, the person hub on a tap of the sender or
/// the recipients (<see cref="PersonHubBottomSheet"/>), Copy address on a long press of either (CopyClipboardCommand), and the
/// one Wino Intelligence card (<see cref="ReaderIntelligenceCard"/>). S/MIME indicators stay hidden: the platform capabilities
/// declare no S/MIME on Android.
/// </summary>
public sealed partial class MailReaderFragment
{
    private MaterialButton? _unsubscribe;
    private WinoIntelligenceHeaderPresenter? _intelligence;
    private ReaderIntelligenceCard? _intelligenceCard;
    private readonly List<MailSuggestionViewModel> _observedSuggestions = [];
    private string _summaryError = string.Empty;
    private string _renderedHtml = string.Empty;
    private bool _intelligenceSyncQueued;
    private bool _intelligenceDisposed;

    private void BuildHeaderExtras(View view, Context context, MailRenderingPageViewModel viewModel, IDispatcher dispatcher, IServiceProvider services)
    {
        if (_chips?.Parent is LinearLayout header)
        {
            _unsubscribe = new MaterialButton(context, null, Resource.Attribute.borderlessButtonStyle)
            {
                Text = Translator.Unsubscribe,
                Visibility = ViewStates.Gone
            };
            _unsubscribe.Click += (_, _) => Observe(ViewModel?.UnsubscribeCommand.ExecuteAsync(null));
            header.AddView(_unsubscribe, header.IndexOfChild(_chips),
                new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

            _intelligenceCard = new ReaderIntelligenceCard(context) { Visibility = ViewStates.Gone };
            var cardMargins = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = WinoTokens.Px(context, Resource.Dimension.wino_space_m)
            };
            header.AddView(_intelligenceCard, header.IndexOfChild(_chips) + 1, cardMargins);

            // The To line takes the card's Translate and Summarize at its end while the card has nothing to show.
            if (_recipients is { LayoutParameters: { } recipientsLayout } recipients && header.IndexOfChild(recipients) is var at and >= 0)
            {
                header.RemoveView(recipients);
                var line = new LinearLayout(context) { Orientation = Orientation.Horizontal };
                line.AddView(recipients, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1) { Gravity = GravityFlags.CenterVertical });
                line.AddView(_intelligenceCard.CornerButtons, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                header.AddView(line, at, recipientsLayout);
                recipients.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1) { Gravity = GravityFlags.CenterVertical };
            }
        }

        Bind(viewModel, dispatcher, nameof(MailRenderingPageViewModel.CanUnsubscribe), vm => vm.CanUnsubscribe, canUnsubscribe =>
        {
            if (_unsubscribe is not null) _unsubscribe.Visibility = canUnsubscribe ? ViewStates.Visible : ViewStates.Gone;
        });

        if (view.FindViewById(Resource.Id.reader_sender_row) is { } senderRow)
        {
            senderRow.Clickable = true;
            senderRow.Focusable = true;
            senderRow.Foreground = AndroidX.Core.Content.ContextCompat.GetDrawable(context, Shell.ShellViews.Ripple(context));
            senderRow.Click += (_, _) =>
            {
                if (ViewModel is { } current) PersonHubBottomSheet.Show(this, current.FromAddress, current.FromName, null, current.CurrentMailAccountId);
            };
            senderRow.LongClickable = true;
            senderRow.LongClick += (_, _) => ShowCopyMenu(senderRow, [ViewModel?.FromAddress]);
        }
        if (_recipients is not null)
        {
            _recipients.Clickable = true;
            _recipients.Focusable = true;
            _recipients.Foreground = AndroidX.Core.Content.ContextCompat.GetDrawable(context, Shell.ShellViews.Ripple(context));
            _recipients.Click += (_, _) => ShowRecipientPeople(_recipients);
            _recipients.LongClickable = true;
            _recipients.LongClick += (_, _) =>
            {
                if (ViewModel is not { } current) return;
                ShowCopyMenu(_recipients, current.ToItems.Concat(current.CcItems).Select(static contact => contact.Address).ToArray());
            };
        }

        BuildIntelligence(services);
    }

    /// <summary>"Copy address" for one address, or one entry per address when there are several.</summary>
    private void ShowCopyMenu(View anchor, IReadOnlyList<string?> addresses)
    {
        var distinct = addresses.Where(static address => !string.IsNullOrWhiteSpace(address)).Select(static address => address!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (distinct.Length == 0 || anchor.Context is not { } context) return;
        var popup = new PopupMenu(context, anchor);
        for (int index = 0; index < distinct.Length; index++)
            popup.Menu.Add(0, index, index, distinct.Length == 1 ? Translator.MacOS_Reader_CopyAddress : $"{Translator.MacOS_Reader_CopyAddress}: {distinct[index]}");
        popup.MenuItemClick += (_, args) =>
        {
            if (args.Item?.ItemId is int id && id >= 0 && id < distinct.Length) Observe(ViewModel?.CopyClipboardCommand.ExecuteAsync(distinct[id]));
        };
        popup.Show();
    }

    /// <summary>Opens the person hub for the only recipient, or lets the reader pick one of several.</summary>
    private void ShowRecipientPeople(View anchor)
    {
        if (ViewModel is not { } current || anchor.Context is not { } context) return;
        var people = current.ToItems.Concat(current.CcItems)
            .Where(static contact => !string.IsNullOrWhiteSpace(contact.Address))
            .DistinctBy(static contact => contact.Address.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (people.Length == 0) return;
        var accountId = current.CurrentMailAccountId;
        if (people.Length == 1)
        {
            PersonHubBottomSheet.Show(this, people[0].Address, people[0].Name, people[0].SourceContact, accountId);
            return;
        }
        var popup = new PopupMenu(context, anchor);
        for (int index = 0; index < people.Length; index++)
            popup.Menu.Add(0, index, index, people[index].DisplayName);
        popup.MenuItemClick += (_, args) =>
        {
            if (args.Item?.ItemId is int id && id >= 0 && id < people.Length)
                PersonHubBottomSheet.Show(this, people[id].Address, people[id].Name, people[id].SourceContact, accountId);
        };
        popup.Show();
    }

    // ---- Wino Intelligence ----
    // The shared WinoIntelligenceHeaderPresenter owns the intelligence context and every request; the ViewModel owns the
    // suggestions (Wino Intelligence's stored mail flow actions). Both are merged into the card, as on Windows and the Mac.
    // Failures stay in the card (ReportsErrorsInline).

    private void BuildIntelligence(IServiceProvider services)
    {
        if (_intelligenceCard is not { } card || ViewModel is not { } viewModel) return;
        var presenter = _intelligence = services.GetRequiredService<WinoIntelligenceHeaderPresenter>();
        _intelligenceDisposed = false;
        presenter.OffersLocalCode = true;
        presenter.ReportsErrorsInline = true;
        // The card offers no dismiss, so suggestions dismissed elsewhere show again.
        viewModel.IgnoresSuggestionDismissals = true;

        card.LeadInvoked += (_, _) =>
        {
            if (ViewModel is not { } vm) return;
            if (vm.PrimarySuggestion is { } primary) Observe(vm.InvokeSuggestionActionCommand.ExecuteAsync(primary.PrimaryAction));
            else if (presenter.CanRequestProcessing) Observe(presenter.RequestProcessingCommand.ExecuteAsync(null));
        };
        card.ActionInvoked += (_, action) => Observe(ViewModel?.InvokeSuggestionActionCommand.ExecuteAsync(action));
        card.SummaryRequested += (_, _) =>
        {
            _summaryError = string.Empty;
            Observe(presenter.RequestSummaryCommand.ExecuteAsync(null));
            QueueIntelligenceSync();
        };
        card.SummaryCancelRequested += (_, _) => presenter.CancelSummary();
        card.CopyRequested += (_, text) => Observe(ViewModel?.CopyClipboardCommand.ExecuteAsync(text));
        card.TranslateRequested += (_, _) => Observe(presenter.ShowSelectedTranslationAsync());
        card.TranslationToggleRequested += (_, _) => Observe(presenter.TranslateCommand.ExecuteAsync(null));
        card.TranslationRemoveRequested += (_, _) => Observe(presenter.RemoveTranslationAsync());
        card.TranslationCancelRequested += (_, _) => presenter.CancelTranslation();
        card.SourceLanguageChanged += (_, code) => presenter.SelectedSourceLanguage = code;
        card.TargetLanguageChanged += (_, code) => presenter.SelectedTargetLanguage = code;

        presenter.PropertyChanged += IntelligencePropertyChanged;
        presenter.RerenderRequested += IntelligenceRerenderAsync;
        presenter.SummaryFailed += IntelligenceSummaryFailed;
        viewModel.PropertyChanged += SuggestionStatePropertyChanged;
        viewModel.Suggestions.CollectionChanged += SuggestionsChanged;
        ObserveSuggestions();
        WeakReferenceMessenger.Default.Register<MailReaderFragment, LanguageChanged>(this, static (fragment, _) => fragment._intelligence?.OnLanguageChanged());
        presenter.Attach();
        presenter.ResetContent();
        presenter.BeginMailItem(CurrentItem);
        Bindings.Own(new ActionDisposable(DisposeIntelligence));
#if DEBUG
        DebugCurrent = this;
        _demoCard = null;
#endif
        SyncIntelligence();
    }

    private async Task IntelligenceHtmlRenderedAsync(string html)
    {
        _renderedHtml = html;
        if (_intelligence is not { } presenter || _intelligenceDisposed || ViewModel is not { } viewModel) return;
        try
        {
            await presenter.OnHtmlRendered(html, viewModel.Subject, viewModel.FromAddress, viewModel.CreationDate);
        }
        catch (Exception exception)
        {
            // The intelligence context is optional; a failure never blocks the message body.
            ReportError(exception);
        }
    }

    private void IntelligenceContentCleared()
    {
        _renderedHtml = string.Empty;
        if (_intelligence is { } presenter && !_intelligenceDisposed) presenter.ResetContent();
    }

    /// <summary>The presenter applied or removed a translation: show the translated body, or the original again.</summary>
    private async Task IntelligenceRerenderAsync()
    {
        if (_intelligence is not { } presenter || _intelligenceDisposed || Entry?.Dispatcher is not { } dispatcher) return;
        var original = _renderedHtml;
        var html = presenter.ResolveActiveHtml(original);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await dispatcher.ExecuteOnUIThread(async () =>
        {
            try
            {
                if (_messageReader is not { } reader || _disposed) return;
                if (html == original) await reader.ShowOriginalAsync();
                else await reader.ShowHtmlVariantAsync(html);
                ViewModel?.RefreshFind();
            }
            catch (Exception exception) { ReportError(exception); }
            finally { done.TrySetResult(); }
        });
        await done.Task;
    }

    private void DisposeIntelligence()
    {
        if (_intelligenceDisposed) return;
        _intelligenceDisposed = true;
        WeakReferenceMessenger.Default.Unregister<LanguageChanged>(this);
        if (ViewModel is { } viewModel)
        {
            viewModel.PropertyChanged -= SuggestionStatePropertyChanged;
            viewModel.Suggestions.CollectionChanged -= SuggestionsChanged;
        }
        foreach (var suggestion in _observedSuggestions) suggestion.PropertyChanged -= SuggestionPropertyChanged;
        _observedSuggestions.Clear();
        if (_intelligence is { } presenter)
        {
            presenter.PropertyChanged -= IntelligencePropertyChanged;
            presenter.RerenderRequested -= IntelligenceRerenderAsync;
            presenter.SummaryFailed -= IntelligenceSummaryFailed;
            presenter.Dispose();
        }
        _intelligence = null;
        _intelligenceCard = null;
#if DEBUG
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
#endif
    }

    // LastSummaryError is only set while SummaryFailed runs.
    private void IntelligenceSummaryFailed(Guid requestId)
    {
        var error = _intelligence?.LastSummaryError;
        _summaryError = string.IsNullOrWhiteSpace(error) ? Translator.WinoIntelligence_ActionFailed : error;
        QueueIntelligenceSync();
    }

    private void SuggestionsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
    {
        ObserveSuggestions();
        QueueIntelligenceSync();
    }

    private void ObserveSuggestions()
    {
        foreach (var suggestion in _observedSuggestions) suggestion.PropertyChanged -= SuggestionPropertyChanged;
        _observedSuggestions.Clear();
        if (ViewModel is not { } viewModel) return;
        foreach (var suggestion in viewModel.Suggestions)
        {
            suggestion.PropertyChanged += SuggestionPropertyChanged;
            _observedSuggestions.Add(suggestion);
        }
    }

    private void SuggestionPropertyChanged(object? sender, PropertyChangedEventArgs args) => QueueIntelligenceSync();

    private void SuggestionStatePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(MailRenderingPageViewModel.HasSuggestions) or nameof(MailRenderingPageViewModel.PrimarySuggestion)
            or nameof(MailRenderingPageViewModel.HasExpandedSuggestions) or nameof(MailRenderingPageViewModel.PrimaryActionLabel)
            or nameof(MailRenderingPageViewModel.IsPrimaryActionStatus) or nameof(MailRenderingPageViewModel.IsPrimaryLabelFact)
            or nameof(MailRenderingPageViewModel.PrimaryActionGlyph))
            QueueIntelligenceSync();
    }

    private void IntelligencePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        var name = args.PropertyName;
        _ = Entry?.Dispatcher.ExecuteOnUIThread(() =>
        {
            if (_intelligenceDisposed || _intelligence is not { } presenter || ViewModel is not { } viewModel) return;
            switch (name)
            {
                case nameof(WinoIntelligenceHeaderPresenter.IsVisible):
                case nameof(WinoIntelligenceHeaderPresenter.ContentKey):
                case nameof(WinoIntelligenceHeaderPresenter.ProcessingState):
                    viewModel.SetIntelligenceVisible(IsIntelligenceShown(presenter));
                    break;
                case nameof(WinoIntelligenceHeaderPresenter.VerificationCode):
                    viewModel.SetVerifiedCode(presenter.VerificationCode);
                    break;
            }
            viewModel.IsLeadBesideSummary = IsIntelligenceShown(presenter) && !string.IsNullOrWhiteSpace(BriefingText(presenter));
            QueueIntelligenceSync();
        });
    }

    private void QueueIntelligenceSync()
    {
        if (_intelligenceSyncQueued || _intelligenceCard is not { } card) return;
        _intelligenceSyncQueued = true;
        card.Post(() =>
        {
            _intelligenceSyncQueued = false;
            SyncIntelligence();
        });
    }

    private void SyncIntelligence()
    {
        if (_intelligenceDisposed || _intelligence is not { } presenter || _intelligenceCard is not { } card || ViewModel is not { } vm) return;
        bool visible = IsIntelligenceShown(presenter);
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
            leadLabel,
            vm.PrimaryActionGlyph,
            vm.PrimaryActionTooltip,
            vm.IsPrimaryActionStatus,
            vm.IsPrimaryLabelFact,
            presenter.TranslatedFromLanguage ?? string.Empty,
            presenter.TranslationErrorText ?? string.Empty,
            _summaryError));
    }

#if DEBUG
    /// <summary>The reader on screen, for the debug command <c>intelcard demo|empty|off</c>.</summary>
    internal static MailReaderFragment? DebugCurrent { get; private set; }

    private string? _demoCard;

    private bool IsDemoCard => _demoCard is not null;

    /// <summary>Invented Wino Intelligence state for the card (demo: a summary, labels and the stored actions; empty: nothing to show).</summary>
    internal string SetDemoCard(string kind)
    {
        _demoCard = kind is "demo" or "empty" ? kind : null;
        if (ViewModel is { } viewModel && _intelligence is { } presenter)
        {
            viewModel.SetIntelligenceVisible(IsIntelligenceShown(presenter));
            viewModel.IsLeadBesideSummary = IsIntelligenceShown(presenter) && !string.IsNullOrWhiteSpace(BriefingText(presenter));
        }
        SyncIntelligence();
        return _intelligenceCard?.Dump() ?? "no card";
    }

    internal string DumpCard() => _intelligenceCard?.Dump() ?? "no card";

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
