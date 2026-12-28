using System;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Tuval;

namespace Wino.Mail.Rendering;

/// <summary>What a head decides about its reply bubbles: the look, the words of a date and the pictures.</summary>
public sealed record ReplyBubbleDesign
{
    /// <summary>The style sheet of a style in the head's current colours, for a light and a dark message in one.</summary>
    public required Func<ConversationReplyStyle, string> CreateSheet { get; init; }

    /// <summary>A reply's date as the reader header writes it.</summary>
    public required Func<DateTime, string> FormatDate { get; init; }

    /// <summary>A shorter date for a narrow reader; null always shows the full one.</summary>
    public Func<DateTime, string>? FormatShortDate { get; init; }

    /// <summary>Whether a style has no room for the full date at a reader width.</summary>
    public Func<ConversationReplyStyle, double, bool>? UsesShortDate { get; init; }

    /// <summary>The engine draws a disclosure triangle in the row's chevron.</summary>
    public bool HasDisclosureTriangle { get; init; }

    /// <summary>The blank lines at the start and end of a reply are left out, so the sheet alone decides the space around it.</summary>
    public bool TrimsReplies { get; init; }

    /// <summary>How long a reply takes to open or close; none changes at once.</summary>
    public TimeSpan Motion { get; init; }

    /// <summary>The initials and the colour of a sender without a picture.</summary>
    public required Func<string?, string?, byte[]?, ReplyPicture> CreatePicture { get; init; }

    /// <summary>The contact pictures; null shows initials only.</summary>
    public ReplyPictureLoader? Pictures { get; init; }
}

/// <summary>
/// Keeps the reply bubbles of one reader on the user's style, the head's colours, the time format and the contact
/// pictures, and changes the open message when one of them changes. Used on the UI thread.
/// </summary>
public sealed class ReplyBubblePresenter
{
    private const int CompactNameLength = 20;

    private readonly EngineMailMessageReader _reader;
    private readonly ReplyBubbleDesign _design;
    private readonly IPreferencesService _preferences;
    private readonly IDispatcher _dispatcher;
    private string? _sheet;
    private double _width;

    public ReplyBubblePresenter(EngineMailMessageReader reader, ReplyBubbleDesign design, IPreferencesService preferences, IDispatcher dispatcher)
    {
        _reader = reader;
        _design = design;
        _preferences = preferences;
        _dispatcher = dispatcher;

        reader.ReplyDateFormatter = date => design.FormatDate(ToMoment(date));

        if (design.FormatShortDate is { } formatShortDate)
            reader.ReplyShortDateFormatter = date => formatShortDate(ToMoment(date));

        if (design.Pictures is { } pictures)
            pictures.Changed += reader.RefreshReplyRows;
    }

    private static DateTime ToMoment(DateTime date)
        => DateTime.SpecifyKind(date, date.Kind == DateTimeKind.Utc ? DateTimeKind.Utc : DateTimeKind.Local);

    /// <summary>The reader's width: the rows take the short date when the full one leaves no room.</summary>
    public void SetWidth(double width)
    {
        if (width <= 0)
            return;

        _width = width;

        if (UpdateDateLength())
            _reader.RefreshReplyRows();
    }

    private bool UpdateDateLength()
    {
        var isShort = _width > 0 && _design.UsesShortDate?.Invoke(_preferences.ConversationReplyStyle, _width) == true;

        if (isShort == _reader.UsesShortReplyDates)
            return false;

        _reader.UsesShortReplyDates = isShort;
        return true;
    }

    public void StartWatching()
    {
        _preferences.PreferenceChanged -= PreferenceChanged;
        _preferences.PreferenceChanged += PreferenceChanged;
        Apply();
    }

    public void StopWatching() => _preferences.PreferenceChanged -= PreferenceChanged;

    /// <summary>Reads the style and the head's colours again; the message changes only when the look did.</summary>
    public void Apply()
    {
        var style = _preferences.ConversationReplyStyle;
        var sheet = _design.CreateSheet(style);

        if (sheet == _sheet)
            return;

        _sheet = sheet;
        UpdateDateLength();
        _reader.FoldRowTemplate = new FoldRowTemplate(sheet)
        {
            Bubbles = true,
            MaxTitleLength = style == ConversationReplyStyle.CompactGroup ? CompactNameLength : 0,
            Disclosure = _design.HasDisclosureTriangle,
            TrimBody = _design.TrimsReplies,
            Motion = _design.Motion
        };
        _reader.ReplyPictureSource = style != ConversationReplyStyle.PictureAndTwoLines ? null
            : _design.Pictures is { } pictures ? pictures.Get
            : (name, address) => _design.CreatePicture(name, address, null);
        _reader.RefreshReplyRows();
    }

    private void PreferenceChanged(object? sender, string propertyName)
    {
        switch (propertyName)
        {
            case nameof(IPreferencesService.ConversationReplyStyle):
                _ = _dispatcher.ExecuteOnUIThread(Apply);
                break;
            case nameof(IPreferencesService.MailTimeFormatPreference):
                _ = _dispatcher.ExecuteOnUIThread(_reader.RefreshReplyRows);
                break;
            case nameof(IPreferencesService.IsGravatarEnabled) or nameof(IPreferencesService.IsFaviconEnabled) or nameof(IPreferencesService.IsShowSenderPicturesEnabled):
                _design.Pictures?.Reset();
                _ = _dispatcher.ExecuteOnUIThread(_reader.RefreshReplyRows);
                break;
        }
    }
}
