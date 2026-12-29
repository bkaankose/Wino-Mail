using AppKit;
using Wino.Core.Domain;
using Wino.Presentation.AppKit;

namespace Wino.Mail.Controls.AppKit.MailList;

/// <summary>An active filter of the search on screen; <paramref name="RemoveLabel"/> names its remove button.</summary>
public sealed record WinoSearchTag(object Tag, string Text, string RemoveLabel);

/// <summary>
/// The bar above the mail list while a search is active: the folder scope pop-up, a status line and Done, and below
/// them the active filters as flat tags with "Clear all". The search field in the toolbar has the search mode.
/// </summary>
public sealed class WinoSearchScopeBar : WinoSurfaceView
{
    private readonly NSPopUpButton _scope;
    private readonly WholeTextLabel _status;
    private readonly WinoFlowView _tags;
    private bool _updating;

    public WinoSearchScopeBar()
    {
        _scope = new NSPopUpButton { PullsDown = false, ControlSize = NSControlSize.Small, TranslatesAutoresizingMaskIntoConstraints = false };
        _scope.Font = NSFont.SystemFontOfSize(11);
        // Its widest title ("Current folder and subfolders") set the mail list's minimum width, even while the bar was
        // hidden, which kept the shell sidebar from widening; the pop-up truncates its title instead.
        _scope.SetContentCompressionResistancePriority(220, NSLayoutConstraintOrientation.Horizontal);
        _scope.WidthAnchor.ConstraintGreaterThanOrEqualTo(96).Active = true;
        _scope.Activated += (_, _) => { if (!_updating) ScopeChanged?.Invoke(this, (int)_scope.IndexOfSelectedItem); };
        WinoAccessibility.Label(_scope, Translator.SearchBar_SearchIn);

        _status = new WholeTextLabel
        {
            Editable = false, Selectable = false, Bordered = false, DrawsBackground = false,
            Font = WinoStyle.Caption, TextColor = WinoStyle.SecondaryText, MaximumNumberOfLines = 1,
            LineBreakMode = NSLineBreakMode.Clipping, TranslatesAutoresizingMaskIntoConstraints = false
        };
        _status.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        _status.SetContentCompressionResistancePriority(190, NSLayoutConstraintOrientation.Horizontal);

        var done = TextButton(Translator.Buttons_Done, WinoStyle.Accent);
        done.Activated += (_, _) => DoneClicked?.Invoke(this, EventArgs.Empty);

        var line = WinoLayout.HStack(8, _scope, _status, done);
        _tags = new WinoFlowView { Spacing = 4, LineSpacing = 4, Hidden = true };
        var stack = WinoLayout.VStack(8, line, _tags);
        stack.EdgeInsets = new NSEdgeInsets(8, 12, 8, 12);
        line.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor, 1, -24).Active = true;
        _tags.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor, 1, -24).Active = true;
        WinoLayout.Fill(stack, this);

        var separator = new WinoSeparator();
        AddSubview(separator);
        NSLayoutConstraint.ActivateConstraints(
        [
            separator.LeadingAnchor.ConstraintEqualTo(LeadingAnchor),
            separator.TrailingAnchor.ConstraintEqualTo(TrailingAnchor),
            separator.BottomAnchor.ConstraintEqualTo(BottomAnchor)
        ]);

        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.ToolbarRole;
    }

    public event EventHandler<int>? ScopeChanged;
    public event EventHandler? DoneClicked;
    public event EventHandler<WinoSearchTag>? TagRemoved;
    public event EventHandler? ClearAllClicked;

    /// <summary>False hides the scope pop-up (a virtual folder searches only its own results).</summary>
    public bool ShowsScope
    {
        get => !_scope.Hidden;
        set => _scope.Hidden = !value;
    }

    public void SetScopes(IReadOnlyList<string> titles, int selectedIndex)
    {
        _updating = true;
        _scope.RemoveAllItems();
        foreach (var title in titles) _scope.AddItem(title);
        if (selectedIndex >= 0 && selectedIndex < titles.Count) _scope.SelectItem(selectedIndex);
        _updating = false;
    }

    public string Status
    {
        get => _status.StringValue;
        set
        {
            _status.StringValue = value ?? string.Empty;
            _status.UpdateVisibility();
        }
    }

    /// <summary>The result status squeezed beside the scope pop-up read as a stray letter; it shows only when it fits whole.</summary>
    private sealed class WholeTextLabel : NSTextField
    {
        public override void SetFrameSize(CoreGraphics.CGSize newSize)
        {
            base.SetFrameSize(newSize);
            UpdateVisibility();
        }

        public void UpdateVisibility() => AlphaValue = IntrinsicContentSize.Width <= Frame.Width + 0.5 ? 1 : 0;
    }

    public void SetTags(IReadOnlyList<WinoSearchTag> tags)
    {
        var views = new List<NSView>();
        foreach (var spec in tags)
        {
            var tag = new WinoSearchTagView(spec.Text, spec.RemoveLabel);
            tag.Removed += (_, _) => TagRemoved?.Invoke(this, spec);
            views.Add(tag);
        }
        if (views.Count > 0)
        {
            var clear = TextButton(Translator.SearchBar_ClearAllFilters, WinoStyle.SecondaryText);
            WinoLayout.Size(clear, height: 24);
            clear.Activated += (_, _) => ClearAllClicked?.Invoke(this, EventArgs.Empty);
            views.Add(clear);
        }
        var previous = _tags.Subviews;
        _tags.SetItems(views);
        // A tag removes itself: its button is still handling the click here.
        if (previous.Length > 0)
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => { foreach (var old in previous) old.Dispose(); });
        _tags.Hidden = views.Count == 0;
    }

    private static NSButton TextButton(string title, NSColor color)
    {
        var button = new NSButton { Title = title, Bordered = false, BezelStyle = NSBezelStyle.Inline, TranslatesAutoresizingMaskIntoConstraints = false };
        button.AttributedTitle = new Foundation.NSAttributedString(title, new NSStringAttributes { Font = NSFont.SystemFontOfSize(12, NSFontWeight.Medium), ForegroundColor = color });
        button.SetContentHuggingPriorityForOrientation(1000, NSLayoutConstraintOrientation.Horizontal);
        return button;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ScopeChanged = null;
            DoneClicked = null;
            TagRemoved = null;
            ClearAllClicked = null;
        }
        base.Dispose(disposing);
    }
}
