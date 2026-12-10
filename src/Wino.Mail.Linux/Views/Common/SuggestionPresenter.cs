using System.ComponentModel;
using System.Globalization;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Linux.Suggestions;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;

namespace Wino.Mail.Linux.Views.Common;

/// <summary>
/// Shows one <see cref="SmartSuggestionSource"/> in the Preview style (Windows SuggestionPresenter): the quiet line under
/// the input and the review popover it opens. The input only reports its text to the ViewModel; this class adds the
/// shared keys to it (Esc closes the popover, then takes the details back, then lets the input's own Esc run; Ctrl+. and
/// Alt+Down open the review; Tab is never taken) and announces changes through GTK's announce call. Filling never moves
/// the focus, and the popover takes it only because the user opened it.
/// </summary>
internal sealed class SuggestionPresenter : IDisposable
{
    private readonly SmartSuggestionSource _source;
    private readonly Gtk.Widget _target;
    private readonly WinoSuggestionLine _line = new();
    private readonly WinoSuggestionReviewPopover _review = new();
    private readonly BindingScope _scope = new();
    private readonly List<IDisposable> _subscriptions = [];
    private readonly List<(SuggestionItemViewModel Item, PropertyChangedEventHandler Handler)> _items = [];
    private bool _isShowingReview;
    private bool _disposed;

    public SuggestionPresenter(string name, SmartSuggestionSource source, Gtk.Widget target, IDispatcher dispatcher, Action<Exception> error)
    {
        WinoLiveObjects.Track(this);
        Name = name;
        _source = source;
        _target = target;
        WinoA11y.Label(_line.Root, Translator.SmartSuggestion_ReviewTitle);

        var bind = new GtkBinder<SmartSuggestionSource>(source, _scope, dispatcher, error);
        bind.BindAny(static s => (s.IsLineVisible, s.LineText, s.IsApplied, s.IsUnsure, s.LineAutomationName), _ => UpdateLine());
        bind.Bind(nameof(SmartSuggestionSource.IsReviewOpen), static s => s.IsReviewOpen, _ => UpdateReview());
        bind.BindCollection(source.Items, RefreshRows);

        _line.OpenRequested += OpenFromLine;
        _line.RemoveRequested += Remove;
        _review.Toggled += Toggle;
        _review.MuteRequested += Mute;
        _review.Done += CompleteReview;
        _review.Closed += ReviewClosed;
        source.AnnouncementRequested += Announce;
        _subscriptions.Add(new ActionDisposable(() => source.AnnouncementRequested -= Announce));

        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        target.AddController(keys);
        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
            h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h, (_, args) => HandleKey(args.Keyval, args.State), false));
        _subscriptions.Add(new ActionDisposable(() => target.RemoveController(keys)));

#if DEBUG
        Registry[name] = new WeakReference<SuggestionPresenter>(this);
#endif
    }

    public string Name { get; }

    public Gtk.Widget Root => _line.Root;

    public SmartSuggestionSource Source => _source;

    public Gtk.Widget Target => _target;

    /// <summary>Keeps the line's height while the input is in use, so the line appearing or going moves nothing.</summary>
    public bool ReserveSpace
    {
        set => _line.ReserveSpace = value && _source.IsActive;
    }

    /// <summary>
    /// The input's keys: Esc, then Ctrl+. or Alt+Down. True when the suggestion took the key. Public for the Debug
    /// action, which runs the same path because Wayland lets no agent type keys.
    /// </summary>
    public bool HandleKey(uint keyval, Gdk.ModifierType state)
    {
        if (_disposed) return false;
        if (keyval == Gdk.Constants.KEY_Escape) return _source.HandleEscape();

        var opensReview = (keyval is Gdk.Constants.KEY_period or Gdk.Constants.KEY_KP_Decimal && state.HasFlag(Gdk.ModifierType.ControlMask))
                          || (keyval is Gdk.Constants.KEY_Down or Gdk.Constants.KEY_KP_Down && state.HasFlag(Gdk.ModifierType.AltMask));
        return opensReview && _source.OpenReview();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        UnobserveItems();
        _scope.Dispose();
        _line.OpenRequested -= OpenFromLine;
        _line.RemoveRequested -= Remove;
        _review.Toggled -= Toggle;
        _review.MuteRequested -= Mute;
        _review.Done -= CompleteReview;
        _review.Closed -= ReviewClosed;
        _review.Dispose();
        _line.Dispose();
#if DEBUG
        if (Registry.TryGetValue(Name, out var current) && current.TryGetTarget(out var presenter) && ReferenceEquals(presenter, this))
            Registry.Remove(Name);
#endif
    }

#if DEBUG
    /// <summary>The live presenters by name (todo, quickevent, eventtitle), for <c>debug-ai-suggest</c>.</summary>
    internal static Dictionary<string, WeakReference<SuggestionPresenter>> Registry { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal WinoSuggestionReviewPopover DebugReview => _review;

    internal string Describe()
        => $"name={Name} active={_source.IsActive} state={_source.State} line={(_line.IsShown ? $"'{_line.Text}'" : "hidden")} unsure={_source.IsUnsure} " +
           $"review={_source.IsReviewOpen} items=[{string.Join("; ", _source.Items.Select(static item => $"{(item.IsAccepted ? "x" : " ")} {item.Field}={item.ValueText} ({item.Confidence:0.00})"))}] " +
           $"popover={_review.Describe()} focus={(_target.GetRoot() as Gtk.Window)?.GetFocus()?.GetType().Name ?? "-"}";
#endif

    private void UpdateLine()
    {
        if (_disposed) return;
        if (!_source.IsLineVisible)
        {
            _line.Hide();
            return;
        }

        _line.Show(_source.LineText, !_source.IsApplied, _source.LineAutomationName,
            string.Format(CultureInfo.CurrentCulture, Translator.SmartSuggestion_LineTooltipFormat, _source.LineText));
    }

    private void RefreshRows()
    {
        if (_disposed) return;
        UnobserveItems();
        var rows = new List<WinoSuggestionRow>(_source.Items.Count);
        foreach (var item in _source.Items)
        {
            rows.Add(new WinoSuggestionRow(item.Icon, item.ValueText, item.DetailText, item.AutomationName, item.IsAccepted, item.CanMute ? item.MuteText : null));
            var observed = item;
            PropertyChangedEventHandler handler = (_, args) =>
            {
                if (args.PropertyName != nameof(SuggestionItemViewModel.IsAccepted)) return;
                MainLoop.Post(() =>
                {
                    if (!_disposed && _source.Items.IndexOf(observed) is var index and >= 0) _review.SetChecked(index, observed.IsAccepted);
                });
            };
            item.PropertyChanged += handler;
            _items.Add((item, handler));
        }

        _review.SetRows(rows);
        if (rows.Count == 0 && _isShowingReview) _review.Hide();
    }

    private void UnobserveItems()
    {
        foreach (var (item, handler) in _items) item.PropertyChanged -= handler;
        _items.Clear();
    }

    private void UpdateReview()
    {
        if (_disposed) return;
        if (!_source.IsReviewOpen)
        {
            if (_isShowingReview) _review.Hide();
            return;
        }

        if (_isShowingReview) return;
        _isShowingReview = true;
        _review.IsLive = _source.IsReviewLive;
        _review.Show(_line.IsShown ? _line.Anchor : _target, _source.IsReviewOpenedByUser);
    }

    private void OpenFromLine() => _source.OpenReviewFromLineCommand.Execute(null);

    private void Remove() => _source.DismissCommand.Execute(null);

    private void Toggle(int index, bool isChecked)
    {
        if (index >= 0 && index < _source.Items.Count) _source.Items[index].IsAccepted = isChecked;
    }

    private void Mute(int index)
    {
        if (index >= 0 && index < _source.Items.Count) _source.MuteItemCommand.Execute(_source.Items[index]);
    }

    private void CompleteReview() => _source.CompleteReviewCommand.Execute(null);

    private void ReviewClosed()
    {
        if (!_isShowingReview) return;
        _isShowingReview = false;
        var wasOpenedByUser = _source.IsReviewOpenedByUser;
        _source.CloseReview();
        // Esc, Enter and Done hand the focus back to the input; it never moves on its own otherwise.
        if (wasOpenedByUser && !_disposed) MainLoop.Post(() =>
        {
            if (!_disposed && _target.GetMapped()) _target.GrabFocus();
        });
    }

    private void Announce(object? sender, string text)
    {
        if (_disposed || string.IsNullOrWhiteSpace(text)) return;
        // The input has the focus and is mapped; the line may still be hidden when the first announcement arrives.
        var speaker = _target.GetMapped() ? _target : _line.Root;
        speaker.Announce(text, Gtk.AccessibleAnnouncementPriority.Medium);
    }
}
