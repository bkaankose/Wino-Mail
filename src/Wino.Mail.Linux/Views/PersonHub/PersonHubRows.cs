using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;
using Wino.Presentation.Linux.Lists;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.PersonHub;

/// <summary>The rows of the person hub: contact lines, messages and meetings. Files are <see cref="PersonHubFileRow"/>.</summary>
internal static class PersonHubRows
{
    public static Gtk.Widget ContactLine(PersonHubViewModel hub, PersonHubContactLineViewModel line, BindingScope scope)
    {
        var label = Caption(line.Label);
        label.SetVisible(!string.IsNullOrEmpty(line.Label));
        var value = Gtk.Label.New(line.Value);
        value.SetXalign(0);
        value.SetSelectable(true);
        value.SetFocusable(false);
        value.SetEllipsize(line.Kind == PersonHubContactLineKind.PostalAddress ? Pango.EllipsizeMode.End : Pango.EllipsizeMode.Middle);
        value.SetTooltipText(line.Value);
        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        text.Append(label);
        text.Append(value);

        var glyph = line.Kind switch
        {
            PersonHubContactLineKind.Phone => WinoIconGlyph.Phone,
            PersonHubContactLineKind.PostalAddress => WinoIconGlyph.Location,
            _ => WinoIconGlyph.Mail,
        };
        var icon = WinoIcons.Label(glyph, 14);
        icon.AddCssClass("dim-label");
        icon.SetValign(Gtk.Align.Center);
        var copy = WinoIcons.Button(WinoIconGlyph.Copy, line.CopyActionText, 14);
        copy.SetValign(Gtk.Align.Center);
        scope.Own(GtkSignals.OnClicked(copy, () => hub.CopyAddressCommand.Execute(line.Value)));

        var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        row.SetMarginStart(4);
        row.Append(icon);
        row.Append(text);
        row.Append(copy);
        WinoA11y.Label(row, line.ToString());
        return row;
    }

    /// <param name="full">The Messages tab: the preview line too.</param>
    public static Gtk.Widget Message(PersonHubViewModel hub, PersonHubMessageRowViewModel message, BindingScope scope, IDispatcher dispatcher,
        Action<Exception> error, bool full)
    {
        var sender = Gtk.Label.New(message.SenderName);
        sender.SetXalign(0);
        sender.SetHexpand(true);
        sender.SetEllipsize(Pango.EllipsizeMode.End);
        var attachment = WinoIcons.Label(WinoIconGlyph.Attachment, 12);
        attachment.AddCssClass("dim-label");
        attachment.SetVisible(message.HasAttachments);
        var date = Caption(message.DateText);
        date.SetXalign(1);
        var top = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        top.Append(sender);
        top.Append(attachment);
        top.Append(date);

        var subject = Gtk.Label.New(message.Subject);
        subject.SetXalign(0);
        subject.SetEllipsize(Pango.EllipsizeMode.End);

        var column = Gtk.Box.New(Gtk.Orientation.Vertical, 1);
        column.Append(top);
        column.Append(subject);
        if (full && !string.IsNullOrWhiteSpace(message.PreviewText))
        {
            var preview = Caption(message.PreviewText.ReplaceLineEndings(" "));
            preview.SetEllipsize(Pango.EllipsizeMode.End);
            column.Append(preview);
        }
        var account = Caption(message.AccountName);
        account.SetEllipsize(Pango.EllipsizeMode.End);
        column.Append(account);

        var button = Gtk.Button.New();
        button.AddCssClass("flat");
        button.AddCssClass("wino-person-hub-row");
        button.SetChild(column);
        WinoA11y.Label(button, message.ToString());
        scope.Own(GtkSignals.OnClicked(button, () => hub.OpenMailCommand.Execute(message)));

        var bind = new GtkBinder<PersonHubMessageRowViewModel>(message, scope, dispatcher, error);
        bind.Bind(nameof(PersonHubMessageRowViewModel.IsRead), static row => row.IsRead, read =>
        {
            if (read) sender.RemoveCssClass("heading");
            else sender.AddCssClass("heading");
        });
        bind.For(hub).Bind(nameof(PersonHubViewModel.ShowAccountNames), static vm => vm.ShowAccountNames,
            show => account.SetVisible(show && !string.IsNullOrEmpty(message.AccountName)));
        return button;
    }

    public static Gtk.Widget Meeting(PersonHubViewModel hub, PersonHubMeetingRowViewModel meeting, BindingScope scope)
    {
        var title = Gtk.Label.New(string.IsNullOrWhiteSpace(meeting.Title) ? Translator.MailItemNoSubject : meeting.Title);
        title.SetXalign(0);
        title.SetHexpand(true);
        title.SetEllipsize(Pango.EllipsizeMode.End);
        var top = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        top.Append(title);
        if (meeting.IsPersonOrganizer)
        {
            var badge = Gtk.Label.New(Translator.PersonHub_OrganizerBadge);
            badge.AddCssClass("caption");
            badge.AddCssClass("wino-pill");
            badge.SetValign(Gtk.Align.Center);
            top.Append(badge);
        }
        var when = Caption($"{meeting.GroupTitle} · {meeting.WhenText}");
        when.SetEllipsize(Pango.EllipsizeMode.End);
        var column = Gtk.Box.New(Gtk.Orientation.Vertical, 1);
        column.Append(top);
        column.Append(when);
        if (!string.IsNullOrWhiteSpace(meeting.Location))
        {
            var location = Caption(meeting.Location);
            location.SetEllipsize(Pango.EllipsizeMode.End);
            column.Append(location);
        }

        var icon = WinoIcons.Label(WinoIconGlyph.Calendar, 16);
        icon.AddCssClass("dim-label");
        icon.SetValign(Gtk.Align.Center);
        var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        column.SetHexpand(true);
        content.Append(icon);
        content.Append(column);

        var button = Gtk.Button.New();
        button.AddCssClass("flat");
        button.AddCssClass("wino-person-hub-row");
        button.SetChild(content);
        WinoA11y.Label(button, meeting.IsPersonOrganizer ? $"{meeting}, {Translator.PersonHub_OrganizerBadge}" : meeting.ToString());
        scope.Own(GtkSignals.OnClicked(button, () => hub.OpenMeetingCommand.Execute(meeting)));
        return button;
    }

    public static Gtk.Label Caption(string text)
    {
        var label = Gtk.Label.New(text);
        label.AddCssClass("caption");
        label.AddCssClass("dim-label");
        label.SetXalign(0);
        return label;
    }

    public static Gtk.Label SectionTitle(string text)
    {
        var label = Gtk.Label.New(text);
        label.AddCssClass("heading");
        label.SetXalign(0);
        label.SetMarginTop(6);
        WinoA11y.Label(label, text);
        return label;
    }
}

/// <summary>
/// A file of the person hub: the extension badge in the file type's colour, the name, size, date and source message,
/// and Open, Save and Open message. A cell of the Files list and, through <see cref="Bind(PersonHubFileRowViewModel, BindingScope)"/>,
/// a row of the overview.
/// </summary>
internal sealed class PersonHubFileRow : IWinoCell<PersonHubFileRowViewModel>
{
    private readonly PersonHubViewModel _hub;
    private readonly IDispatcher _dispatcher;
    private readonly Action<Exception> _error;
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
    private readonly Gtk.Label _badge = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _name = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _details = PersonHubRows.Caption(string.Empty);
    private readonly Gtk.Label _source = PersonHubRows.Caption(string.Empty);
    private readonly Adw.Spinner _busy = Adw.Spinner.New();
    private readonly Gtk.Button _open = WinoIcons.Button(WinoIconGlyph.Open, Translator.Buttons_Open, 14);
    private readonly Gtk.Button _save = WinoIcons.Button(WinoIconGlyph.Save, Translator.Buttons_Save, 14);
    private readonly Gtk.Button _openMail = WinoIcons.Button(WinoIconGlyph.Mail, Translator.PersonHub_OpenSourceMail, 14);
    private string? _fill;

    public PersonHubFileRow(PersonHubViewModel hub, IDispatcher dispatcher, Action<Exception> error)
    {
        _hub = hub;
        _dispatcher = dispatcher;
        _error = error;
        _badge.AddCssClass("caption-heading");
        _badge.AddCssClass("wino-pill");
        _badge.SetValign(Gtk.Align.Center);
        _badge.SetWidthChars(4);
        _badge.SetMaxWidthChars(5);
        _badge.SetEllipsize(Pango.EllipsizeMode.End);
        _name.SetXalign(0);
        _name.SetEllipsize(Pango.EllipsizeMode.Middle);
        _details.SetEllipsize(Pango.EllipsizeMode.End);
        _source.SetEllipsize(Pango.EllipsizeMode.End);
        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 1);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        text.Append(_name);
        text.Append(_details);
        text.Append(_source);
        _busy.SetSizeRequest(16, 16);
        _busy.SetValign(Gtk.Align.Center);
        _busy.SetVisible(false);
        var actions = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        actions.SetValign(Gtk.Align.Center);
        actions.Append(_busy);
        actions.Append(_open);
        actions.Append(_save);
        actions.Append(_openMail);
        _root.AddCssClass("wino-person-hub-file");
        _root.SetMarginTop(4);
        _root.SetMarginBottom(4);
        _root.SetMarginStart(4);
        _root.Append(_badge);
        _root.Append(text);
        _root.Append(actions);
    }

    public Gtk.Widget Root => _root;

    public void Bind(PersonHubFileRowViewModel item, WinoCellBinding binding) => Bind(item, binding.Scope);

    public void Bind(PersonHubFileRowViewModel file, BindingScope scope)
    {
        _badge.SetText(string.IsNullOrEmpty(file.FileExtensionLabel) ? "?" : file.FileExtensionLabel);
        var fill = WinoTint.FillClassFor($"#{file.AccentColor & 0xFFFFFF:x6}", null);
        if (!string.Equals(fill, _fill, StringComparison.Ordinal))
        {
            if (_fill is not null) _badge.RemoveCssClass(_fill);
            if (fill is not null) _badge.AddCssClass(fill);
            _fill = fill;
        }
        _name.SetText(file.FileName);
        _name.SetTooltipText(file.FileName);
        _details.SetText($"{file.ReadableSize} · {file.DateText}");
        var source = string.Format(Translator.PersonHub_FileFromMail, string.IsNullOrWhiteSpace(file.MailSubject) ? Translator.MailItemNoSubject : file.MailSubject);
        WinoA11y.Label(_root, $"{file.FileName}, {file.ReadableSize}, {file.DateText}");
        WinoA11y.LabelWithTooltip(_open, $"{Translator.Buttons_Open} {file.FileName}");
        WinoA11y.LabelWithTooltip(_save, $"{Translator.Buttons_Save} {file.FileName}");
        WinoA11y.Label(_openMail, $"{Translator.PersonHub_OpenSourceMail}, {file.FileName}");

        scope.Own(GtkSignals.OnClicked(_open, () => _hub.OpenFileCommand.Execute(file)));
        scope.Own(GtkSignals.OnClicked(_save, () => _hub.SaveFileCommand.Execute(file)));
        scope.Own(GtkSignals.OnClicked(_openMail, () => _hub.OpenFileMailCommand.Execute(file)));

        var bind = new GtkBinder<PersonHubFileRowViewModel>(file, scope, _dispatcher, _error);
        bind.Bind(nameof(PersonHubFileRowViewModel.IsBusy), static row => row.IsBusy, busy =>
        {
            _busy.SetVisible(busy);
            _open.SetSensitive(!busy);
            _save.SetSensitive(!busy);
        });
        bind.For(_hub).Bind(nameof(PersonHubViewModel.ShowAccountNames), static vm => vm.ShowAccountNames, show =>
        {
            var text = show && !string.IsNullOrEmpty(file.AccountName) ? $"{source} · {file.AccountName}" : source;
            _source.SetText(text);
            _source.SetTooltipText(text);
        });
    }

    public void Unbind()
    {
        _busy.SetVisible(false);
    }
}
