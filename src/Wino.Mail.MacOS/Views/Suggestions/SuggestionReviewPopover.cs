using System.Collections.Specialized;
using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Suggestions;

/// <summary>
/// The review popover (Windows SuggestionReviewFlyout): every detail the local model found in the input, one row per
/// field with a check box, the field's symbol, the value and "field · from 'words'", and a button that mutes the words.
/// A check box applies or leaves out its field at once. Up and Down move between rows, Space toggles, Return and Esc
/// close it and keep what the boxes say; a click outside does the same.
/// </summary>
internal sealed class SuggestionReviewPopover : NSPopover
{
    private const double ContentWidth = 320;

    private readonly SmartSuggestionSource _source;
    private readonly ReviewRows _rows;
    private readonly List<(SuggestionItemViewModel Item, NSButton Check, PropertyChangedEventHandler Handler)> _observed = [];

    public SuggestionReviewPopover(SmartSuggestionSource source)
    {
        _source = source;
        Behavior = NSPopoverBehavior.Transient;
        Animates = !NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion;

        var sparkle = WinoStyle.SymbolView("sparkles", null, 13, WinoStyle.SecondaryText);
        var title = WinoStyle.Label(Translator.SmartSuggestion_ReviewTitle, WinoStyle.BodyStrong);
        var header = WinoLayout.HStack(8, sparkle, title);

        var hint = WinoStyle.Label(Translator.SmartSuggestion_ReviewWaitsHint, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        hint.PreferredMaxLayoutWidth = (nfloat)(ContentWidth - 32);
        hint.Hidden = source.IsReviewLive;

        _rows = new ReviewRows(this);

        var done = new NSButton { Title = Translator.Buttons_Done, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        if (!source.IsReviewLive) done.KeyEquivalent = "\r";
        done.Activated += (_, _) => _source.CompleteReviewCommand.Execute(null);
        var footer = WinoLayout.HStack(0, WinoLayout.Spacer(), done);

        var stack = WinoLayout.VStack(12, WinoLayout.VStack(4, header, hint), _rows, footer);
        stack.Alignment = NSLayoutAttribute.Leading;
        stack.DetachesHiddenViews = true;
        stack.EdgeInsets = new NSEdgeInsets(14, 16, 16, 16);
        _rows.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor, 1, -32).Active = true;
        footer.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor, 1, -32).Active = true;

        var root = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(stack, root);
        root.WidthAnchor.ConstraintEqualTo((nfloat)ContentWidth).Active = true;
        WinoAccessibility.Label(root, Translator.SmartSuggestion_ReviewTitle);
        root.AccessibilityRole = NSAccessibilityRoles.GroupRole;
        ContentViewController = new NSViewController { View = root };

        _source.Items.CollectionChanged += ItemsChanged;
        RebuildRows();
    }

    /// <summary>Puts keyboard focus on the first row, for a popover the user opened.</summary>
    public void FocusRows()
    {
        if (_rows.Window is not { } window) return;
        window.MakeKeyWindow();
        window.MakeFirstResponder(_rows);
    }

    private void ItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildRows();

    private void RebuildRows()
    {
        Unobserve();
        _rows.Clear();

        foreach (var item in _source.Items)
        {
            var row = new ReviewRow(item, () => _source.MuteItemCommand.Execute(item));
            PropertyChangedEventHandler handler = (_, e) =>
            {
                if (e.PropertyName == nameof(SuggestionItemViewModel.IsAccepted))
                    row.Check.State = item.IsAccepted ? NSCellStateValue.On : NSCellStateValue.Off;
            };
            item.PropertyChanged += handler;
            _observed.Add((item, row.Check, handler));
            _rows.Add(row);
        }

        _rows.SelectFirstIfNone();
    }

    private void Unobserve()
    {
        foreach (var (item, _, handler) in _observed)
            item.PropertyChanged -= handler;

        _observed.Clear();
    }

    private void CompleteFromKeyboard() => _source.CompleteReviewCommand.Execute(null);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _source.Items.CollectionChanged -= ItemsChanged;
            Unobserve();
        }

        base.Dispose(disposing);
    }

    /// <summary>One detail: check box, symbol, value over "field · from 'words'", and the mute button.</summary>
    private sealed class ReviewRow : NSView
    {
        public ReviewRow(SuggestionItemViewModel item, Action mute)
        {
            Item = item;
            TranslatesAutoresizingMaskIntoConstraints = false;
            WantsLayer = true;
            Layer!.CornerRadius = 6;

            Check = NSButton.CreateCheckbox(string.Empty, () => { });
            Check.TranslatesAutoresizingMaskIntoConstraints = false;
            Check.State = item.IsAccepted ? NSCellStateValue.On : NSCellStateValue.Off;
            Check.RefusesFirstResponder = true;
            WinoAccessibility.Label(Check, item.AutomationName);
            Check.Activated += (_, _) => item.IsAccepted = Check.State == NSCellStateValue.On;

            var icon = WinoStyle.SymbolView(SymbolFor(item.Field), null, 14, WinoStyle.SecondaryText);
            icon.WidthAnchor.ConstraintEqualTo(18).Active = true;

            var value = WinoStyle.Label(item.ValueText, WinoStyle.Body);
            var detail = WinoStyle.Label(item.DetailText, WinoStyle.Caption, WinoStyle.SecondaryText);
            value.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            detail.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            var text = WinoLayout.VStack(1, value, detail);
            text.Alignment = NSLayoutAttribute.Leading;
            text.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);

            var views = new List<NSView> { Check, icon, text, WinoLayout.Spacer() };
            if (item.CanMute)
            {
                var muteButton = new NSButton
                {
                    Bordered = false,
                    Title = string.Empty,
                    Image = WinoStyle.Symbol("eye.slash", item.MuteText, 12),
                    ImagePosition = NSCellImagePosition.ImageOnly,
                    ContentTintColor = WinoStyle.SecondaryText,
                    ToolTip = item.MuteText,
                    RefusesFirstResponder = true,
                    TranslatesAutoresizingMaskIntoConstraints = false
                };
                WinoAccessibility.Label(muteButton, item.MuteText);
                WinoLayout.Size(muteButton, 24, 24);
                muteButton.Activated += (_, _) => mute();
                views.Add(muteButton);
            }

            var row = WinoLayout.HStack(8, [.. views]);
            row.Alignment = NSLayoutAttribute.CenterY;
            row.EdgeInsets = new NSEdgeInsets(5, 6, 5, 4);
            WinoLayout.Fill(row, this);
        }

        public SuggestionItemViewModel Item { get; }

        public NSButton Check { get; }

        public void SetSelected(bool selected, bool focused)
            => Layer!.BackgroundColor = !selected ? null
                : focused ? NSColor.ControlAccent.ColorWithAlphaComponent(0.18f).CGColor
                : NSColor.QuaternaryLabel.CGColor;

        public void Toggle()
        {
            Check.State = Check.State == NSCellStateValue.On ? NSCellStateValue.Off : NSCellStateValue.On;
            Item.IsAccepted = Check.State == NSCellStateValue.On;
        }

        public override void MouseDown(NSEvent theEvent)
        {
            // A click anywhere on the row toggles it, like a click on its label.
            Toggle();
        }

        private static string SymbolFor(SuggestionField field) => field switch
        {
            SuggestionField.When => "calendar",
            SuggestionField.Repeat => "repeat",
            SuggestionField.Location => "mappin.and.ellipse",
            SuggestionField.Priority => "exclamationmark",
            _ => "character.cursor.ibeam"
        };
    }

    /// <summary>The rows as one keyboard stop: Up and Down move the selection, Space toggles, Return and Esc close.</summary>
    private sealed class ReviewRows : NSStackView
    {
        private readonly SuggestionReviewPopover _owner;
        private readonly List<ReviewRow> _rows = [];
        private int _selected = -1;
        private bool _focused;

        public ReviewRows(SuggestionReviewPopover owner)
        {
            _owner = owner;
            Orientation = NSUserInterfaceLayoutOrientation.Vertical;
            Spacing = 2;
            Alignment = NSLayoutAttribute.Leading;
            TranslatesAutoresizingMaskIntoConstraints = false;
        }

        public override bool AcceptsFirstResponder() => _rows.Count > 0;

        public override bool BecomeFirstResponder()
        {
            _focused = true;
            SelectFirstIfNone();
            Paint();
            return true;
        }

        public override bool ResignFirstResponder()
        {
            _focused = false;
            Paint();
            return true;
        }

        public void Clear()
        {
            foreach (var row in _rows)
            {
                RemoveArrangedSubview(row);
                row.RemoveFromSuperview();
                row.Dispose();
            }

            _rows.Clear();
        }

        public void Add(ReviewRow row)
        {
            _rows.Add(row);
            AddArrangedSubview(row);
            row.WidthAnchor.ConstraintEqualTo(WidthAnchor).Active = true;
        }

        public void SelectFirstIfNone()
        {
            if (_rows.Count == 0) _selected = -1;
            else if (_selected < 0 || _selected >= _rows.Count) _selected = 0;
            Paint();
        }

        public override void KeyDown(NSEvent theEvent)
        {
            switch (theEvent.KeyCode)
            {
                case 125: Move(1); return;
                case 126: Move(-1); return;
                case 49 when _selected >= 0: _rows[_selected].Toggle(); return;
                case 36 or 76 or 53: _owner.CompleteFromKeyboard(); return;
                default: base.KeyDown(theEvent); return;
            }
        }

        private void Move(int delta)
        {
            if (_rows.Count == 0) return;
            _selected = Math.Clamp(_selected + delta, 0, _rows.Count - 1);
            Paint();
        }

        private void Paint()
        {
            for (var index = 0; index < _rows.Count; index++)
                _rows[index].SetSelected(index == _selected, _focused);
        }

        public override void DrawFocusRingMask() { }

        public override CGRect FocusRingMaskBounds => CGRect.Empty;
    }
}
