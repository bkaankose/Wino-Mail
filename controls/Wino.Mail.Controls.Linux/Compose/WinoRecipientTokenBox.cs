using Wino.Core.Domain;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.Compose;

public readonly record struct RecipientToken(string Address, string? Name);

/// <summary>
/// A recipient field: wrapping chips and a trailing entry (Windows TokenizingTextBox, Mac NSTokenField). Enter, Tab, a comma
/// or a semicolon commit the typed text; Backspace in an empty entry selects, then removes, the last chip; pasted lists are
/// split, or handed to <see cref="ListPasted"/> when the head listens. The head parses and validates through
/// <see cref="Parse"/> and <see cref="Validate"/> and owns the recipients. The field shows at most
/// <see cref="MaximumVisibleRows"/> rows of chips and scrolls inside after that.
/// </summary>
public sealed class WinoRecipientTokenBox : IDisposable
{
    private const string PayloadMarker = "wino-recipient-chip";
    private const uint KeyReturn = 0xff0d, KeyPadEnter = 0xff8d, KeyTab = 0xff09, KeyBackSpace = 0xff08, KeyComma = 0x2c, KeySemicolon = 0x3b;
    private const int MaximumVisibleRows = 4, LineSpacing = 4;
    private static readonly char[] Separators = [',', ';', '\n', '\r'];
    private static readonly char[] ListSeparators = [',', ';', '\n', '\r', '\t'];
    private readonly Adw.WrapBox _root = Adw.WrapBox.New();
    private readonly Gtk.ScrolledWindow _scroller = Gtk.ScrolledWindow.New();
    private readonly List<WinoRecipientChip> _chips = [];
    private readonly List<IDisposable> _subscriptions = [];
    private readonly string _dragGroup;
    private readonly string _accessibleLabel;
    private bool _splitting;
    private string _lastText = string.Empty;
    private bool _disposed;
    private uint _focusIdle;

    public WinoRecipientTokenBox(string id, string accessibleLabel, string dragGroup)
    {
        WinoLiveObjects.Track(this);
        Id = id;
        _accessibleLabel = accessibleLabel;
        _dragGroup = dragGroup;
        _root.AddCssClass(WinoCssClass.RecipientBox);
        _root.SetChildSpacing(4);
        _root.SetLineSpacing(LineSpacing);
        _root.SetHexpand(true);
        WinoA11y.Label(_root, accessibleLabel);

        _scroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        _scroller.SetPropagateNaturalHeight(true);
        _scroller.SetHasFrame(false);
        _scroller.SetHexpand(true);
        _scroller.SetChild(_root);
        _subscriptions.Add(GtkSignals.Connect<Gtk.Widget>(h => _scroller.OnMap += h, h => _scroller.OnMap -= h, (_, _) => LimitHeight()));
        var vertical = _scroller.GetVadjustment();
        _subscriptions.Add(GtkSignals.Connect<Gtk.Adjustment>(h => vertical.OnChanged += h, h => vertical.OnChanged -= h, (_, _) => KeepEntryInView(vertical)));

        Entry = Gtk.Entry.New();
        Entry.SetHasFrame(false);
        Entry.SetHexpand(true);
        Entry.SetWidthChars(12);
        Entry.AddCssClass(WinoCssClass.RecipientEntry);
        WinoA11y.Label(Entry, accessibleLabel);
        _root.Append(Entry);

        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
            h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h, (_, args) => HandleKey(args.Keyval, args.State), false));
        Entry.AddController(keys);

        var focus = Gtk.EventControllerFocus.New();
        _subscriptions.Add(GtkSignals.Connect<Gtk.EventControllerFocus>(h => focus.OnLeave += h, h => focus.OnLeave -= h, (_, _) => ScheduleFocusLeft()));
        _subscriptions.Add(GtkSignals.Connect<Gtk.EventControllerFocus>(h => focus.OnEnter += h, h => focus.OnEnter -= h, (_, _) => ClearChipSelection()));
        Entry.AddController(focus);
        _subscriptions.Add(GtkSignals.OnChanged(Entry, TextEdited));

        // Capture phase: the entry's own text drop target would otherwise take a drop over it and insert the payload.
        var drop = Gtk.DropTarget.New(GObject.Type.String, Gdk.DragAction.Move | Gdk.DragAction.Copy);
        drop.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        drop.SetPreload(true);
        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.DropTarget, Gtk.DropTarget.EnterSignalArgs, Gdk.DragAction>(
            h => drop.OnEnter += h, h => drop.OnEnter -= h, (_, _) => DragOver(drop), default));
        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.DropTarget, Gtk.DropTarget.MotionSignalArgs, Gdk.DragAction>(
            h => drop.OnMotion += h, h => drop.OnMotion -= h, (_, _) => DragOver(drop), default));
        _subscriptions.Add(GtkSignals.Connect<Gtk.DropTarget>(h => drop.OnLeave += h, h => drop.OnLeave -= h, (_, _) => _root.RemoveCssClass(WinoCssClass.DropTarget)));
        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.DropTarget, Gtk.DropTarget.DropSignalArgs, bool>(
            h => drop.OnDrop += h, h => drop.OnDrop -= h, (_, args) =>
            {
                _root.RemoveCssClass(WinoCssClass.DropTarget);
                return AcceptDrop(args.Value.GetString(), DropIndex(args.X, args.Y), IsCopyHeld(drop));
            }, false));
        _root.AddController(drop);
    }

    public string Id { get; }
    public Gtk.Widget Root => _scroller;
    public Gtk.Entry Entry { get; }
    public string TypedText => Entry.GetText().Trim();
    public string[] Addresses => [.. _chips.Select(static chip => chip.Address)];
    public int ChipCount => _chips.Count;

    /// <summary>Typed text to an address and optional name; null when the text is not an address.</summary>
    public Func<string, RecipientToken?>? Parse { get; set; }

    /// <summary>False refuses a parsed recipient (the head reports why); the text stays in the entry.</summary>
    public Func<string, string?, bool>? Validate { get; set; }

    /// <summary>Runs before the box handles a key; true consumes it (suggestions claim Up, Down, Enter, Tab and Escape).</summary>
    public Func<uint, Gdk.ModifierType, bool>? KeyFilter { get; set; }

    public event Action<WinoRecipientTokenBox, string, string?>? Committed;
    public event Action<WinoRecipientTokenBox, string>? Removed;
    public event Action<WinoRecipientTokenBox, string, string>? MoveRequested;
    public event Action<WinoRecipientTokenBox, string>? Refused;
    public event Action<WinoRecipientTokenBox>? TextChanged;
    public event Action<WinoRecipientTokenBox>? FocusLeft;
    /// <summary>A chip of the same group was dropped: address, name, source box id, recipient index before which it lands, and whether Ctrl asked for a copy.</summary>
    public event Action<WinoRecipientTokenBox, string, string?, string, int, bool>? DroppedFrom;

    /// <summary>
    /// A list was pasted into the entry (an insertion of more than one character holding a comma, semicolon, line break or
    /// tab). The entry is emptied and the head gets its whole text; without a listener the box splits it itself.
    /// </summary>
    public event Action<WinoRecipientTokenBox, string>? ListPasted;

    /// <summary>Text from outside the composer was dropped before the recipient index; the head turns it into recipients.</summary>
    public event Action<WinoRecipientTokenBox, string, int>? TextDropped;
    public event Action<WinoRecipientTokenBox, WinoRecipientChip, double?, double?>? ChipMenuRequested;

    /// <summary>Shows <paramref name="recipients"/>; chips that already match from the start are kept, so adding to the end adds one chip.</summary>
    public void SetRecipients(RecipientToken[] recipients)
    {
        var kept = 0;
        while (kept < _chips.Count && kept < recipients.Length
               && _chips[kept].Address == recipients[kept].Address && _chips[kept].DisplayName == DisplayNameOf(recipients[kept]))
            kept++;
        if (kept == _chips.Count && kept == recipients.Length) return;
        for (var index = _chips.Count - 1; index >= kept; index--)
        {
            RemoveChipWidget(_chips[index]);
            _chips.RemoveAt(index);
        }
        for (var index = kept; index < recipients.Length; index++) AddChip(recipients[index].Address, recipients[index].Name);
    }

    private static string? DisplayNameOf(RecipientToken recipient)
        => string.IsNullOrWhiteSpace(recipient.Name) || string.Equals(recipient.Name.Trim(), recipient.Address, StringComparison.OrdinalIgnoreCase) ? null : recipient.Name.Trim();

    /// <summary>Puts <paramref name="text"/> in the entry without splitting it, marked as an error when it holds entries that are not addresses.</summary>
    public void ShowTyped(string text, bool error)
    {
        SetEntryText(text);
        if (error) Entry.AddCssClass("error");
    }

    /// <summary>Announces <paramref name="message"/> to screen readers from the field.</summary>
    public void Announce(string message) => _root.Announce(message, Gtk.AccessibleAnnouncementPriority.Medium);

    /// <summary>Shows <paramref name="badge"/> on the chip of <paramref name="address"/>; null hides it.</summary>
    public void SetBadge(string address, string? badge)
    {
        foreach (var chip in _chips)
            if (string.Equals(chip.Address, address, StringComparison.OrdinalIgnoreCase)) chip.Badge = badge;
    }

    /// <summary>Commits the typed text; true when nothing was typed or every part became a chip.</summary>
    public bool CommitTyped()
    {
        var text = Entry.GetText();
        if (string.IsNullOrWhiteSpace(text)) return true;
        var rest = CommitParts(text.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        SetEntryText(rest);
        return rest.Length == 0;
    }

    public void FocusEntry() => Entry.GrabFocus();

    /// <summary>Backspace in an empty entry: the first press selects the last chip, the second removes it.</summary>
    public void HandleBackspace()
    {
        if (_chips.Count == 0) return;
        var last = _chips[^1];
        if (!last.IsSelected)
        {
            last.IsSelected = true;
            return;
        }
        RemoveChip(last);
    }

    /// <summary>Runs a chip menu command: copy, edit, remove, or a move target ("to", "cc", "bcc").</summary>
    public void RunChipCommand(int index, string command)
    {
        if (index < 0 || index >= _chips.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var chip = _chips[index];
        switch (command)
        {
            case "copy": _root.GetClipboard().SetText(chip.Address); break;
            case "edit": EditChip(chip); break;
            case "remove": RemoveChip(chip); break;
            default: MoveRequested?.Invoke(this, chip.Address, command); break;
        }
    }

    /// <summary>The drag payload of a chip: a marker, group, box, address and name on separate lines.</summary>
    public string DragPayload(int index) => Payload(_chips[index]);

    /// <summary>
    /// Accepts a payload as a drop before recipient <paramref name="index"/> would (-1 is the end). A chip of this group,
    /// also from this box, raises <see cref="DroppedFrom"/>; other text raises <see cref="TextDropped"/> when the head
    /// listens. False when nothing takes it.
    /// </summary>
    public bool AcceptDrop(string? payload, int index = -1, bool copy = false)
    {
        if (string.IsNullOrWhiteSpace(payload)) return false;
        if (index < 0 || index > _chips.Count) index = _chips.Count;
        if (TryReadPayload(payload) is { } chip)
        {
            if (chip.Group != _dragGroup || chip.Address.Length == 0) return false;
            DroppedFrom?.Invoke(this, chip.Address, chip.Name.Length == 0 ? null : chip.Name, chip.Source, index, copy && chip.Source != Id);
            return true;
        }
        if (TextDropped is not { } textDropped) return false;
        textDropped(this, payload, index);
        return true;
    }

    private static (string Group, string Source, string Address, string Name)? TryReadPayload(string payload)
        => payload.Split('\n') is [PayloadMarker, var group, var source, var address, var name] ? (group, source, address, name) : null;

    private Gdk.DragAction DragOver(Gtk.DropTarget drop)
    {
        var payload = drop.GetValue()?.GetString();
        var chip = payload is null ? null : TryReadPayload(payload);
        if (chip is { } own ? own.Group != _dragGroup : TextDropped is null)
        {
            _root.RemoveCssClass(WinoCssClass.DropTarget);
            return default;
        }
        _root.AddCssClass(WinoCssClass.DropTarget);
        return chip is null || (IsCopyHeld(drop) && chip.Value.Source != Id) ? Gdk.DragAction.Copy : Gdk.DragAction.Move;
    }

    // Wayland drag events carry no modifier state; the compositor applies Ctrl by narrowing the drop's action to Copy.
    private static bool IsCopyHeld(Gtk.DropTarget drop)
        => (drop.GetCurrentEventState() & Gdk.ModifierType.ControlMask) != 0
           || drop.GetCurrentDrop()?.GetActions() == Gdk.DragAction.Copy;

    /// <summary>The recipient index before (<paramref name="x"/>, <paramref name="y"/>) in reading order: chips wrap, so a chip on an earlier line, or on this line with its middle to the left, comes first.</summary>
    private int DropIndex(double x, double y)
    {
        var index = 0;
        foreach (var chip in _chips)
        {
            if (!chip.Root.ComputeBounds(_root, out var bounds)) continue;
            var top = bounds.GetY();
            var bottom = top + bounds.GetHeight();
            if (y > bottom || (y >= top && x >= bounds.GetX() + bounds.GetWidth() / 2)) index++;
        }
        return index;
    }

    private string Payload(WinoRecipientChip chip) => $"{PayloadMarker}\n{_dragGroup}\n{Id}\n{chip.Address}\n{chip.DisplayName}";

    private bool HandleKey(uint keyval, Gdk.ModifierType state)
    {
        if (KeyFilter is { } filter && filter(keyval, state)) return true;
        var modified = (state & (Gdk.ModifierType.ControlMask | Gdk.ModifierType.AltMask)) != 0;
        switch (keyval)
        {
            case KeyReturn or KeyPadEnter when !modified && TypedText.Length > 0:
            case KeyTab when !modified && TypedText.Length > 0:
            case KeyComma or KeySemicolon when !modified:
                CommitTyped();
                return true;
            case KeyBackSpace when Entry.GetText().Length == 0 && Entry.GetPosition() == 0:
                HandleBackspace();
                return _chips.Count > 0;
            default:
                ClearChipSelection();
                return false;
        }
    }

    private void TextEdited()
    {
        var previous = _lastText;
        var text = _lastText = Entry.GetText();
        if (_splitting) return;
        Entry.RemoveCssClass("error");
        if (ListPasted is { } listPasted)
        {
            if (InsertedText(previous, text) is { Length: > 1 } inserted && inserted.AsSpan().IndexOfAny(ListSeparators) >= 0)
            {
                SetEntryText(string.Empty);
                listPasted(this, text);
                return;
            }
        }
        else if (text.IndexOfAny(Separators) >= 0)
        {
            var parts = text.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            SetEntryText(CommitParts(parts, refuseQuietly: true));
            return;
        }
        TextChanged?.Invoke(this);
    }

    // The text between the common start and the common end of the two texts: what an insertion, a paste or a replace added.
    private static string InsertedText(string before, string after)
    {
        var start = 0;
        while (start < before.Length && start < after.Length && before[start] == after[start]) start++;
        var end = 0;
        while (end < before.Length - start && end < after.Length - start && before[^(end + 1)] == after[^(end + 1)]) end++;
        return after[start..^end];
    }

    private void LimitHeight()
    {
        Entry.Measure(Gtk.Orientation.Vertical, -1, out _, out var row, out _, out _);
        if (row > 0) _scroller.SetMaxContentHeight(MaximumVisibleRows * row + (MaximumVisibleRows - 1) * LineSpacing);
    }

    // While the user types, chips added before the entry push it down; the field follows it.
    private void KeepEntryInView(Gtk.Adjustment vertical)
    {
        if (Entry.GetFocusChild() is null) return;
        var end = vertical.GetUpper() - vertical.GetPageSize();
        if (end > vertical.GetValue()) vertical.SetValue(end);
    }

    private string CommitParts(string[] parts, bool refuseQuietly = false)
    {
        var rest = new List<string>();
        foreach (var part in parts)
        {
            if (Parse?.Invoke(part) is not { } token)
            {
                rest.Add(part);
                if (!refuseQuietly) Refused?.Invoke(this, part);
                continue;
            }
            if (Validate is { } validate && !validate(token.Address, token.Name))
            {
                rest.Add(part);
                continue;
            }
            AddChip(token.Address, token.Name);
            Committed?.Invoke(this, token.Address, token.Name);
        }
        if (rest.Count > 0) Entry.AddCssClass("error");
        return string.Join(", ", rest);
    }

    private void SetEntryText(string text)
    {
        _splitting = true;
        try
        {
            Entry.SetText(text);
            Entry.SetPosition(-1);
        }
        finally { _splitting = false; }
        TextChanged?.Invoke(this);
    }

    private void AddChip(string address, string? name)
    {
        var chip = new WinoRecipientChip(address, name);
        chip.RemoveRequested += RemoveChip;
        chip.Activated += static chip => chip.IsSelected = !chip.IsSelected;
        chip.MenuRequested += (sender, x, y) => ChipMenuRequested?.Invoke(this, sender, x, y);
        var source = Gtk.DragSource.New();
        source.SetActions(Gdk.DragAction.Move | Gdk.DragAction.Copy);
        double pressX = 0, pressY = 0;
        chip.Own(GtkSignals.ConnectReturning<Gtk.DragSource, Gtk.DragSource.PrepareSignalArgs, Gdk.ContentProvider?>(
            h => source.OnPrepare += h, h => source.OnPrepare -= h, (_, args) =>
            {
                pressX = args.X;
                pressY = args.Y;
                return Gdk.ContentProvider.NewForValue(new GObject.Value(Payload(chip)));
            }, null));
        // Without an icon GTK draws the string payload itself, which shows the internal drag marker and box id.
        chip.Own(GtkSignals.Connect<Gtk.DragSource, Gtk.DragSource.DragBeginSignalArgs>(
            h => source.OnDragBegin += h, h => source.OnDragBegin -= h, (sender, _) =>
            {
                if (Gtk.WidgetPaintable.New(chip.Root).GetCurrentImage() is { } image) sender.SetIcon(image, (int)pressX, (int)pressY);
            }));
        chip.Root.AddController(source);
        _chips.Add(chip);
        _root.Remove(Entry);
        _root.Append(chip.Root);
        _root.Append(Entry);
    }

    private void RemoveChip(WinoRecipientChip chip)
    {
        if (!_chips.Remove(chip)) return;
        RemoveChipWidget(chip);
        Removed?.Invoke(this, chip.Address);
    }

    private void RemoveChipWidget(WinoRecipientChip chip)
    {
        _root.Remove(chip.Root);
        chip.Dispose();
    }

    private void EditChip(WinoRecipientChip chip)
    {
        RemoveChip(chip);
        SetEntryText(chip.DisplayName is null ? chip.Address : $"{chip.DisplayName} <{chip.Address}>");
        Entry.GrabFocus();
        Entry.SelectRegion(0, -1);
    }

    private void ClearChipSelection()
    {
        foreach (var chip in _chips) chip.IsSelected = false;
    }

    // Focus moving to a chip button or a suggestion inside the same field is not leaving it.
    private void ScheduleFocusLeft()
    {
        if (_focusIdle != 0) return;
        _focusIdle = GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
        {
            _focusIdle = 0;
            if (_disposed) return false;
            if (_root.GetRoot() is Gtk.Window window && window.GetFocus() is { } focus && focus.IsAncestor(_root)) return false;
            FocusLeft?.Invoke(this);
            return false;
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_focusIdle != 0) GLib.Functions.SourceRemove(_focusIdle);
        _focusIdle = 0;
        Committed = null; Removed = null; MoveRequested = null; Refused = null; TextChanged = null; FocusLeft = null; DroppedFrom = null; TextDropped = null; ListPasted = null; ChipMenuRequested = null;
        Parse = null; Validate = null; KeyFilter = null;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        foreach (var chip in _chips) chip.Dispose();
        _chips.Clear();
    }

    public override string ToString() => $"{_accessibleLabel}: {string.Join(", ", Addresses)} | typed='{TypedText}'";
}
