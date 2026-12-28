using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using MimeKit.Cryptography;
using MimeKit.Text;
using Serilog;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.ViewModels;
using Wino.Tuval;
using Wino.Tuval.Mime;
using Wino.Tuval.Policy;
using Wino.Tuval.Primitives;
using Wino.Tuval.Selection;
using Wino.Services.Extensions;
using Wino.Services.Models.Reader;
using DomainBlockedResourceReason = Wino.Core.Domain.Enums.BlockedResourceReason;
using DomainRemoteContentMode = Wino.Core.Domain.Enums.RemoteContentMode;

namespace Wino.Mail.Rendering;

/// <summary>
/// Shows a parsed message in an <see cref="IMailView"/> and reports what the reader page needs from it.
/// </summary>
public sealed partial class EngineMailMessageReader : IMailMessageReader, IMailMessageFinder
{
    private static readonly TimeSpan FirstFrameTimeout = TimeSpan.FromMilliseconds(750);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IMailView _view;
    private readonly MailEngineHost _engineHost;
    private readonly EngineReaderPresentation _presentation;
    private readonly Func<SecureMimeContext> _secureMimeContextFactory;
    private readonly Func<bool> _shouldStripTrackingParameters;

    private MimeMailContent? _content;
    private MimeMessage? _message;
    private ReaderLoadOptions? _loadOptions;
    private string _accessibleText = string.Empty;
    private bool _isVariantShown;
    private bool _isReaderView;
    private int _loadVersion;
    private int _shownVersion;
    private bool _areReplyRowsStale;
    private MailRenderingOptions? _staleFolding;
    private IMailContent? _variant;

    public EngineMailMessageReader(IMailView view,
                                   MailEngineHost engineHost,
                                   EngineReaderPresentation presentation,
                                   Func<SecureMimeContext> secureMimeContextFactory,
                                   Func<bool> shouldStripTrackingParameters)
    {
        _view = view;
        _engineHost = engineHost;
        _presentation = presentation;
        _secureMimeContextFactory = secureMimeContextFactory;
        _shouldStripTrackingParameters = shouldStripTrackingParameters;
    }

    /// <summary>
    /// The platform's look for the reply rows of conversation folding; null uses the engine's plain row.
    /// It applies from the next message load, or to the open message with <see cref="RefreshReplyRows"/>.
    /// </summary>
    public FoldRowTemplate? FoldRowTemplate { get; set; }

    /// <summary>
    /// The app's date and time format for the date in a reply row. It takes a UTC or a local time and is called on the
    /// engine's worker thread. Null shows the date as the reply's header has it.
    /// </summary>
    public Func<DateTime, string>? ReplyDateFormatter { get; set; }

    /// <summary>A shorter date for a reply row, used while <see cref="UsesShortReplyDates"/>; the full one is then its description.</summary>
    public Func<DateTime, string>? ReplyShortDateFormatter { get; set; }

    /// <summary>The reader is too narrow for the full date. <see cref="RefreshReplyRows"/> shows a change.</summary>
    public bool UsesShortReplyDates { get; set; }

    /// <summary>
    /// The picture for a reply row from the sender's name and address, for a template that shows one. It is called on the
    /// engine's worker thread and must not wait; <see cref="RefreshReplyRows"/> shows a picture that arrives later.
    /// </summary>
    public Func<string?, string?, ReplyPicture?>? ReplyPictureSource { get; set; }

    /// <summary>True while a message is loaded, also when a translated variant of it is on screen.</summary>
    public bool HasMessage => _content is not null;

    public bool IsReaderView
    {
        get => _isReaderView;
        set
        {
            _isReaderView = value;

            if (_view.Reader is { } reader)
                reader.Mode = ToRenderMode(value);
        }
    }

    /// <summary>Attaches the view to the process engine. Safe to call again after <see cref="Detach"/>.</summary>
    public void Attach()
    {
        if (_view.Engine is null)
            _view.Engine = _engineHost.Engine;
    }

    /// <summary>Releases the session and the message. The view shows nothing until <see cref="Attach"/>.</summary>
    public void Detach()
    {
        Interlocked.Increment(ref _loadVersion);
        _view.Engine = null;
        StopWatchingInsights();
        ReleaseContent();
    }

    /// <summary>
    /// The message body as HTML for features that work on an HTML string. Reads the message's own HTML part, or its
    /// text part converted to HTML. Empty when the body is not readable without decryption.
    /// </summary>
    public static string GetBodyHtml(MimeMessage message)
    {
        if (message.HtmlBody is { Length: > 0 } html)
            return html;

        return message.TextBody is { Length: > 0 } text
            ? new TextToHtml().Convert(text)
            : string.Empty;
    }

    /// <summary>
    /// The body the engine shows for the loaded message, as HTML: the same string as <see cref="GetBodyHtml"/> for a
    /// message that is readable as it is, and the decrypted body for an encrypted one. Empty when nothing is loaded.
    /// It reads the bytes the engine already decoded, never the message's parts, which the engine may still be reading.
    /// </summary>
    public string GetLoadedBodyHtml()
    {
        if (_content?.Body is not { Kind: not MailBodyKind.None, Bytes.IsEmpty: false } body)
            return string.Empty;

        var text = DecodeBody(body).TrimStart('﻿');

        return body.Kind == MailBodyKind.Html ? text : new TextToHtml().Convert(text);
    }

    public string GetCurrentMessageText()
        => _content is { } content ? _engineHost.Engine.Text.GetCurrentMessageText(content) : string.Empty;

    private static string DecodeBody(MailBody body)
    {
        var bytes = body.Bytes.Span;

        if (body.DeclaredCharset is { Length: > 0 } charset)
        {
            try
            {
                return Encoding.GetEncoding(charset).GetString(bytes);
            }
            catch (ArgumentException ex)
            {
                Log.Debug(ex, "The message body declares a character set that is not available.");
            }
        }

        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    public async Task<MailRenderModel> RenderAsync(MailMessageRenderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var stopwatch = Stopwatch.StartNew();
        // Watched from the start: a view may draw the new mail before the load's continuation runs.
        using var firstFrame = new FirstFrameWatch(_view, stopwatch);
        var version = Interlocked.Increment(ref _loadVersion);
        var message = request.Message;
        var options = request.Options;

        Attach();
        PrepareTextAnalysis();
        _textAnalyzer?.SetSource(request.AccountId, request.FileId, message.Subject);
        _presentation.Insights = ToInsightKinds(options);
        _presentation.ApplyTo(_view);
        BeginTrackerReport();
        WatchInsights();

        // A re-render of the open message (another remote content mode) keeps its content and its scroll position.
        var content = ReferenceEquals(_message, message) ? _content : null;

        if (content is null)
            ResetInsights();
        var accessibleText = _accessibleText;
        Exception? contentError = null;
        MailLoadResult result;

        if (content is not null)
        {
            result = await _view.LoadAsync(content, CreateLoadOptions(options, !_isVariantShown), cancellationToken);
        }
        else
        {
            var contentOptions = new MimeContentOptions { SecureMimeContextFactory = _secureMimeContextFactory };

            // The message is read on the engine's worker thread only. Nothing else may read its parts until the load ends.
            IMailContent CreateContent(CancellationToken workerToken)
            {
                try
                {
                    content = MimeMailContent.Create(message, contentOptions);
                    workerToken.ThrowIfCancellationRequested();
                    accessibleText = GetAccessibleText(message, content);
                    return content;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    contentError = ex;
                    throw;
                }
            }

            result = await _view.LoadAsync(CreateContent, CreateLoadOptions(options, false), cancellationToken);
        }

        var loadMilliseconds = stopwatch.Elapsed.TotalMilliseconds;

        if (version != Volatile.Read(ref _loadVersion))
        {
            if (!ReferenceEquals(content, _content))
                content?.Dispose();

            throw new OperationCanceledException(cancellationToken);
        }

        if (contentError is not null)
            throw new InvalidOperationException(contentError.Message, contentError);

        if (result.IsCancelled || content is null)
        {
            if (!ReferenceEquals(content, _content))
                content?.Dispose();

            cancellationToken.ThrowIfCancellationRequested();
            throw new OperationCanceledException();
        }

        if (!ReferenceEquals(content, _content))
        {
            _content?.Dispose();
            _content = content;
        }

        _message = message;
        _shownVersion = version;
        _accessibleText = accessibleText;
        _loadOptions = CreateLoadOptions(options, false);
        _isVariantShown = false;
        _variant = null;

        if (_staleFolding is { } folding)
        {
            _staleFolding = null;
            _ = ApplyFoldingAsync(folding);
        }

        if (_areReplyRowsStale)
        {
            _areReplyRowsStale = false;
            RefreshReplyRows();
        }

        // The view creates its reader session with the first load, so a view that showed nothing before is watched now.
        WatchInsights();

        var firstFrameMilliseconds = await firstFrame.WaitAsync(FirstFrameTimeout);

        LogRender(request.MimePath, result, content, loadMilliseconds, firstFrameMilliseconds);

        var model = CreateRenderModel(options, content.Analysis, result, accessibleText);
        EndTrackerReport(model, result.Trackers);
        return model;
    }

    /// <summary>
    /// Shows <paramref name="html"/> in place of the loaded message's body, with the message's own inline resources
    /// and the policy it was loaded with.
    /// </summary>
    public async Task ShowHtmlVariantAsync(string html)
    {
        if (_content is not { } content || _loadOptions is not { } loadOptions)
            return;

        var version = Volatile.Read(ref _loadVersion);
        var variant = new MessageHtmlVariantContent(HtmlMailContent.FromHtml(html), content);

        await _view.LoadAsync(variant, loadOptions with { Mode = ToRenderMode(_isReaderView), Presentation = _presentation.CreateOptions() });

        if (version == Volatile.Read(ref _loadVersion))
        {
            _isVariantShown = true;
            _variant = variant;
        }
    }

    /// <summary>
    /// Folds the open message as <paramref name="options"/> say, after the user changed the folding settings. The scroll
    /// position stays, and what is open stays open while the message is split the same way.
    /// </summary>
    public async Task ApplyFoldingAsync(MailRenderingOptions options)
    {
        if (Volatile.Read(ref _loadVersion) != _shownVersion)
        {
            _staleFolding = options;
            return;
        }

        if (_content is not { } content || _loadOptions is not { } loadOptions)
            return;

        var folding = CreateLoadOptions(options, true);

        if (folding.FoldTrimmedContent == loadOptions.FoldTrimmedContent)
            return;

        _loadOptions = loadOptions with
        {
            FoldTrimmedContent = folding.FoldTrimmedContent,
            ReplyRow = folding.ReplyRow,
            FoldRowTemplate = folding.FoldRowTemplate
        };
        await _view.LoadAsync(_isVariantShown && _variant is { } variant ? variant : content,
            _loadOptions with { Mode = ToRenderMode(_isReaderView), Presentation = _presentation.CreateOptions(), KeepScrollPosition = true });
    }

    /// <summary>Puts the loaded message back after <see cref="ShowHtmlVariantAsync"/>.</summary>
    public async Task ShowOriginalAsync()
    {
        if (!_isVariantShown || _content is not { } content || _loadOptions is not { } loadOptions)
            return;

        var version = Volatile.Read(ref _loadVersion);

        await _view.LoadAsync(content, loadOptions with { Mode = ToRenderMode(_isReaderView), Presentation = _presentation.CreateOptions() });

        if (version == Volatile.Read(ref _loadVersion))
        {
            _isVariantShown = false;
            _variant = null;
        }
    }

    /// <summary>
    /// Shows the reply rows again after their look, a date format or a picture changed. The message is not loaded again:
    /// the scroll position and the open replies stay as they are.
    /// </summary>
    public void RefreshReplyRows()
    {
        if (Volatile.Read(ref _loadVersion) != _shownVersion)
        {
            _areReplyRowsStale = true;
            return;
        }

        if (_loadOptions is not { ReplyRow: not null } loadOptions)
            return;

        _loadOptions = loadOptions with { ReplyRow = CreateReplyRow(), FoldRowTemplate = FoldRowTemplate };
        _view.Reader?.UpdateReplyRows(_loadOptions.ReplyRow!, FoldRowTemplate);
    }

    public MailFindResult Find(string query, MailFindDirection direction)
    {
        if (!HasMessage || _view.Engine is null || string.IsNullOrEmpty(query))
            return new MailFindResult(-1, 0);

        var result = _view.Find(new FindOptions(query), direction switch
        {
            MailFindDirection.Next => FindDirection.Next,
            MailFindDirection.Previous => FindDirection.Previous,
            _ => FindDirection.Start
        });

        return new MailFindResult(result.CurrentIndex, result.Count);
    }

    public void ClearFind(bool keepSelection)
    {
        if (_view.Engine is not null)
            _view.ClearFind(keepSelection);
    }

    public Task ClearAsync()
    {
        Interlocked.Increment(ref _loadVersion);

        if (_view.Engine is not null)
            _view.Clear();

        ReleaseContent();
        return Task.CompletedTask;
    }

    /// <summary>Removes the message and lets the engine release what it decoded for it.</summary>
    public async Task EnterIdleAsync()
    {
        await ClearAsync();
        _engineHost.Trim(MemoryTrimLevel.Idle);
    }

    private void ReleaseContent()
    {
        if (_reportedInsights is not null)
            ResetInsights();

        BeginTrackerReport();

        _content?.Dispose();
        _content = null;
        _message = null;
        _accessibleText = string.Empty;
        _loadOptions = null;
        _isVariantShown = false;
        _variant = null;
        _staleFolding = null;
    }

    // The engine asks on its worker thread, so the fallback title is read here, on the caller's.
    private Func<TrimmedBlock, FoldRowContent?> CreateReplyRow()
    {
        var fallbackTitle = Wino.Core.Domain.Translator.Reader_EarlierMessageRowTitle;
        var dateOnly = FoldRowTemplate?.Bubbles == true;
        var formatDate = dateOnly ? ReplyDateFormatter : null;
        var formatShortDate = UsesShortReplyDates ? ReplyShortDateFormatter : null;

        var pictures = ReplyPictureSource;

        return block =>
        {
            var picture = pictures?.Invoke(block.SenderName, block.SenderAddress);
            var title = string.IsNullOrWhiteSpace(block.SenderName) ? block.SenderAddress ?? fallbackTitle : block.SenderName;
            var moment = formatDate is not null ? ReplyHeaderDate.ReadMoment(block) : null;
            var fullDate = moment is { } full ? formatDate!(full) : null;
            var shortDate = moment is { } brief ? formatShortDate?.Invoke(brief) : null;

            return new FoldRowContent(
                title,
                shortDate ?? fullDate
                    ?? (dateOnly ? ReplyHeaderDate.Read(block) ?? (IsHeaderDated(block) ? block.HeaderText : null)
                    : block.HeaderText))
            {
                Description = shortDate is not null && shortDate != fullDate ? $"{title}, {fullDate}" : null,
                Initials = picture?.Initials,
                PictureColor = picture?.Color,
                Picture = picture?.Image ?? default
            };
        };
    }

    // A header without a digit outside its address names no date, and the row shows its sender already.
    private static bool IsHeaderDated(TrimmedBlock block)
        => string.IsNullOrWhiteSpace(block.SenderName)
            || block.HeaderText is { } header
                && (block.SenderAddress is { Length: > 0 } address ? header.Replace(address, string.Empty, StringComparison.OrdinalIgnoreCase) : header).Any(char.IsDigit);

    private ReaderLoadOptions CreateLoadOptions(MailRenderingOptions? options, bool keepScrollPosition)
    {
        var remoteContent = options?.RemoteContent ?? DomainRemoteContentMode.BlockAll;
        var isEverythingBlocked = remoteContent == DomainRemoteContentMode.BlockAll;

        return new ReaderLoadOptions
        {
            User = new UserPolicyAdjustments
            {
                RemoteContent = ToEngineMode(remoteContent),
                Linkify = options?.RenderPlaintextLinks ?? true,
                StripTrackingParameters = _shouldStripTrackingParameters(),
                UnwrapRedirectsOnActivation = true
            },
            Mode = ToRenderMode(_isReaderView),
            KeepScrollPosition = keepScrollPosition,
            Accessibility = _view.AccessibilityContext,
            FoldTrimmedContent = options?.FoldEarlierMessages != true ? TrimmedKinds.None
                : options.FoldConversation ? TrimmedKinds.Reply | TrimmedKinds.Signature
                : TrimmedKinds.Quote | TrimmedKinds.Signature,
            ReplyRow = options?.FoldConversation == true ? CreateReplyRow() : null,
            FoldRowTemplate = FoldRowTemplate,

            // Block all covers images only inside the engine; web fonts and font style sheets are their own switches.
            RemoteFonts = !isEverythingBlocked,
            FontStylesheets = !isEverythingBlocked,
            Presentation = _presentation.CreateOptions()
        };
    }

    private string GetAccessibleText(MimeMessage message, MimeMailContent content)
    {
        var textBody = message.TextBody;

        return string.IsNullOrWhiteSpace(textBody)
            ? _engineHost.Engine.Text.GetReadableText(content)
            : textBody.Trim();
    }

    private static MailRenderModel CreateRenderModel(MailRenderingOptions? options, MimeMailAnalysis analysis, MailLoadResult result, string accessibleText)
    {
        var model = new MailRenderModel(string.Empty, options, accessibleText)
        {
            RemoteImageCount = result.RemoteResourceCount,
            IsSmimeEncrypted = analysis.IsEncrypted,
            Signatures = new Dictionary<IDigitalSignature, bool>(analysis.Signatures)
        };

        model.Attachments.AddRange(analysis.Attachments.OfType<MimePart>());

        model.UnsubscribeInfo = Wino.Services.MailUnsubscribeReader.ToDomain(analysis.Unsubscribe);

        foreach (var blocked in result.BlockedResources)
        {
            if (ToDomainReason(blocked) is { } reason)
                model.BlockedResources.Add(new BlockedRemoteResource(blocked.Host, blocked.Url, reason, blocked.Tracker));
        }

        return model;
    }

    private sealed class FirstFrameWatch : IDisposable
    {
        private readonly IMailView _view;
        private readonly Stopwatch _stopwatch;
        private readonly TaskCompletionSource<double> _frame = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FirstFrameWatch(IMailView view, Stopwatch stopwatch)
        {
            _view = view;
            _stopwatch = stopwatch;
            _view.FrameRendered += OnFrameRendered;
        }

        private void OnFrameRendered(object? sender, EventArgs e) => _frame.TrySetResult(_stopwatch.Elapsed.TotalMilliseconds);

        public async Task<double> WaitAsync(TimeSpan timeout)
        {
            if (!_frame.Task.IsCompleted && !_view.IsAttached)
                return -1;

            var finished = await Task.WhenAny(_frame.Task, Task.Delay(timeout));
            return ReferenceEquals(finished, _frame.Task) ? _frame.Task.Result : -1;
        }

        public void Dispose() => _view.FrameRendered -= OnFrameRendered;
    }

    private static void LogRender(string? mimePath, MailLoadResult result, MimeMailContent content, double loadMilliseconds, double firstFrameMilliseconds)
    {
        var timings = result.Timings;

        Log.Debug(
            "Mail render {FileId}: load {LoadMs:F1} ms, first frame {FirstFrameMs:F1} ms, kind {BodyKind}, body {BodyBytes} bytes, " +
            "engine decode {DecodeMs:F1} parse {ParseMs:F1} sanitize {SanitizeMs:F1} style {StyleMs:F1} layout {LayoutMs:F1} paint {PaintMs:F1} total {EngineTotalMs:F1} ms, " +
            "remote {RemoteCount}, blocked {BlockedCount}, limits {LimitCount}",
            GetFileId(mimePath),
            loadMilliseconds,
            firstFrameMilliseconds,
            result.BodyKind,
            content.Body.Bytes.Length,
            timings.DecodeMs,
            timings.ParseMs,
            timings.SanitizeMs,
            timings.StyleMs,
            timings.LayoutMs,
            timings.PaintMs,
            timings.TotalToFirstFrameMs,
            result.RemoteResourceCount,
            result.BlockedResources.Count,
            result.LimitsHit.Count);
    }

    // Only a storage identifier may reach the log: the folder of a stored message is named after its file id.
    // Any other path (an EML file the user opened) could name private content and is not logged.
    private static string GetFileId(string? mimePath)
    {
        if (string.IsNullOrEmpty(mimePath))
            return "-";

        var trimmed = Path.TrimEndingDirectorySeparator(mimePath);
        var name = Path.GetFileName(trimmed);

        if (Guid.TryParse(name, out var folderId))
            return folderId.ToString("N");

        return Guid.TryParse(Path.GetFileName(Path.GetDirectoryName(trimmed)), out var parentId)
            ? parentId.ToString("N")
            : "-";
    }

    private static ReaderRenderMode ToRenderMode(bool isReaderView)
        => isReaderView ? ReaderRenderMode.ReaderView : ReaderRenderMode.Original;

    private static RemoteContentMode ToEngineMode(DomainRemoteContentMode mode) => mode switch
    {
        DomainRemoteContentMode.LoadEverything => RemoteContentMode.LoadEverything,
        DomainRemoteContentMode.BlockTrackers => RemoteContentMode.BlockTrackers,
        _ => RemoteContentMode.BlockAll
    };

    // A remote resource the engine refuses for its kind or because a limit was reached stays unloaded like any other
    // blocked remote content, so the reader page counts it as such. A refused scheme is not remote content.
    private static DomainBlockedResourceReason? ToDomainReason(BlockedResource blocked) => blocked.Reason switch
    {
        BlockedResourceReason.HiddenImage => DomainBlockedResourceReason.HiddenImage,
        BlockedResourceReason.TinyImage => DomainBlockedResourceReason.TinyImage,
        BlockedResourceReason.KnownTracker => DomainBlockedResourceReason.KnownTracker,
        BlockedResourceReason.TrackingPath => DomainBlockedResourceReason.TrackingPath,
        BlockedResourceReason.RemoteContent => DomainBlockedResourceReason.RemoteContent,
        BlockedResourceReason.DisallowedKind or BlockedResourceReason.LimitReached when IsWebUrl(blocked.Url)
            => DomainBlockedResourceReason.RemoteContent,
        _ => null
    };

    private static bool IsWebUrl(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
           (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>Another body for a loaded message: inline resources still come from the message.</summary>
    private sealed class MessageHtmlVariantContent(HtmlMailContent body, IMailContent original) : IMailContent
    {
        public MailBody Body => body.Body;

        public string? Subject => original.Subject;

        public bool TryGetResource(string url, out MailResource resource) => original.TryGetResource(url, out resource);
    }
}
