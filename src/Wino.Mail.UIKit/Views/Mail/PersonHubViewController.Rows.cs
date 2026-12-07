using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CoreGraphics;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Mail;

/// <summary>The person hub's rows: contact lines, messages, files and meetings.</summary>
public sealed partial class PersonHubViewController
{
    private PersonHubRowView ContactLineRow(PersonHubContactLineViewModel line)
    {
        var row = new PersonHubRowView();
        var glyph = line.Kind switch
        {
            PersonHubContactLineKind.Phone => WinoIconGlyph.Phone,
            PersonHubContactLineKind.PostalAddress => WinoIconGlyph.Location,
            _ => WinoIconGlyph.Mail
        };
        var icon = new WinoIconView(glyph, 18, WinoStyle.Accent);
        WinoLayout.Size(icon, 22, 22);
        var label = WinoStyle.Label(line.Label, WinoStyle.Caption, WinoStyle.SecondaryText);
        label.Hidden = string.IsNullOrEmpty(line.Label);
        var value = WinoStyle.Label(line.Value, WinoStyle.Subheadline, WinoStyle.PrimaryText, line.Kind == PersonHubContactLineKind.PostalAddress ? 0 : 1);
        value.LineBreakMode = line.Kind == PersonHubContactLineKind.Email ? UILineBreakMode.MiddleTruncation : UILineBreakMode.TailTruncation;
        var text = WinoLayout.VStack(1, label, value);
        WinoLayout.Priorities(text, UILayoutConstraintAxis.Horizontal, 1, 250);
        var copy = new WinoIconView(WinoIconGlyph.Copy, 16, WinoStyle.TertiaryText);
        WinoLayout.Size(copy, 20, 20);
        row.SetContent(WinoLayout.HStack(12, icon, text, WinoLayout.Spacer(), copy));

        var payload = line.Value;
        row.PrimaryActionTriggered += (_, _) => Observe(_viewModel.CopyAddressCommand.ExecuteAsync(payload));
        row.Menu = () =>
        {
            var actions = new List<UIMenuElement>
            {
                UIAction.Create(line.CopyActionText, WinoIcons.Image(WinoIconGlyph.Copy, 18), null, _ => Observe(_viewModel.CopyAddressCommand.ExecuteAsync(payload)))
            };
            if (line.Kind == PersonHubContactLineKind.Email)
                actions.Add(UIAction.Create(Translator.ContactAction_SendMail, WinoIcons.Image(WinoIconGlyph.Mail, 18), null, _ => Observe(_viewModel.SendMailCommand.ExecuteAsync(payload))));
            return UIMenu.Create(actions.ToArray());
        };
        WinoAccessibility.Element(row, UIAccessibilityTrait.Button, line.ToString());
        row.AccessibilityHint = line.CopyActionText;
        return row;
    }

    private PersonHubRowView MessageRow(PersonHubMessageRowViewModel message)
    {
        var row = new PersonHubRowView();
        var sender = WinoStyle.Label(message.SenderName, WinoStyle.Subheadline, WinoStyle.PrimaryText);
        WinoLayout.Priorities(sender, UILayoutConstraintAxis.Horizontal, 1, 250);
        var attachment = new WinoIconView(WinoIconGlyph.Attachment, 14, WinoStyle.SecondaryText) { Hidden = !message.HasAttachments };
        WinoLayout.Size(attachment, 16, 16);
        var date = WinoStyle.Label(message.DateText, WinoStyle.Caption, WinoStyle.SecondaryText);
        WinoLayout.Priorities(date, UILayoutConstraintAxis.Horizontal, 1000, 1000);
        var top = WinoLayout.HStack(6, sender, WinoLayout.Spacer(), attachment, date);
        top.Alignment = UIStackViewAlignment.FirstBaseline;

        var subject = WinoStyle.Label(message.Subject, WinoStyle.Description, WinoStyle.PrimaryText);
        var preview = WinoStyle.Label(message.PreviewText, WinoStyle.Description, WinoStyle.SecondaryText, 2);
        preview.Hidden = string.IsNullOrWhiteSpace(message.PreviewText);
        var account = WinoStyle.Label(message.AccountName, WinoStyle.Caption, WinoStyle.TertiaryText);
        var column = WinoLayout.VStack(2, top, subject, preview, account);
        column.Alignment = UIStackViewAlignment.Fill;
        row.SetContent(column);
        row.Account = account;
        row.SetShowsAccount(_viewModel.ShowAccountNames);
        _accountRows.Add(row);

        void ApplyRead()
        {
            sender.Font = message.IsRead ? WinoStyle.Subheadline : WinoStyle.Scaled(15, UIFontWeight.Semibold);
            subject.TextColor = message.IsRead ? WinoStyle.SecondaryText : WinoStyle.PrimaryText;
        }
        ApplyRead();
        row.Observe(message, nameof(PersonHubMessageRowViewModel.IsRead), ApplyRead);

        row.PrimaryActionTriggered += (_, _) => Observe(_viewModel.OpenMailCommand.ExecuteAsync(message));
        WinoAccessibility.Element(row, UIAccessibilityTrait.Button, message.ToString());
        row.Released += () => _accountRows.Remove(row);
        return row;
    }

    private PersonHubRowView FileRow(PersonHubFileRowViewModel file)
    {
        var row = new PersonHubRowView();
        var badge = AttachmentBadge.Create(file, 36);
        var name = WinoStyle.Label(file.FileName, WinoStyle.Scaled(15, UIFontWeight.Medium), WinoStyle.PrimaryText);
        name.LineBreakMode = UILineBreakMode.MiddleTruncation;
        var details = WinoStyle.Label($"{file.ReadableSize} · {file.DateText}", WinoStyle.Caption, WinoStyle.SecondaryText);
        var source = WinoStyle.Label(string.Format(Translator.PersonHub_FileFromMail, file.MailSubject), WinoStyle.Caption, WinoStyle.SecondaryText);
        source.Hidden = string.IsNullOrWhiteSpace(file.MailSubject);
        var account = WinoStyle.Label(file.AccountName, WinoStyle.Caption, WinoStyle.TertiaryText);
        var text = WinoLayout.VStack(1, name, details, source, account);
        text.Alignment = UIStackViewAlignment.Fill;
        WinoLayout.Priorities(text, UILayoutConstraintAxis.Horizontal, 1, 250);
        row.SetContent(WinoLayout.HStack(12, badge, text));
        row.Account = account;
        row.SetShowsAccount(_viewModel.ShowAccountNames);
        _accountRows.Add(row);

        var spinner = new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium) { TranslatesAutoresizingMaskIntoConstraints = false, HidesWhenStopped = true };
        var more = new UIButton(UIButtonType.Custom) { TranslatesAutoresizingMaskIntoConstraints = false, ShowsMenuAsPrimaryAction = true };
        var moreConfiguration = UIButtonConfiguration.PlainButtonConfiguration;
        moreConfiguration.Image = WinoIcons.TemplateImage(WinoIconGlyph.More, 18);
        moreConfiguration.BaseForegroundColor = WinoStyle.SecondaryText;
        more.Configuration = moreConfiguration;
        WinoLayout.Size(more, 44, 44);
        WinoAccessibility.Label(more, Translator.More);
        UIMenu Menu() => UIMenu.Create(
        [
            UIAction.Create(Translator.Buttons_Open, WinoIcons.Image(WinoIconGlyph.Open, 18), null, _ => Observe(_viewModel.OpenFileCommand.ExecuteAsync(file))),
            UIAction.Create(Translator.Buttons_Save, WinoIcons.Image(WinoIconGlyph.Save, 18), null, _ => Observe(_viewModel.SaveFileCommand.ExecuteAsync(file))),
            UIAction.Create(Translator.PersonHub_OpenSourceMail, WinoIcons.Image(WinoIconGlyph.Mail, 18), null, _ => Observe(_viewModel.OpenFileMailCommand.ExecuteAsync(file)))
        ]);
        more.Menu = Menu();
        row.SetTrailing(spinner, more);
        row.Menu = Menu;

        void ApplyBusy()
        {
            if (file.IsBusy) spinner.StartAnimating();
            else spinner.StopAnimating();
            more.Hidden = file.IsBusy;
            row.Enabled = !file.IsBusy;
            row.AccessibilityTraits = file.IsBusy ? UIAccessibilityTrait.Button | UIAccessibilityTrait.NotEnabled : UIAccessibilityTrait.Button;
        }
        ApplyBusy();
        row.Observe(file, nameof(PersonHubFileRowViewModel.IsBusy), ApplyBusy);

        row.PrimaryActionTriggered += (_, _) => Observe(_viewModel.OpenFileCommand.ExecuteAsync(file));
        row.AccessibilityLabel = string.IsNullOrWhiteSpace(file.MailSubject)
            ? $"{file.FileName}, {file.ReadableSize}, {file.DateText}"
            : $"{file.FileName}, {file.ReadableSize}, {file.DateText}, {string.Format(Translator.PersonHub_FileFromMail, file.MailSubject)}";
        row.IsAccessibilityElement = true;
        row.AccessibilityCustomActions =
        [
            new UIAccessibilityCustomAction(Translator.Buttons_Save, (Func<UIAccessibilityCustomAction, bool>)(_ => { Observe(_viewModel.SaveFileCommand.ExecuteAsync(file)); return true; })),
            new UIAccessibilityCustomAction(Translator.PersonHub_OpenSourceMail, (Func<UIAccessibilityCustomAction, bool>)(_ => { Observe(_viewModel.OpenFileMailCommand.ExecuteAsync(file)); return true; }))
        ];
        row.Released += () => _accountRows.Remove(row);
        return row;
    }

    private PersonHubRowView MeetingRow(PersonHubMeetingRowViewModel meeting)
    {
        var row = new PersonHubRowView();
        var icon = new WinoIconView(WinoIconGlyph.Calendar, 18, meeting.IsUpcoming ? WinoStyle.Accent : WinoStyle.SecondaryText);
        WinoLayout.Size(icon, 22, 22);
        var title = WinoStyle.Label(meeting.Title, WinoStyle.Subheadline, WinoStyle.PrimaryText);
        var when = WinoStyle.Label(meeting.WhenText, WinoStyle.Caption, WinoStyle.SecondaryText);
        var place = string.IsNullOrWhiteSpace(meeting.Location) ? meeting.CalendarName : meeting.Location;
        var detail = WinoStyle.Label(string.IsNullOrWhiteSpace(place) ? meeting.GroupTitle : $"{meeting.GroupTitle} · {place}", WinoStyle.Caption, WinoStyle.TertiaryText);
        var text = WinoLayout.VStack(1, title, when, detail);
        text.Alignment = UIStackViewAlignment.Fill;
        WinoLayout.Priorities(text, UILayoutConstraintAxis.Horizontal, 1, 250);
        var children = new List<UIView> { icon, text };
        if (meeting.IsPersonOrganizer)
        {
            var badge = new WinoSurfaceView { Fill = WinoStyle.Accent, CornerRadius = 4 };
            var badgeText = WinoStyle.Label(Translator.PersonHub_OrganizerBadge, WinoStyle.CaptionStrong, UIColor.White);
            WinoLayout.Fill(badgeText, badge, 1, 6, 1, 6);
            WinoLayout.Priorities(badge, UILayoutConstraintAxis.Horizontal, 1000, 1000);
            children.Add(badge);
        }
        row.SetContent(WinoLayout.HStack(12, children.ToArray()));
        row.PrimaryActionTriggered += (_, _) => Observe(_viewModel.OpenMeetingCommand.ExecuteAsync(meeting));
        var label = meeting.IsPersonOrganizer ? $"{meeting}, {Translator.PersonHub_OrganizerBadge}" : meeting.ToString();
        WinoAccessibility.Element(row, UIAccessibilityTrait.Button, $"{meeting.GroupTitle}, {label}");
        return row;
    }
}

/// <summary>
/// A tappable hub row: the content inset 10/16 with a highlight while pressed, an optional trailing view outside the
/// tap area (the file row's menu button), and a context menu. It follows one ViewModel property until it is released.
/// </summary>
internal sealed class PersonHubRowView : UIControl
{
    private readonly UIStackView _stack = WinoLayout.HStack(8);
    private readonly UIView _contentHost = new() { TranslatesAutoresizingMaskIntoConstraints = false, UserInteractionEnabled = false };
    private INotifyPropertyChanged? _observed;
    private PropertyChangedEventHandler? _handler;

    public PersonHubRowView()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        _stack.Alignment = UIStackViewAlignment.Center;
        _stack.AddArrangedSubview(_contentHost);
        WinoLayout.Priorities(_contentHost, UILayoutConstraintAxis.Horizontal, 1, 250);
        WinoLayout.Insets(_stack, 10, 16, 10, 8);
        WinoLayout.Fill(_stack, this);
        HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;
        AddInteraction(new UIContextMenuInteraction(new MenuInteraction(() => Menu?.Invoke())));
    }

    /// <summary>The account line, shown only while the hub's rows span several accounts.</summary>
    public UIView? Account { get; set; }

    public Func<UIMenu?>? Menu { get; set; }

    public event Action? Released;

    public void SetContent(UIView content)
    {
        content.TranslatesAutoresizingMaskIntoConstraints = false;
        WinoLayout.Fill(content, _contentHost, 0, 0, 0, 8);
    }

    public void SetTrailing(params UIView[] views)
    {
        foreach (var view in views) _stack.AddArrangedSubview(view);
    }

    public void SetShowsAccount(bool shows)
    {
        if (Account is UILabel label) label.Hidden = !shows || string.IsNullOrEmpty(label.Text);
    }

    public void Observe(INotifyPropertyChanged source, string propertyName, Action apply)
    {
        _handler = (_, args) =>
        {
            if (args.PropertyName != propertyName) return;
            if (NSThread.IsMain) apply();
            else BeginInvokeOnMainThread(apply);
        };
        _observed = source;
        source.PropertyChanged += _handler;
    }

    // Touches outside a trailing control belong to the row, so a tap anywhere on it opens the item.
    public override UIView? HitTest(CGPoint point, UIEvent? uievent)
    {
        var hit = base.HitTest(point, uievent);
        return hit is null || hit is UIControl ? hit : this;
    }

    public override bool Highlighted
    {
        get => base.Highlighted;
        set
        {
            base.Highlighted = value;
            BackgroundColor = value ? WinoStyle.SelectedFill : UIColor.Clear;
        }
    }

    public void Release()
    {
        if (_observed is not null && _handler is not null) _observed.PropertyChanged -= _handler;
        _observed = null;
        _handler = null;
        Menu = null;
        Released?.Invoke();
        Released = null;
    }
}

/// <summary>
/// Mirrors an <see cref="ObservableCollection{T}"/> into a stack of rows change by change: an insert, move or remove in
/// the ViewModel inserts, moves or removes one row, so the hub never rebuilds a list while the gatherer updates it.
/// </summary>
internal sealed class PersonHubRowList<T> : IDisposable where T : class
{
    private readonly ObservableCollection<T> _source;
    private readonly UIStackView _stack;
    private readonly Func<T, PersonHubRowView> _create;
    private readonly Action _changed;
    private bool _disposed;

    public PersonHubRowList(ObservableCollection<T> source, UIStackView stack, Func<T, PersonHubRowView> create, Action changed)
    {
        _source = source;
        _stack = stack;
        _create = create;
        _changed = changed;
        _source.CollectionChanged += SourceChanged;
        Reset();
    }

    private void SourceChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (_disposed) return;
        if (!NSThread.IsMain)
        {
            // Indices from another thread may be stale by the time the main thread runs; rebuild there instead.
            _stack.BeginInvokeOnMainThread(() => { if (!_disposed) { Reset(); _changed(); } });
            return;
        }

        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Add when args.NewItems is not null && args.NewStartingIndex >= 0:
                for (int offset = 0; offset < args.NewItems.Count; offset++)
                    _stack.InsertArrangedSubview(_create((T)args.NewItems[offset]!), (nuint)(args.NewStartingIndex + offset));
                break;
            case NotifyCollectionChangedAction.Remove when args.OldItems is not null && args.OldStartingIndex >= 0:
                for (int offset = 0; offset < args.OldItems.Count; offset++) RemoveAt(args.OldStartingIndex);
                break;
            case NotifyCollectionChangedAction.Move when args.OldStartingIndex >= 0 && args.NewStartingIndex >= 0 && args.OldStartingIndex < _stack.ArrangedSubviews.Length:
                var moved = _stack.ArrangedSubviews[args.OldStartingIndex];
                _stack.RemoveArrangedSubview(moved);
                _stack.InsertArrangedSubview(moved, (nuint)args.NewStartingIndex);
                break;
            case NotifyCollectionChangedAction.Replace when args.NewItems is not null && args.NewStartingIndex >= 0:
                for (int offset = 0; offset < args.NewItems.Count; offset++)
                {
                    RemoveAt(args.NewStartingIndex + offset);
                    _stack.InsertArrangedSubview(_create((T)args.NewItems[offset]!), (nuint)(args.NewStartingIndex + offset));
                }
                break;
            default:
                Reset();
                break;
        }

        if (_stack.ArrangedSubviews.Length != _source.Count) Reset();
        _changed();
    }

    private void RemoveAt(int index)
    {
        var views = _stack.ArrangedSubviews;
        if (index < 0 || index >= views.Length) return;
        var view = views[index];
        _stack.RemoveArrangedSubview(view);
        view.RemoveFromSuperview();
        if (view is PersonHubRowView row) row.Release();
        view.Dispose();
    }

    private void Reset()
    {
        while (_stack.ArrangedSubviews.Length > 0) RemoveAt(0);
        foreach (var item in _source) _stack.AddArrangedSubview(_create(item));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _source.CollectionChanged -= SourceChanged;
        foreach (var view in _stack.ArrangedSubviews)
            if (view is PersonHubRowView row) row.Release();
    }
}
