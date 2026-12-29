using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.SearchBar;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>The Smart Search answer above the mails it comes from, or why there is no answer.</summary>
internal sealed class SmartSearchCard : NSView
{
    private const double MaximumMessageHeight = 220;
    private const int LabelInset = 2;
    private const double GlyphSize = 14;
    private const double CloseSize = 20;
    private const double HeaderSpacing = 6;

    private readonly NSStackView _stack;
    private readonly NSTextField _title;
    private readonly NSTextField _message;
    private readonly NSScrollView _messageScroll;
    private readonly NSLayoutConstraint _messageHeight;
    private readonly NSTextField _note;
    private readonly NSButton _action;
    private readonly NSButton _person;
    private readonly NSStackView _picker;
    private readonly NSTextField _pickerTitle;
    private readonly NSStackView _people;
    private readonly NSTextField _pickerNote;

    public SmartSearchCard(Action action, Action close, Action togglePicker)
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        _title = WinoStyle.Label(string.Empty, WinoStyle.CaptionStrong, WinoStyle.PrimaryText, 0);
        _title.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        var closeButton = new NSButton
        {
            Image = WinoIcons.Image(WinoIconGlyph.Dismiss, 10), Bordered = false, ContentTintColor = WinoStyle.SecondaryText,
            ToolTip = Translator.SearchBar_Close, TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Size(closeButton, CloseSize, CloseSize);
        WinoAccessibility.Label(closeButton, Translator.SearchBar_Close);
        closeButton.Activated += (_, _) => close();
        var header = WinoLayout.HStack(HeaderSpacing, new WinoIconView(WinoIconGlyph.Sparkle, GlyphSize, WinoSmartSearchStyle.Text) { Colorful = false }, _title, closeButton);

        _message = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.PrimaryText, 0);
        _message.Selectable = true;
        _message.TranslatesAutoresizingMaskIntoConstraints = true;
        _messageScroll = new NSScrollView
        {
            DrawsBackground = false,
            HasVerticalScroller = true,
            AutohidesScrollers = true,
            BorderType = NSBorderType.NoBorder,
            DocumentView = _message,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        _messageHeight = _messageScroll.HeightAnchor.ConstraintEqualTo(0);
        _messageHeight.Active = true;

        _note = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        _action = new NSButton { BezelStyle = NSBezelStyle.Push, TranslatesAutoresizingMaskIntoConstraints = false };
        _action.Activated += (_, _) => action();

        _person = new NSButton
        {
            BezelStyle = NSBezelStyle.Push, ControlSize = NSControlSize.Small, Font = WinoStyle.Caption, ImagePosition = NSCellImagePosition.ImageLeading,
            LineBreakMode = NSLineBreakMode.TruncatingTail, TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true
        };
        _person.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        _person.Activated += (_, _) => togglePicker();

        _pickerTitle = WinoStyle.Label(string.Empty, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
        _people = WinoLayout.VStack(0);
        _pickerNote = WinoStyle.Label(Translator.SmartSearch_Person_Remembered, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        _picker = WinoLayout.VStack(4, _pickerTitle, _people, _pickerNote);
        _picker.Hidden = true;
        foreach (var view in new NSView[] { _pickerTitle, _people, _pickerNote })
            view.WidthAnchor.ConstraintEqualTo(_picker.WidthAnchor).Active = true;

        var surface = new WinoSurfaceView { Fill = WinoStyle.SubtleFill, CornerRadius = 4 };
        _stack = WinoLayout.VStack(6, header, _person, _messageScroll, _picker, _note, _action);
        foreach (var view in new NSView[] { header, _messageScroll, _picker, _note })
            view.WidthAnchor.ConstraintEqualTo(_stack.WidthAnchor).Active = true;
        _person.WidthAnchor.ConstraintLessThanOrEqualTo(_stack.WidthAnchor).Active = true;
        WinoLayout.Fill(_stack, surface, 10, 12, 10, 12);
        WinoLayout.Fill(surface, this, 6, 4, 4, 4);
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.GroupRole;
    }

    public void Show(string title, string message, string note, string actionText)
    {
        var announcement = title != _title.StringValue || message != _message.StringValue ? $"{title}. {message}" : null;
        _title.StringValue = title;
        AccessibilityLabel = title;
        _message.StringValue = message;
        _messageScroll.Hidden = message.Length == 0;
        _note.StringValue = note;
        _note.Hidden = note.Length == 0;
        _action.Title = actionText;
        _action.Hidden = actionText.Length == 0;
        MeasureMessage();
        if (announcement is not null && Window is not null)
            NSAccessibility.PostNotification(this, new NSString("AXAnnouncementRequested"),
                NSDictionary.FromObjectAndKey(new NSString(announcement), NSAccessibilityNotificationUserInfoKeys.AnnouncementKey));
    }

    /// <summary>Whom the answer is about, and the rows to change it. An empty text hides the button.</summary>
    public void ShowPeople(string personText, bool isEverybody, bool isPickerVisible, string pickerTitle, IReadOnlyList<SmartSearchPersonItem> people)
    {
        _person.Title = personText;
        _person.Image = WinoIcons.Image(isEverybody ? WinoIconGlyph.People : WinoIconGlyph.Person, 12);
        _person.Hidden = personText.Length == 0;
        _pickerTitle.StringValue = pickerTitle;
        foreach (var row in _people.ArrangedSubviews)
        {
            _people.RemoveArrangedSubview(row);
            row.RemoveFromSuperview();
            row.Dispose();
        }

        if (isPickerVisible)
        {
            foreach (var item in people)
            {
                var row = new SmartSearchPersonRow(item);
                _people.AddArrangedSubview(row);
                row.WidthAnchor.ConstraintEqualTo(_people.WidthAnchor).Active = true;
            }
        }

        _picker.Hidden = !isPickerVisible;
        NeedsLayout = true;
    }

    public override void Layout()
    {
        base.Layout();
        MeasureMessage();
        if (_stack.Frame.Width <= GlyphSize + CloseSize + 2 * HeaderSpacing) return;
        _title.PreferredMaxLayoutWidth = _stack.Frame.Width - (nfloat)(GlyphSize + CloseSize + 2 * HeaderSpacing);
        _note.PreferredMaxLayoutWidth = _pickerTitle.PreferredMaxLayoutWidth = _pickerNote.PreferredMaxLayoutWidth = _stack.Frame.Width;
    }

    private void MeasureMessage()
    {
        if (_messageScroll.Hidden) return;
        var width = _messageScroll.Frame.Width;
        if (width <= 0) return;
        var height = (nfloat)Math.Ceiling(_message.Cell.CellSizeForBounds(new CGRect(0, 0, width + 2 * LabelInset, 10000)).Height);
        // A label draws its text 2 pt inside its frame; Auto Layout hides that for the other labels of the card.
        _message.Frame = new CGRect(-LabelInset, 0, width + 2 * LabelInset, height);
        _messageHeight.Constant = (nfloat)Math.Min(height, MaximumMessageHeight);
    }
}
