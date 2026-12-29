using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Common;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.MailList;

/// <summary>What the <see cref="WinoSmartSearchCard"/> shows. Empty texts hide their line; an empty action hides the button.</summary>
public readonly record struct WinoSmartSearchCardContent(string Title, string Message, string Note, string ActionText);

/// <summary>A row of the picker. An empty address stands for everybody with the name.</summary>
public readonly record struct WinoSmartSearchPerson(string Name, string Detail, string Address, bool IsChosen, Action Choose);

/// <summary>Whom the answer is about (empty hides the button) and the rows to pick from (none hides the picker).</summary>
public sealed record WinoSmartSearchPeople(string PersonText, bool IsEverybody, string PickerTitle, string PickerNote, IReadOnlyList<WinoSmartSearchPerson> Rows);

/// <summary>The card above the mails of a question: the purple sparkle and the title, the answer as selectable text and a quiet note.</summary>
public sealed class WinoSmartSearchCard : IDisposable
{
    private const int MaximumAnswerHeight = 220;
    private const int ScrollingAnswerLength = 400;

    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
    private readonly Gtk.Label _title = Text();
    private readonly Gtk.Label _message = Text();
    private readonly Gtk.ScrolledWindow _answer = Gtk.ScrolledWindow.New();
    private readonly Gtk.Label _note = Text();
    private readonly Gtk.Button _action = Gtk.Button.NewWithLabel(string.Empty);
    private readonly IDisposable _clicked;
    private readonly IDisposable _closeClicked;
    private readonly Gtk.Button _person = Gtk.Button.New();
    private readonly Gtk.Label _personGlyph = WinoIcons.Label(WinoIconGlyph.Person, 14);
    private readonly Gtk.Label _personText = Gtk.Label.New(string.Empty);
    private readonly Gtk.Box _picker = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
    private readonly Gtk.Label _pickerTitle = Text();
    private readonly Gtk.Box _people = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    private readonly Gtk.Label _pickerNote = Text();
    private readonly List<IDisposable> _rowClicks = [];
    private readonly IDisposable _personClicked;

    public WinoSmartSearchCard(string closeText)
    {
        WinoLiveObjects.Track(this);
        _root.AddCssClass(WinoCssClass.SmartSearchCard);
        _root.SetVisible(false);

        var heading = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        var glyph = WinoIcons.Label(WinoIconGlyph.Sparkle, 14);
        glyph.AddCssClass(WinoCssClass.SmartSearchGlyph);
        glyph.SetValign(Gtk.Align.Start);
        _title.AddCssClass("wino-smart-card-title");
        heading.Append(glyph);
        heading.Append(_title);
        var close = WinoIcons.Button(WinoIconGlyph.Dismiss, closeText, 12);
        close.AddCssClass("wino-smart-card-close");
        close.SetValign(Gtk.Align.Start);
        heading.Append(close);
        _closeClicked = GtkSignals.OnClicked(close, () => CloseClicked?.Invoke());

        _message.SetSelectable(true);
        _answer.SetPropagateNaturalHeight(true);
        _answer.SetMaxContentHeight(MaximumAnswerHeight);
        _answer.SetChild(_message);

        _note.AddCssClass("caption");
        _note.AddCssClass("dim-label");
        _action.SetHalign(Gtk.Align.Start);
        _action.SetMarginTop(4);
        _clicked = GtkSignals.OnClicked(_action, () => ActionClicked?.Invoke());

        var person = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        _personText.SetEllipsize(Pango.EllipsizeMode.End);
        _personText.AddCssClass("caption");
        person.Append(_personGlyph);
        person.Append(_personText);
        person.Append(WinoIcons.Label(WinoIconGlyph.ChevronDown, 10));
        _person.SetChild(person);
        _person.SetHalign(Gtk.Align.Start);
        _person.SetVisible(false);
        _personClicked = GtkSignals.OnClicked(_person, () => PersonClicked?.Invoke());

        _pickerTitle.AddCssClass("heading");
        _pickerNote.AddCssClass("caption");
        _pickerNote.AddCssClass("dim-label");
        _picker.SetMarginTop(6);
        _picker.SetMarginBottom(4);
        _picker.Append(_pickerTitle);
        _picker.Append(_people);
        _picker.Append(_pickerNote);
        _picker.SetVisible(false);

        _root.Append(heading);
        _root.Append(_person);
        _root.Append(_answer);
        _root.Append(_picker);
        _root.Append(_note);
        _root.Append(_action);
        Show(new WinoSmartSearchCardContent(string.Empty, string.Empty, string.Empty, string.Empty));
    }

    public Gtk.Widget Root => _root;

    public event Action? ActionClicked;

    public event Action? CloseClicked;

    public event Action? PersonClicked;

    public void Show(WinoSmartSearchCardContent content)
    {
        Set(_title, content.Title);
        Set(_message, content.Message);
        _answer.SetVisible(content.Message.Length > 0);
        // A scrolled window is never lower than its scrollbar, which leaves a gap under a short answer.
        _answer.SetPolicy(Gtk.PolicyType.Never, content.Message.Length > ScrollingAnswerLength ? Gtk.PolicyType.Automatic : Gtk.PolicyType.Never);
        Set(_note, content.Note);
        _note.SetVisible(content.Note.Length > 0);
        if (content.ActionText.Length > 0) _action.SetLabel(content.ActionText);
        _action.SetVisible(content.ActionText.Length > 0);
    }

    public void ShowPeople(WinoSmartSearchPeople content)
    {
        Set(_personText, content.PersonText);
        WinoIcons.SetGlyph(_personGlyph, WinoIcons.Glyph(content.IsEverybody ? WinoIconGlyph.People : WinoIconGlyph.Person));
        WinoA11y.Label(_person, content.PersonText);
        _person.SetVisible(content.PersonText.Length > 0);
        Set(_pickerTitle, content.PickerTitle);
        Set(_pickerNote, content.PickerNote);
        ClearRows();
        foreach (var row in content.Rows)
            _people.Append(Row(row));
        _picker.SetVisible(content.Rows.Count > 0);
    }

    private Gtk.Button Row(WinoSmartSearchPerson person)
    {
        var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        if (person.Address.Length > 0)
        {
            var picture = new WinoContactPicture(28);
            picture.SetIdentity(person.Name, person.Address);
            line.Append(picture.Root);
        }
        else
        {
            var glyph = WinoIcons.Label(WinoIconGlyph.People, 18);
            glyph.SetSizeRequest(28, 28);
            line.Append(glyph);
        }

        var texts = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        texts.SetHexpand(true);
        texts.SetValign(Gtk.Align.Center);
        texts.Append(Line(person.Name));
        var detail = Line(person.Detail);
        detail.AddCssClass("caption");
        detail.AddCssClass("dim-label");
        texts.Append(detail);
        line.Append(texts);
        if (person.IsChosen) line.Append(WinoIcons.Label(WinoIconGlyph.Checkmark, 14));

        var button = Gtk.Button.New();
        button.AddCssClass("flat");
        button.AddCssClass("wino-smart-card-person");
        button.SetChild(line);
        WinoA11y.Label(button, $"{person.Name}, {person.Detail}");
        _rowClicks.Add(GtkSignals.OnClicked(button, person.Choose));
        return button;
    }

    private void ClearRows()
    {
        foreach (var click in _rowClicks) click.Dispose();
        _rowClicks.Clear();
        while (_people.GetFirstChild() is { } child) _people.Remove(child);
    }

    private static Gtk.Label Line(string text)
    {
        var label = Gtk.Label.New(text);
        label.SetXalign(0);
        label.SetEllipsize(Pango.EllipsizeMode.End);
        return label;
    }

    public void Dispose()
    {
        PersonClicked = null;
        _personClicked.Dispose();
        ClearRows();
        ActionClicked = null;
        CloseClicked = null;
        _clicked.Dispose();
        _closeClicked.Dispose();
    }

    private static Gtk.Label Text()
    {
        var label = Gtk.Label.New(string.Empty);
        label.SetXalign(0);
        label.SetHexpand(true);
        label.SetWrap(true);
        label.SetWrapMode(Pango.WrapMode.WordChar);
        return label;
    }

    private static void Set(Gtk.Label label, string text)
    {
        if (!string.Equals(label.GetText(), text, StringComparison.Ordinal)) label.SetText(text);
    }
}
