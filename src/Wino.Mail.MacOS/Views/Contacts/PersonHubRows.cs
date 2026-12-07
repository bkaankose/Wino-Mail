using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using AppKit;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Contacts;

/// <summary>
/// Keeps a vertical stack in step with an <see cref="ObservableCollection{T}"/>: rows are inserted, moved and
/// removed at the collection's indexes, so a hub update never rebuilds the list.
/// </summary>
internal sealed class PersonHubRowList<TItem> : IDisposable where TItem : class
{
    private readonly ObservableCollection<TItem> _items;
    private readonly Func<TItem, PersonHubRowView> _create;
    private bool _disposed;

    public PersonHubRowList(ObservableCollection<TItem> items, Func<TItem, PersonHubRowView> create)
    {
        _items = items;
        _create = create;
        Stack = WinoLayout.VStack(0);
        Stack.Alignment = NSLayoutAttribute.Leading;
        _items.CollectionChanged += ItemsChanged;
        Reset();
    }

    public NSStackView Stack { get; }

    /// <summary>Raised after the rows changed, so the owner can refresh empty states and group headers.</summary>
    public event EventHandler? Changed;

    public IEnumerable<PersonHubRowView> Rows => Stack.ArrangedSubviews.OfType<PersonHubRowView>();

    private void ItemsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (_disposed) return;
        // The view model applies snapshots on the main thread; anything else falls back to a full pass on it.
        if (!NSThread.IsMain)
        {
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => { if (!_disposed) Reset(); });
            return;
        }

        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Add when args.NewItems is not null && args.NewStartingIndex >= 0:
                for (int index = 0; index < args.NewItems.Count; index++) Insert(args.NewStartingIndex + index, (TItem)args.NewItems[index]!);
                break;
            case NotifyCollectionChangedAction.Remove when args.OldItems is not null && args.OldStartingIndex >= 0:
                for (int index = 0; index < args.OldItems.Count; index++) RemoveAt(args.OldStartingIndex);
                break;
            case NotifyCollectionChangedAction.Move when args.OldStartingIndex >= 0 && args.NewStartingIndex >= 0:
                Move(args.OldStartingIndex, args.NewStartingIndex);
                break;
            case NotifyCollectionChangedAction.Replace when args.NewItems is not null && args.NewStartingIndex >= 0:
                for (int index = 0; index < args.NewItems.Count; index++)
                {
                    RemoveAt(args.NewStartingIndex + index);
                    Insert(args.NewStartingIndex + index, (TItem)args.NewItems[index]!);
                }
                break;
            default:
                Reset();
                break;
        }

        if (Stack.ArrangedSubviews.Length != _items.Count) Reset();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Insert(int index, TItem item)
    {
        var row = _create(item);
        Stack.InsertArrangedSubview(row, Math.Min(index, Stack.ArrangedSubviews.Length));
        row.WidthAnchor.ConstraintEqualTo(Stack.WidthAnchor).Active = true;
    }

    private void RemoveAt(int index)
    {
        var views = Stack.ArrangedSubviews;
        if (index < 0 || index >= views.Length) return;
        var view = views[index];
        Stack.RemoveArrangedSubview(view);
        view.RemoveFromSuperview();
        ViewTreeDisposal.DisposeTree(view);
    }

    private void Move(int from, int to)
    {
        var views = Stack.ArrangedSubviews;
        if (from < 0 || from >= views.Length) return;
        var view = views[from];
        // Leaving the view a subview keeps its width constraint to the stack.
        Stack.RemoveArrangedSubview(view);
        Stack.InsertArrangedSubview(view, Math.Min(to, Stack.ArrangedSubviews.Length));
    }

    private void Reset()
    {
        foreach (var view in Stack.ArrangedSubviews)
        {
            Stack.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
            ViewTreeDisposal.DisposeTree(view);
        }
        for (int index = 0; index < _items.Count; index++) Insert(index, _items[index]);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _items.CollectionChanged -= ItemsChanged;
        Changed = null;
    }
}

/// <summary>A hub row: hover fill, click to invoke, right-click menu. Rows release their item subscriptions in <see cref="NSObject.Dispose()"/>.</summary>
internal class PersonHubRowView : WinoSurfaceView
{
    private static readonly NSColor HoverFill = WinoStyle.RowHoverFill;
    private readonly bool _interactive;

    public PersonHubRowView(bool interactive)
    {
        _interactive = interactive;
        TranslatesAutoresizingMaskIntoConstraints = false;
        CornerRadius = WinoStyle.ControlRadius;
        if (!interactive) return;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.ButtonRole;
        // A popover window is not key while the reader keeps focus; the hover must follow the mouse anyway.
        AddTrackingArea(new NSTrackingArea(Bounds, NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.ActiveAlways | NSTrackingAreaOptions.InVisibleRect, this, null));
    }

    public Action? Invoked { get; set; }

    public override void MouseEntered(NSEvent theEvent) { if (_interactive) Fill = HoverFill; }

    public override void MouseExited(NSEvent theEvent) => Fill = null;

    public override void MouseDown(NSEvent theEvent)
    {
        if (!_interactive) base.MouseDown(theEvent);
    }

    public override void MouseUp(NSEvent theEvent)
    {
        if (!_interactive) { base.MouseUp(theEvent); return; }
        if (Bounds.Contains(ConvertPointFromView(theEvent.LocationInWindow, null))) Invoked?.Invoke();
    }

    public override bool AccessibilityPerformPress()
    {
        if (!_interactive) return false;
        Invoked?.Invoke();
        return true;
    }

    protected static NSButton IconButton(WinoIconGlyph glyph, string tooltip)
    {
        var button = new NSButton
        {
            Bordered = false,
            Image = WinoIcons.Image(glyph, 14, null, tooltip),
            ImagePosition = NSCellImagePosition.ImageOnly,
            ToolTip = tooltip,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(button, tooltip);
        WinoLayout.Size(button, 26, 24);
        return button;
    }

    protected static NSTextField Text(string? value, NSFont font, NSColor? color = null)
    {
        var label = WinoStyle.Label(value, font, color);
        label.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        label.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        return label;
    }

    protected static NSTextField Fixed(string? value, NSFont font, NSColor? color = null)
    {
        var label = WinoStyle.Label(value, font, color);
        label.SetContentCompressionResistancePriority(760, NSLayoutConstraintOrientation.Horizontal);
        label.SetContentHuggingPriorityForOrientation(760, NSLayoutConstraintOrientation.Horizontal);
        return label;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Invoked = null;
            if (Menu is { } menu) WinoMenus.DisposeTree(menu);
        }
        base.Dispose(disposing);
    }
}

/// <summary>An email address, phone number or postal address with a Copy button.</summary>
internal sealed class PersonHubContactLineRow : PersonHubRowView
{
    private readonly string _value;
    private readonly Action<string> _copy;

    public PersonHubContactLineRow(PersonHubContactLineViewModel line, Action<string> copy, Action<string>? sendMail) : base(false)
    {
        _value = line.Value;
        _copy = copy;
        var glyph = line.Kind switch
        {
            PersonHubContactLineKind.Phone => WinoIconGlyph.Phone,
            PersonHubContactLineKind.PostalAddress => WinoIconGlyph.Location,
            _ => WinoIconGlyph.Mail
        };
        var icon = new WinoIconView(glyph, 14, WinoStyle.SecondaryText);
        var value = WinoStyle.Label(line.Value, WinoStyle.Body, WinoStyle.PrimaryText, line.Kind == PersonHubContactLineKind.PostalAddress ? 0 : 1);
        value.Selectable = true;
        value.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        value.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        if (line.Kind != PersonHubContactLineKind.PostalAddress) value.LineBreakMode = NSLineBreakMode.TruncatingMiddle;
        var text = WinoLayout.VStack(0, value);
        if (!string.IsNullOrWhiteSpace(line.Label)) text.InsertArrangedSubview(WinoStyle.Label(line.Label, WinoStyle.Caption, WinoStyle.SecondaryText), 0);
        var copyButton = IconButton(WinoIconGlyph.Copy, line.CopyActionText);
        copyButton.OnActivated(this, static row => row._copy(row._value));
        var stack = WinoLayout.HStack(8, icon, text, copyButton);
        WinoLayout.Fill(stack, this, 4, 4, 4, 2);
        ToolTip = line.Value;
        WinoAccessibility.Label(this, line.ToString());

        Menu = new NSMenu { AutoEnablesItems = false };
        Menu.AddItem(new NSMenuItem(line.CopyActionText, (_, _) => copy(line.Value)) { Image = WinoIcons.Image(WinoIconGlyph.Copy, 16) });
        if (sendMail is not null && line.Kind == PersonHubContactLineKind.Email)
            Menu.AddItem(new NSMenuItem(Translator.ContactAction_SendMail, (_, _) => sendMail(line.Value)) { Image = WinoIcons.Image(WinoIconGlyph.Mail, 16) });
    }
}

/// <summary>A message: sender and date, subject, preview, and the account when the rows span accounts.</summary>
internal sealed class PersonHubMessageRow : PersonHubRowView
{
    private readonly PersonHubMessageRowViewModel _message;
    private readonly NSTextField _sender;
    private readonly NSTextField _account;
    private readonly WinoSurfaceView _unreadDot;

    public PersonHubMessageRow(PersonHubMessageRowViewModel message, bool showAccount) : base(true)
    {
        _message = message;
        _sender = Text(message.SenderName, WinoStyle.Body);
        _unreadDot = new WinoSurfaceView { Fill = WinoStyle.Accent, CornerRadius = 3.5 };
        WinoLayout.Size(_unreadDot, 7, 7);
        var attachment = new WinoIconView(WinoIconGlyph.Attachment, 12, WinoStyle.SecondaryText) { Hidden = !message.HasAttachments };
        var date = Fixed(message.DateText, WinoStyle.Caption, WinoStyle.SecondaryText);
        var top = WinoLayout.HStack(5, _unreadDot, _sender, attachment, date);
        var subject = Text(message.Subject, NSFont.SystemFontOfSize(12));
        var preview = Text(message.PreviewText, WinoStyle.Caption, WinoStyle.SecondaryText);
        preview.Hidden = string.IsNullOrWhiteSpace(message.PreviewText);
        _account = Text(message.AccountName, WinoStyle.Caption, WinoStyle.TertiaryText);
        var column = WinoLayout.VStack(1, top, subject, preview, _account);
        foreach (var line in new NSView[] { top, subject, preview, _account })
            line.WidthAnchor.ConstraintEqualTo(column.WidthAnchor).Active = true;
        WinoLayout.Fill(column, this, 6, 8, 6, 8);
        ToolTip = message.Subject;
        WinoAccessibility.Label(this, message.ToString());
        SetShowAccount(showAccount);
        ApplyRead();
        _message.PropertyChanged += MessageChanged;
    }

    public void SetShowAccount(bool show) => _account.Hidden = !show || string.IsNullOrWhiteSpace(_message.AccountName);

    private void MessageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (null or "" or nameof(PersonHubMessageRowViewModel.IsRead))) return;
        if (NSThread.IsMain) ApplyRead();
        else BeginInvokeOnMainThread(ApplyRead);
    }

    private void ApplyRead()
    {
        if (Handle == IntPtr.Zero) return;
        _sender.Font = _message.IsRead ? WinoStyle.Body : WinoStyle.BodyStrong;
        _unreadDot.Hidden = _message.IsRead;
    }

    public void RefreshAccent() => _unreadDot.Fill = WinoStyle.Accent;

    protected override void Dispose(bool disposing)
    {
        if (disposing) _message.PropertyChanged -= MessageChanged;
        base.Dispose(disposing);
    }
}

/// <summary>A file: the type icon, name, size and type, the message it came from, and Open, Save and Open message.</summary>
internal sealed class PersonHubFileRow : PersonHubRowView
{
    private readonly PersonHubFileRowViewModel _file;
    private readonly Action<PersonHubFileRowViewModel> _open;
    private readonly Action<PersonHubFileRowViewModel> _save;
    private readonly Action<PersonHubFileRowViewModel> _openMail;
    private readonly NSTextField _account;
    private readonly NSProgressIndicator _busy;
    private readonly NSStackView _buttons;

    public PersonHubFileRow(PersonHubFileRowViewModel file, bool showAccount, Action<PersonHubFileRowViewModel> open,
        Action<PersonHubFileRowViewModel> save, Action<PersonHubFileRowViewModel> openMail) : base(true)
    {
        _file = file;
        _open = open;
        _save = save;
        _openMail = openMail;
        var icon = AttachmentFileIcons.ImageView(file.FileName, 28);
        var name = Text(file.FileName, NSFont.SystemFontOfSize(12, NSFontWeight.Semibold));
        name.LineBreakMode = NSLineBreakMode.TruncatingMiddle;
        var details = Text(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
        details.AttributedStringValue = Details(file);
        var source = Text(string.Format(Translator.PersonHub_FileFromMail, file.MailSubject), WinoStyle.Caption, WinoStyle.SecondaryText);
        source.Hidden = string.IsNullOrWhiteSpace(file.MailSubject);
        _account = Text(file.AccountName, WinoStyle.Caption, WinoStyle.TertiaryText);
        var column = WinoLayout.VStack(1, name, details, source, _account);
        foreach (var line in new NSView[] { name, details, source, _account })
            line.WidthAnchor.ConstraintEqualTo(column.WidthAnchor).Active = true;
        column.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);

        var openButton = IconButton(WinoIconGlyph.Open, Translator.Buttons_Open);
        openButton.OnActivated(this, static row => row._open(row._file));
        var saveButton = IconButton(WinoIconGlyph.Save, Translator.Buttons_Save);
        saveButton.OnActivated(this, static row => row._save(row._file));
        var mailButton = IconButton(WinoIconGlyph.Mail, Translator.PersonHub_OpenSourceMail);
        mailButton.OnActivated(this, static row => row._openMail(row._file));
        _buttons = WinoLayout.HStack(0, openButton, saveButton, mailButton);
        _busy = new NSProgressIndicator { Style = NSProgressIndicatorStyle.Spinning, Indeterminate = true, ControlSize = NSControlSize.Small, IsDisplayedWhenStopped = false, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(_busy, 16, 16);

        var stack = WinoLayout.HStack(10, icon, column, _busy, _buttons);
        WinoLayout.Fill(stack, this, 6, 8, 6, 4);
        ToolTip = file.FileName;
        WinoAccessibility.Label(this, $"{file.FileName}, {file.DetailsText}");
        Invoked = () => open(file);

        Menu = new NSMenu { AutoEnablesItems = false };
        Menu.AddItem(new NSMenuItem(Translator.Buttons_Open, (_, _) => open(file)) { Image = WinoIcons.Image(WinoIconGlyph.Open, 16) });
        Menu.AddItem(new NSMenuItem(Translator.Buttons_Save, (_, _) => save(file)) { Image = WinoIcons.Image(WinoIconGlyph.Save, 16) });
        Menu.AddItem(new NSMenuItem(Translator.PersonHub_OpenSourceMail, (_, _) => openMail(file)) { Image = WinoIcons.Image(WinoIconGlyph.Mail, 16) });

        SetShowAccount(showAccount);
        ApplyBusy();
        _file.PropertyChanged += FileChanged;
    }

    private static NSAttributedString Details(PersonHubFileRowViewModel file)
    {
        var secondary = new NSStringAttributes { Font = WinoStyle.Caption, ForegroundColor = WinoStyle.SecondaryText };
        var text = new NSMutableAttributedString();
        text.Append(new NSAttributedString(file.ReadableSize, secondary));
        if (!string.IsNullOrEmpty(file.FileExtensionLabel))
        {
            text.Append(new NSAttributedString(" · ", secondary));
            text.Append(new NSAttributedString(file.FileExtensionLabel,
                new NSStringAttributes { Font = WinoStyle.CaptionStrong, ForegroundColor = WinoStyle.Hex(file.AccentColor) }));
        }
        if (!string.IsNullOrEmpty(file.DateText)) text.Append(new NSAttributedString($" · {file.DateText}", secondary));
        return text;
    }

    public void SetShowAccount(bool show) => _account.Hidden = !show || string.IsNullOrWhiteSpace(_file.AccountName);

    private void FileChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (null or "" or nameof(PersonHubFileRowViewModel.IsBusy))) return;
        if (NSThread.IsMain) ApplyBusy();
        else BeginInvokeOnMainThread(ApplyBusy);
    }

    private void ApplyBusy()
    {
        if (Handle == IntPtr.Zero) return;
        if (_file.IsBusy) _busy.StartAnimation(null);
        else _busy.StopAnimation(null);
        foreach (var button in _buttons.ArrangedSubviews.OfType<NSButton>()) button.Enabled = !_file.IsBusy;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _file.PropertyChanged -= FileChanged;
        base.Dispose(disposing);
    }
}

/// <summary>A meeting: the Upcoming or Recent heading on the first row of its group, title, time, place and the organizer badge.</summary>
internal sealed class PersonHubMeetingRow : PersonHubRowView
{
    private readonly NSTextField _group;

    public PersonHubMeetingRow(PersonHubMeetingRowViewModel meeting) : base(true)
    {
        Meeting = meeting;
        _group = WinoStyle.Label(meeting.GroupTitle, WinoStyle.CaptionStrong, WinoStyle.SecondaryText);
        var title = Text(meeting.Title, WinoStyle.Body);
        var line = WinoLayout.HStack(6, title);
        if (meeting.IsPersonOrganizer)
        {
            var badge = new WinoSurfaceView { Fill = WinoStyle.SubtleFill, CornerRadius = 4 };
            var badgeText = WinoStyle.Label(Translator.PersonHub_OrganizerBadge, WinoStyle.CaptionStrong, WinoStyle.SecondaryText);
            WinoLayout.Fill(badgeText, badge, 1, 6, 1, 6);
            badge.SetContentCompressionResistancePriority(760, NSLayoutConstraintOrientation.Horizontal);
            line.AddArrangedSubview(badge);
        }
        var when = Text(meeting.WhenText, WinoStyle.Caption, WinoStyle.SecondaryText);
        var placeText = string.Join(" · ", new[] { meeting.Location, meeting.CalendarName }.Where(static part => !string.IsNullOrWhiteSpace(part)));
        var place = Text(placeText, WinoStyle.Caption, WinoStyle.TertiaryText);
        place.Hidden = placeText.Length == 0;
        var icon = new WinoIconView(WinoIconGlyph.Calendar, 14, WinoStyle.SecondaryText);
        var column = WinoLayout.VStack(1, line, when, place);
        foreach (var view in new NSView[] { line, when, place }) view.WidthAnchor.ConstraintLessThanOrEqualTo(column.WidthAnchor).Active = true;
        var body = WinoLayout.HStack(8, icon, column);
        body.Alignment = NSLayoutAttribute.Top;
        var stack = WinoLayout.VStack(4, _group, body);
        body.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor).Active = true;
        WinoLayout.Fill(stack, this, 6, 8, 6, 8);
        WinoAccessibility.Label(this, meeting.ToString());
        ToolTip = meeting.Title;
    }

    public PersonHubMeetingRowViewModel Meeting { get; }

    public bool ShowsGroup
    {
        get => !_group.Hidden;
        set => _group.Hidden = !value;
    }
}
