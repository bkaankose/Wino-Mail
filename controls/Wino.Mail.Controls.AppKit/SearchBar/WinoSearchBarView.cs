using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Presentation.AppKit;

namespace Wino.Mail.Controls.AppKit.SearchBar;

/// <summary>
/// The search field of the window toolbar. Mail pages add the Local, Online and Smart pills and the filter button.
/// Online tints the field with the accent; Smart draws a purple outline around it (<see cref="WinoSmartBorderView"/>).
/// </summary>
public sealed class WinoSearchBarView : NSView
{
    public const double BarHeight = 32;
    public const double MaximumWidth = 420;
    public const double MinimumWidth = 220;

    /// <summary>The smallest width while the user types: a crowded toolbar then hides other items instead of the text.</summary>
    private const double MinimumEditingWidth = 340;
    private const double FieldCornerRadius = 16;
    private const double ButtonCornerRadius = 12;

    private readonly WinoSurfaceView _surface;
    private readonly SearchTextField _field;
    private readonly WinoSearchBarButton _clear;
    private readonly WinoSearchReachPills _pills;
    private readonly WinoSearchBarButton _filters;
    private readonly WinoSurfaceView _filterDot;
    private readonly WinoSearchBarButton _search;
    private readonly WinoSmartBorderView _smart;
    private readonly NSLayoutConstraint _minimumWidth;
    private string _placeholder = string.Empty;
    private bool _showsReach;
    private bool _isEditing;
    private nfloat _laidOutWidth;
    private bool _isSearching;
    private bool _isEnabled = true;

    public WinoSearchBarView()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        WantsLayer = true;
        _surface = new WinoSurfaceView { CornerRadius = FieldCornerRadius };
        WinoLayout.Fill(_surface, this);

        _field = new SearchTextField
        {
            Bordered = false,
            Bezeled = false,
            DrawsBackground = false,
            FocusRingType = NSFocusRingType.None,
            Font = WinoStyle.Body,
            TextColor = WinoStyle.PrimaryText,
            UsesSingleLineMode = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        _field.Cell.Scrollable = true;
        _field.AccessibilitySubrole = NSAccessibilitySubroles.SearchFieldSubrole;
        _field.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        _field.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal);
        _field.Changed += (_, _) => { RefreshClear(); TextChanged?.Invoke(this, EventArgs.Empty); };
        _field.EditingEnded += (_, _) => SetEditing(false);
        _field.Focused = byUser => { SetEditing(true); if (byUser) Focused?.Invoke(this, EventArgs.Empty); };
        _field.DoCommandBySelector = (_, _, selector) => HandleCommand(selector.Name);

        _clear = new WinoSearchBarButton(WinoIconGlyph.Dismiss, 10, Translator.ToDoPage_Clear, 22, 22, 11) { Hidden = true };
        _clear.OnActivated(this, static bar => bar.Clear(focus: true));
        _pills = new WinoSearchReachPills { Hidden = true };
        _pills.Chosen += (_, reach) => ChooseReach(reach);
        _filters = new WinoSearchBarButton(WinoIconGlyph.Filter, 14, Translator.SearchBar_Filters, 26, 24, ButtonCornerRadius) { Hidden = true };
        _filters.OnActivated(this, static bar => bar.FiltersClicked?.Invoke(bar._filters, EventArgs.Empty));
        _filterDot = new WinoSurfaceView { CornerRadius = 3, Fill = WinoStyle.Accent, Hidden = true };
        WinoLayout.Size(_filterDot, 6, 6);
        _filters.AddSubview(_filterDot);
        NSLayoutConstraint.ActivateConstraints(
        [
            _filterDot.TrailingAnchor.ConstraintEqualTo(_filters.TrailingAnchor, -3),
            _filterDot.TopAnchor.ConstraintEqualTo(_filters.TopAnchor, 3)
        ]);
        _search = new WinoSearchBarButton(WinoIconGlyph.Find, 14, Translator.SearchBar_SearchButton, 26, 24, ButtonCornerRadius);
        _search.OnActivated(this, static bar => bar.Submit());

        var row = WinoLayout.HStack(2, _field, _clear, _pills, _filters, _search);
        row.EdgeInsets = new NSEdgeInsets(0, 14, 0, 4);
        row.SetCustomSpacing(4, _clear);
        row.SetCustomSpacing(4, _pills);
        WinoLayout.Fill(row, this);

        _smart = new WinoSmartBorderView(FieldCornerRadius);
        WinoLayout.Fill(_smart, this);

        HeightAnchor.ConstraintEqualTo((nfloat)BarHeight).Active = true;
        _minimumWidth = WidthAnchor.ConstraintGreaterThanOrEqualTo((nfloat)MinimumWidth);
        _minimumWidth.Active = true;
        WidthAnchor.ConstraintLessThanOrEqualTo((nfloat)MaximumWidth).Active = true;
        var preferred = WidthAnchor.ConstraintEqualTo((nfloat)MaximumWidth);
        // Below the priority that measures the smallest size, so the toolbar shrinks the field before it hides other items.
        preferred.Priority = 49;
        preferred.Active = true;

        WinoStyle.AccentWatchers.Add(this, static bar => bar.Refresh());
        Refresh();
    }

    /// <summary>The user typed or cleared text. Not raised by <see cref="Text"/>.</summary>
    public event EventHandler? TextChanged;

    /// <summary>Return or the search button, with text in the field.</summary>
    public event EventHandler? Submitted;

    /// <summary>The clear button or Escape emptied the field.</summary>
    public event EventHandler? Cleared;

    /// <summary>The user chose another pill.</summary>
    public event EventHandler<SearchBarReach>? ReachChosen;

    /// <summary>The sender is the filter button, for anchoring a popover.</summary>
    public event EventHandler? FiltersClicked;

    /// <summary>The user put the focus into the field.</summary>
    public event EventHandler? Focused;

    public event EventHandler? EditingEnded;

    /// <summary>The toolbar gave the field another width, for a list that hangs under it.</summary>
    public event EventHandler? Resized;

    /// <summary>Key commands while the field edits, for a suggestion list; true when handled.</summary>
    public Func<string, bool>? Command { get; set; }

    public string Text
    {
        get => _field.StringValue ?? string.Empty;
        set
        {
            if (Text == value) return;
            _field.StringValue = value ?? string.Empty;
            RefreshClear();
        }
    }

    public bool IsEditing => _field.CurrentEditor is not null;

    /// <summary>The placeholder without pills; with pills the selected pill sets it.</summary>
    public string Placeholder
    {
        get => _placeholder;
        set { if (_placeholder == value) return; _placeholder = value; RefreshPlaceholder(); }
    }

    public SearchBarReach Reach => _pills.Reach;

    /// <summary>True on the mail page: the field has the filter button and, unless it shows a virtual folder, the pills.</summary>
    public void SetMail(bool isMail, bool showsReach, bool isSmartAvailable, int activeFilters)
    {
        _showsReach = isMail && showsReach;
        _pills.Hidden = !_showsReach;
        _pills.IsSmartAvailable = isSmartAvailable;
        _filters.Hidden = !isMail || Reach == SearchBarReach.Smart;
        _filterDot.Hidden = activeFilters == 0;
        _filters.Label = activeFilters == 0 ? Translator.SearchBar_Filters : $"{Translator.SearchBar_Filters} ({activeFilters})";
        Refresh();
    }

    public void SetReach(SearchBarReach reach, bool animate)
    {
        if (Reach == reach) return;
        _pills.SetReach(reach, animate);
        Refresh(animate);
    }

    /// <summary>A question runs: the light runs around the field.</summary>
    public bool IsSearching
    {
        get => _isSearching;
        set { if (_isSearching == value) return; _isSearching = value; _smart.SetRunning(value); }
    }

    public bool Enabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            _isEnabled = value;
            _field.Enabled = _search.Enabled = _filters.Enabled = value;
            AlphaValue = value ? 1 : (nfloat)0.5;
            // Disabling the field drops its editor without an end notification.
            if (!value) SetEditing(false);
        }
    }

    /// <summary>Reads the labels again after a language change.</summary>
    public void ApplyLanguage()
    {
        _clear.Label = Translator.ToDoPage_Clear;
        _filters.Label = Translator.SearchBar_Filters;
        _search.Label = Translator.SearchBar_SearchButton;
        _pills.ApplyLanguage();
        RefreshPlaceholder();
    }

    /// <summary>Puts the focus into the field and selects its text.</summary>
    public void Focus()
    {
        FocusField();
        _field.CurrentEditor?.SelectAll(this);
    }

    private void FocusField()
    {
        if (!_isEnabled) return;
        if (!IsEditing) Window?.MakeFirstResponder(_field);
        if (Text.Length == 0) Focused?.Invoke(this, EventArgs.Empty);
    }

    public override void MouseDown(NSEvent theEvent) => FocusField();

    public override void Layout()
    {
        base.Layout();
        if (_laidOutWidth != Bounds.Width)
        {
            _laidOutWidth = Bounds.Width;
            Resized?.Invoke(this, EventArgs.Empty);
        }
        var pill = _pills.SmartPill;
        _smart.DrawStart = pill.ConvertPointToView(new CGPoint(pill.Bounds.GetMidX(), 0), this).X;
    }

    private bool IsSmart => _showsReach && Reach == SearchBarReach.Smart;

    private void ChooseReach(SearchBarReach reach)
    {
        bool changed = Reach != reach;
        SetReach(reach, animate: true);
        if (changed) ReachChosen?.Invoke(this, reach);
        if (NSApplication.SharedApplication.CurrentEvent?.Type is NSEventType.KeyDown) return;
        FocusField();
    }

    private void Submit()
    {
        if (string.IsNullOrWhiteSpace(Text)) FocusField();
        else Submitted?.Invoke(this, EventArgs.Empty);
    }

    private void Clear(bool focus)
    {
        Text = string.Empty;
        Cleared?.Invoke(this, EventArgs.Empty);
        if (focus) FocusField();
    }

    private bool HandleCommand(string command)
    {
        if (Command?.Invoke(command) == true) return true;
        switch (command)
        {
            case "insertNewline:":
                Submit();
                return true;
            case "cancelOperation:":
                if (Text.Length > 0) Clear(focus: false);
                else Window?.MakeFirstResponder(null);
                return true;
            default:
                return false;
        }
    }

    private void SetEditing(bool editing)
    {
        if (_isEditing == editing) return;
        _isEditing = editing;
        _minimumWidth.Constant = (nfloat)(editing ? MinimumEditingWidth : MinimumWidth);
        RefreshSurface();
        if (!editing) EditingEnded?.Invoke(this, EventArgs.Empty);
    }

    private void Refresh(bool animate = false)
    {
        _smart.SetActive(IsSmart, animate);
        if (_showsReach) _filters.Hidden = IsSmart;
        _search.Tint = IsSmart ? WinoSmartSearchStyle.Text : WinoStyle.SecondaryText;
        _filters.Tint = WinoStyle.SecondaryText;
        _filterDot.Fill = WinoStyle.Accent;
        if (!animate) _pills.Refresh();
        RefreshPlaceholder();
        RefreshSurface();
        RefreshClear();
    }

    private void RefreshPlaceholder()
    {
        var text = !_showsReach ? _placeholder : Reach switch
        {
            SearchBarReach.Smart => Translator.SearchBar_SmartPlaceholder,
            SearchBarReach.IncludeServer => Translator.SearchBar_OnlinePlaceholder,
            _ => Translator.SearchBar_LocalPlaceholder
        };
        _field.PlaceholderAttributedString = new NSAttributedString(text, new NSStringAttributes
        {
            Font = WinoStyle.Body,
            ForegroundColor = NSColor.PlaceholderText,
            ParagraphStyle = new NSMutableParagraphStyle { LineBreakMode = NSLineBreakMode.TruncatingTail }
        });
        _field.AccessibilityLabel = text;
    }

    private void RefreshSurface()
    {
        bool online = _showsReach && Reach == SearchBarReach.IncludeServer;
        // Unnamed dynamic colours are equal to AppKit, so the surface would keep the previous one.
        _surface.Fill = null;
        _surface.Fill = IsSmart ? SmartFill : online ? OnlineFill() : FieldFill;
        _surface.Stroke = IsSmart ? null
            : online ? WinoStyle.Accent
            : _isEditing ? NSColor.KeyboardFocusIndicator
            : WinoSmartSearchStyle.IncreasesContrast ? NSColor.Label : NSColor.Separator;
        _surface.StrokeWidth = _isEditing ? 2 : 1;
    }

    private void RefreshClear() => _clear.Hidden = Text.Length == 0;

    private static NSColor FieldFill { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0xFFFFFF, 0.85), WinoStyle.Hex(0xFFFFFF, 0.08));

    private static NSColor SmartFill { get; } = WinoStyle.Dynamic(Mix(0x8250DF, 0.9, NSColor.White), WinoStyle.Hex(0xB28DFF, 0.14));

    private static NSColor OnlineFill()
    {
        var accent = WinoStyle.Accent;
        return WinoStyle.Dynamic(NSColor.White.BlendedColor((nfloat)0.1, accent) ?? NSColor.White, accent.ColorWithAlphaComponent((nfloat)0.16));
    }

    private static NSColor Mix(uint rgb, double share, NSColor with) => WinoStyle.Hex(rgb).BlendedColor((nfloat)share, with) ?? with;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            WinoStyle.AccentWatchers.Remove(this);
            TextChanged = null;
            Submitted = null;
            Cleared = null;
            ReachChosen = null;
            FiltersClicked = null;
            Focused = null;
            EditingEnded = null;
            Resized = null;
            Command = null;
        }
        base.Dispose(disposing);
    }

    private sealed class SearchTextField : NSTextField
    {
        /// <summary>The field took the focus; true when a click or a key put it there.</summary>
        public Action<bool>? Focused { get; set; }

        public override bool BecomeFirstResponder()
        {
            if (!base.BecomeFirstResponder()) return false;
            var kind = NSApplication.SharedApplication.CurrentEvent?.Type;
            Focused?.Invoke(kind is NSEventType.LeftMouseDown);
            return true;
        }
    }
}
