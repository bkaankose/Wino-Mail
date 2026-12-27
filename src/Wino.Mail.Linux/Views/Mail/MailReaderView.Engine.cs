using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Reader;
using Wino.Editor;
using Wino.Mail.Linux.Rendering;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Collections;
using Wino.Presentation.Linux;
using Wino.Services.Models.Reader;
using Wino.Tuval;
using Wino.Tuval.Accessibility;
using Wino.Tuval.Policy;
using Wino.Tuval.Theme;
#if DEBUG
using Wino.Mail.Linux.Infrastructure.Diagnostics;
#endif

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The body through the native mail renderer (macOS <c>MailRenderingPageViewController.Engine</c>): the ViewModel hands
/// the parsed message to <see cref="IMailMessageReader.RenderAsync"/>, the shared <see cref="EngineMailMessageReader"/>
/// shows it in the view's <see cref="Tuval.Gtk.MailView"/>, and this part keeps the presentation (theme, high contrast,
/// typography), links, the accessible context, insights and trackers.
/// </summary>
internal sealed partial class MailReaderView : IMailMessageReader
{
    private MailEngineHost EngineHost => _provider.GetRequiredService<MailEngineHost>();

    private LinuxEngineSystemSettings SystemSettings => _provider.GetRequiredService<LinuxEngineSystemSettings>();

    // Read by the engine's worker while the reply rows are made.
    private Guid? _replyAccountId;

    private void InitializeEngine()
    {
        if (_reader is not null) return;
        var viewModel = ViewModel;
        var reader = _reader = new EngineMailMessageReader(_mailView, EngineHost, _presentation, viewModel.SecureMimeContextFactory,
            () => viewModel.ShouldStripLinkTrackingParameters);
        var bubbles = AdwaitaReplyBubbles.Create(reader, SystemSettings, viewModel.PreferencesService, Dispatcher,
            _provider.GetRequiredService<StoredReplyPictures>().CreateLoader(() => _replyAccountId, Dispatcher));
        bubbles.StartWatching();
        Bindings.Own(new ActionDisposable(bubbles.StopWatching));
        WinoA11y.Description(_mailView.FocusWidget, Translator.Reader_MessageBodyAutomationHelpText);
        UpdateAccessibleMailContext(string.Empty);

        EventHandler<LinkEventArgs> activated = (_, args) => Observe(OpenLinkAsync(args));
        EventHandler<LinkHoverEventArgs> hovered = (_, args) => ShowHoveredLink(args);
        EventHandler<MailReaderInsights> insights = (_, value) => RunOnUI(() =>
        {
            if (IsReleased) return;
            ViewModel.ShowInsights(value);
            _intelligence?.SetReaderInsights(value);
        });
        EventHandler<MailTrackerReport> trackers = (_, report) => RunOnUI(() =>
        {
            if (!IsReleased) ViewModel.ShowTrackers(report);
        });
        EventHandler settingsChanged = (_, _) =>
        {
            bubbles.Apply();
            ApplyReaderPresentation();
        };
        _mailView.LinkActivated += activated;
        _mailView.LinkHoverChanged += hovered;
        reader.InsightsChanged += insights;
        reader.TrackersChanged += trackers;
        var systemSettings = SystemSettings;
        systemSettings.Changed += settingsChanged;
        Bindings.Own(new ActionDisposable(() =>
        {
            _mailView.LinkActivated -= activated;
            _mailView.LinkHoverChanged -= hovered;
            reader.InsightsChanged -= insights;
            reader.TrackersChanged -= trackers;
            systemSettings.Changed -= settingsChanged;
        }));

        // The engine drops what it decoded for this view while no window shows it (a hidden or closed window).
        Bindings.Own(GtkSignals.Connect<Gtk.Widget>(h => _root.OnUnmap += h, h => _root.OnUnmap -= h, (_, _) =>
        {
            if (!IsReleased) EngineHost.Trim(MemoryTrimLevel.Low);
        }));

        InitializeContextMenu();
        reader.Attach();
        viewModel.MessageReader = this;
        Bindings.Own(new ActionDisposable(() =>
        {
            if (ReferenceEquals(viewModel.MessageReader, this)) viewModel.MessageReader = null;
        }));
    }

    private async Task ReleaseEngineAsync()
    {
        if (_reader is not { } reader) return;
        _reader = null;
        _currentHtml = string.Empty;
        _linkTarget?.Clear();
        if (ReferenceEquals(ViewModel.MessageReader, this)) ViewModel.MessageReader = null;
        try
        {
            await reader.ClearAsync();
            reader.Detach();
        }
        catch (Exception exception) { ReportError(exception); }
        EngineHost.Trim(MemoryTrimLevel.Low);
    }

    private void ApplyReaderPresentation()
    {
        if (IsReleased) return;
        var viewModel = ViewModel;
        _presentation.IsDark = viewModel.IsDarkWebviewRenderer;
        _presentation.Method = viewModel.ReaderDarkModeMethod == MailDarkModeMethod.Inverted ? DarkModeMethod.Inverted : DarkModeMethod.Adaptive;
        _presentation.IsHighContrast = SystemSettings.IsHighContrast;
        _presentation.SetTypography(viewModel.PreferencesService.ReaderFont, viewModel.PreferencesService.ReaderFontSize);
        _presentation.TextScale = LinuxEngineSystemSettings.TextScale;
        _presentation.ApplyTo(_mailView);
    }

    async Task<MailRenderModel> IMailMessageReader.RenderAsync(MailMessageRenderRequest request, CancellationToken cancellationToken)
    {
        if (_reader is not { } reader || IsReleased) throw new OperationCanceledException();
#if DEBUG
        ReaderRenderTiming.RenderCalled();
#endif
        foreach (var reset in _rendering) reset();
        ApplyReaderPresentation();
        UpdateAccessibleMailContext(string.Empty);
        _replyAccountId = request.AccountId;

        // Read before the load starts: the engine's worker owns the message until the load ends.
        _currentHtml = EngineMailMessageReader.GetBodyHtml(request.Message);
        var rendered = NotifyRendered(_currentHtml);
        reader.IsReaderView = ViewModel.IsReaderViewEnabled;
        var render = reader.RenderAsync(request, cancellationToken);
#if DEBUG
        Observe(ReaderRenderTiming.WatchPaintAsync(_mailView, render));
#endif
        var model = await render;
        if (IsReleased) return model;
        UpdateAccessibleMailContext(model.AccessibleText);
        foreach (var shown in _contentShown) shown();
        await rendered;

        // An encrypted message has no readable body until the engine decrypted it.
        if (_currentHtml.Length == 0 && !IsReleased && reader.GetLoadedBodyHtml() is { Length: > 0 } resolved)
        {
            _currentHtml = resolved;
            await NotifyRendered(resolved);
        }
        return model;
    }

    string IMailMessageReader.GetCurrentMessageText()
        => _reader is { } reader && !IsReleased ? reader.GetCurrentMessageText() : string.Empty;

    Task IMailMessageReader.ClearAsync()
    {
        foreach (var reset in _rendering) reset();
        foreach (var cleared in _cleared) cleared();
        _currentHtml = string.Empty;
        return _reader is { } reader && !IsReleased ? reader.ClearAsync() : Task.CompletedTask;
    }

    private Task NotifyRendered(string html)
        => _rendered.Count == 0 ? Task.CompletedTask : Task.WhenAll(_rendered.Select(apply => apply(html)));

    /// <summary>Shows the translation while one is applied, else the message itself.</summary>
    private async Task RenderActiveContentAsync()
    {
        if (_reader is not { HasMessage: true } reader || IsReleased) return;
        var html = ResolveActiveHtml is { } resolve ? await resolve(_currentHtml) : _currentHtml;
        if (IsReleased || !ReferenceEquals(_reader, reader)) return;
        if (string.Equals(html, _currentHtml, StringComparison.Ordinal)) await reader.ShowOriginalAsync();
        else await reader.ShowHtmlVariantAsync(html);
        if (IsReleased) return;
        foreach (var shown in _contentShown) shown();
    }

    /// <summary>The reader view toggle lays the shown message out again in the other mode.</summary>
    private void ApplyReaderView()
    {
        if (_reader is not { } reader || IsReleased) return;
        reader.IsReaderView = ViewModel.IsReaderViewEnabled;
        foreach (var shown in _contentShown) shown();
    }

    private void UpdateAccessibleMailContext(string accessibleText)
    {
        var viewModel = ViewModel;
        _mailView.AccessibilityContext = new AccessibilityContext
        {
            Subject = string.IsNullOrWhiteSpace(viewModel.Subject) ? Translator.MailItemNoSubject : viewModel.Subject,
            Sender = FormatSender(),
            Date = MailRowPresentation.FormatReaderDate(viewModel.CreationDate, viewModel.PreferencesService.MailTimeFormatPreference),
            BodyName = Translator.Reader_MessageBodyAutomationName,
            PlainTextFallbackName = Translator.Reader_PlainTextFallbackAutomationName,
            TrimmedContentName = Translator.Reader_EarlierMessagesButtonName,
            FallbackText = accessibleText
        };
    }

    private string FormatSender()
    {
        var name = ViewModel.FromName;
        var address = ViewModel.FromAddress;
        return string.IsNullOrWhiteSpace(name) ? address : string.IsNullOrWhiteSpace(address) ? name : $"{name} <{address}>";
    }

    private async Task OpenLinkAsync(LinkEventArgs args)
    {
        if (IsReleased || CreateResolvedLink(args.Link, args.Text) is not { } link) return;
        _linkTarget?.Clear();
        (await ViewModel.OpenLinkAsync(link)).ThrowIfNotSucceeded();
    }

    private static ResolvedMailLink? CreateResolvedLink(ResolvedLink link, string? text)
    {
        switch (link.Kind)
        {
            case LinkKind.Web:
                if (!Uri.TryCreate(link.Effective, UriKind.Absolute, out var address)) return null;
                var original = !string.Equals(link.Original, link.Effective, StringComparison.Ordinal)
                    && Uri.TryCreate(link.Original, UriKind.Absolute, out var originalAddress) ? originalAddress : null;
                return new ResolvedMailLink(address, text, link.RemovedTrackingParameters, original);
            case LinkKind.Mailto:
            case LinkKind.Tel:
                return Uri.TryCreate(link.Original, UriKind.Absolute, out var protocolAddress) ? new ResolvedMailLink(protocolAddress, text) : null;
            default:
                return null;
        }
    }

    private void ShowHoveredLink(LinkHoverEventArgs args)
    {
        if (IsReleased || _linkTarget is not { } bar) return;
        if (args.Link is not { Kind: not LinkKind.Blocked } link)
        {
            bar.Clear();
            return;
        }
        var safeTarget = link.Protection == LinkProtection.OutlookSafeLinks && link.RedirectTarget is { Length: > 0 } target ? target : null;
        var mismatch = args.TextMismatch is { } textMismatch
            ? string.Format(CultureInfo.CurrentCulture, Translator.Reader_LinkTextMismatchFormat, textMismatch.TextHost, textMismatch.TargetHost)
            : string.Empty;
        bar.Show(new RendererLinkHoverEventArgs(link.Kind == LinkKind.Web ? link.Effective : link.Original, safeTarget), mismatch);
    }
}
