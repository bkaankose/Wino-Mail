using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Extras;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// The suggestion strip of a message or a draft (Windows MailSuggestionPresenter): a card with "Suggestions", one row
/// of chips and Dismiss all. The whole chip is the click target: a menu chip opens its actions with Dismiss last, any
/// other chip acts at once and offers Dismiss on a right-click. The page runs the actions through the events.
/// </summary>
internal sealed partial class MailSuggestionStrip : WinoSurfaceView
{
    private readonly NSStackView _chips;
    private ObservableCollection<MailSuggestionViewModel>? _source;
    private bool _disposed;

    public MailSuggestionStrip()
    {
#if DEBUG
        DebugTrack();
#endif
        TranslatesAutoresizingMaskIntoConstraints = false;
        CornerRadius = 6;
        Fill = WinoBriefingCardView.CardFill;
        Stroke = WinoBriefingCardView.CardStroke;
        Hidden = true;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.GroupRole;
        AccessibilityLabel = Translator.MailSuggestion_Header;

        var sparkle = new WinoIconView(WinoIconGlyph.Sparkle, 14, WinoStyle.Accent);
        var header = WinoStyle.Label(Translator.MailSuggestion_Header, WinoStyle.Caption, WinoStyle.SecondaryText);
        var title = WinoLayout.HStack(6, sparkle, header);
        title.Alignment = NSLayoutAttribute.CenterY;
        title.ToolTip = Translator.MailSuggestion_HeaderTooltip;
        title.SetContentCompressionResistancePriority(760, NSLayoutConstraintOrientation.Horizontal);
        title.SetHuggingPriority(750, NSLayoutConstraintOrientation.Horizontal);

        _chips = WinoLayout.HStack(6);
        _chips.Alignment = NSLayoutAttribute.CenterY;
        var scroll = new NSScrollView
        {
            DocumentView = _chips,
            HasHorizontalScroller = false,
            HasVerticalScroller = false,
            DrawsBackground = false,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        scroll.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        scroll.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal);
        NSLayoutConstraint.ActivateConstraints(
        [
            _chips.TopAnchor.ConstraintEqualTo(scroll.ContentView.TopAnchor),
            _chips.LeadingAnchor.ConstraintEqualTo(scroll.ContentView.LeadingAnchor),
            scroll.HeightAnchor.ConstraintEqualTo((nfloat)SuggestionChip.Height)
        ]);

        var dismissAll = new NSButton
        {
            Title = string.Empty,
            Bordered = false,
            Image = WinoIcons.Image(WinoIconGlyph.Dismiss, 10, null, Translator.MailSuggestion_DismissAll),
            ImagePosition = NSCellImagePosition.ImageOnly,
            ContentTintColor = WinoStyle.SecondaryText,
            ToolTip = Translator.MailSuggestion_DismissAll,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(dismissAll, Translator.MailSuggestion_DismissAll);
        WinoLayout.Size(dismissAll, 26, 26);
        dismissAll.Activated += (_, _) => DismissAllRequested?.Invoke(this, EventArgs.Empty);

        var row = WinoLayout.HStack(8, title, scroll, dismissAll);
        row.Alignment = NSLayoutAttribute.CenterY;
        row.Distribution = NSStackViewDistribution.Fill;
        WinoLayout.Fill(row, this, 5, 10, 5, 4);
    }

    public event EventHandler<MailSuggestionAction>? ActionInvoked;
    public event EventHandler<MailSuggestionViewModel>? DismissRequested;
    public event EventHandler? DismissAllRequested;

    /// <summary>The page's chips. Set null when the page goes away; the strip holds no other reference to the page.</summary>
    public ObservableCollection<MailSuggestionViewModel>? Source
    {
        get => _source;
        set
        {
            if (ReferenceEquals(_source, value)) return;
            if (_source is not null) _source.CollectionChanged -= SourceChanged;
            _source = value;
            if (value is not null) value.CollectionChanged += SourceChanged;
            Rebuild();
        }
    }

    private void SourceChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (NSThread.IsMain) Rebuild();
        else BeginInvokeOnMainThread(Rebuild);
    }

    // At most three chips: rebuilding the row is cheaper than tracking moves.
    private void Rebuild()
    {
        if (_disposed) return;
        foreach (var view in _chips.ArrangedSubviews)
        {
            _chips.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
            view.Dispose();
        }

        if (_source is { } source)
        {
            foreach (var suggestion in source)
                _chips.AddArrangedSubview(new SuggestionChip(this, suggestion));
        }

        Hidden = _chips.ArrangedSubviews.Length == 0;
    }

    private void Invoke(MailSuggestionAction action) => ActionInvoked?.Invoke(this, action);

    private void Dismiss(MailSuggestionViewModel suggestion) => DismissRequested?.Invoke(this, suggestion);

    private NSMenu CreateMenu(MailSuggestionViewModel suggestion, bool withActions)
    {
        var menu = new NSMenu { AutoEnablesItems = false };
        if (withActions)
        {
            foreach (var action in suggestion.Actions)
            {
                var item = new NSMenuItem(action.Label, (_, _) => Invoke(action))
                {
                    Image = WinoIcons.Image(action.IsChosen ? WinoIconGlyph.Checkmark : action.Glyph, 14),
                    ToolTip = action.IsChosen ? Translator.MailSuggestion_AfterSendTooltip : null
                };
                menu.AddItem(item);
            }

            menu.AddItem(NSMenuItem.SeparatorItem);
        }

        menu.AddItem(new NSMenuItem(Translator.MailSuggestion_Dismiss, (_, _) => Dismiss(suggestion))
        {
            Image = WinoIcons.Image(WinoIconGlyph.Dismiss, 14)
        });
        return menu;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            Source = null;
            _disposed = true;
            ActionInvoked = null;
            DismissRequested = null;
            DismissAllRequested = null;
        }
        base.Dispose(disposing);
    }

    /// <summary>One chip: the kind's glyph, the kind, the detail and the icon that says what a click does.</summary>
    private sealed class SuggestionChip : WinoPressableView
    {
        public const double Height = 24;

        private readonly MailSuggestionStrip _owner;
        private readonly MailSuggestionViewModel _suggestion;
        private readonly WinoIconView _end;
        private bool _hovered;

        public SuggestionChip(MailSuggestionStrip owner, MailSuggestionViewModel suggestion)
        {
            _owner = owner;
            _suggestion = suggestion;
            TranslatesAutoresizingMaskIntoConstraints = false;
            CornerRadius = Height / 2;
            Stroke = WinoStyle.ZoneStroke;
            AccessibilityLabel = suggestion.AccessibleName;
            ToolTip = suggestion.AccessibleName;

            var glyph = new WinoIconView(suggestion.Glyph, 12, WinoStyle.Accent);
            var kind = WinoStyle.Label(suggestion.KindLabel, WinoStyle.Caption, WinoStyle.SecondaryText);
            var title = WinoStyle.Label(suggestion.Title, WinoStyle.CaptionStrong, WinoStyle.PrimaryText);
            _end = new WinoIconView(suggestion.EndGlyph, 11, WinoStyle.SecondaryText);
            foreach (var view in new NSView[] { glyph, kind, title, _end }) view.AccessibilityElement = false;

            var content = WinoLayout.HStack(6, glyph, kind, title, _end);
            content.Alignment = NSLayoutAttribute.CenterY;
            content.SetCustomSpacing(8, title);
            WinoLayout.Fill(content, this, 0, 10, 0, 8);
            HeightAnchor.ConstraintEqualTo((nfloat)Height).Active = true;

            AddTrackingArea(new NSTrackingArea(CGRect.Empty, NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.ActiveInActiveApp | NSTrackingAreaOptions.InVisibleRect, this, null));
            suggestion.PropertyChanged += SuggestionChanged;
        }

        private void SuggestionChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(MailSuggestionViewModel.EndGlyph)) return;
            if (NSThread.IsMain) _end.Icon = _suggestion.EndGlyph;
            else BeginInvokeOnMainThread(() => _end.Icon = _suggestion.EndGlyph);
        }

        protected override void OnActivated()
        {
            if (_suggestion.ChipKind == MailSuggestionChipKind.Menu)
                _owner.CreateMenu(_suggestion, withActions: true).PopUpMenu(null, new CGPoint(0, IsFlipped ? Bounds.Height + 4 : -4), this);
            else
                _owner.Invoke(_suggestion.Actions[0]);
        }

        public override NSMenu? MenuForEvent(NSEvent theEvent)
            => _owner.CreateMenu(_suggestion, withActions: _suggestion.ChipKind == MailSuggestionChipKind.Menu);

        public override void MouseEntered(NSEvent theEvent) { _hovered = true; Fill = WinoStyle.RowHoverFill; }

        public override void MouseExited(NSEvent theEvent) { _hovered = false; Fill = null; }

        protected override void OnPressedChanged()
        {
            base.OnPressedChanged();
            Fill = IsPressed || _hovered ? WinoStyle.RowHoverFill : null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _suggestion.PropertyChanged -= SuggestionChanged;
            base.Dispose(disposing);
        }
    }
}
