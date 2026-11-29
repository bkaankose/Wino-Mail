using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The read-receipt card above the reader's body (Windows <c>ReadReceiptCard</c> in <c>MailRenderingPage</c>): a header
/// with the title, the summary and Send, Don't send and Don't ask again, that expands into the explanation and the
/// caution line. It only renders <see cref="ReadReceiptCardViewModel"/> and runs its commands.
/// </summary>
internal sealed class ReadReceiptCard : IDisposable
{
    private readonly ReadReceiptCardViewModel _viewModel;
    private readonly IDispatcher _dispatcher;
    private readonly Action<Exception> _error;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly MainLoop.Coalescer _apply;
    private readonly PropertyChangedEventHandler _propertyChanged;
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    private readonly Gtk.Box _header = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
    private readonly Gtk.Box _stackedRow = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
    private readonly Gtk.Label _icon;
    private readonly Gtk.Label _subtitle = Gtk.Label.New(string.Empty);
    private readonly Gtk.Button _toggle = Gtk.Button.New();
    private readonly Gtk.Box _buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
    private readonly Gtk.Button _send = Gtk.Button.NewWithLabel(Translator.Buttons_Send);
    private readonly Gtk.Button _dontSend = Gtk.Button.NewWithLabel(Translator.ReadReceipt_Card_DontSend);
    private readonly Gtk.Button _dontAskAgain = Gtk.Button.NewWithLabel(Translator.ReadReceipt_Card_DontAskAgain);
    private readonly Gtk.Button _chevron;
    private readonly Gtk.Revealer _revealer = Gtk.Revealer.New();
    private readonly Gtk.Label _detail = Gtk.Label.New(string.Empty);
    private readonly Gtk.Box _caution = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
    private readonly Gtk.Label _cautionText = Gtk.Label.New(string.Empty);
    private bool _stacked;
    private bool _disposed;

    public ReadReceiptCard(ReadReceiptCardViewModel viewModel, IDispatcher dispatcher, Action<Exception> error)
    {
        _viewModel = viewModel;
        _dispatcher = dispatcher;
        _error = error;
        _apply = new MainLoop.Coalescer(Apply);
        WinoLiveObjects.Track(this);

        // Shares the invitation card's look, so both cards above the body read as one family.
        _root.AddCssClass("card");
        _root.AddCssClass("wino-invitation");
        _root.SetOverflow(Gtk.Overflow.Hidden);
        _root.AccessibleRole = Gtk.AccessibleRole.Group;
        WinoA11y.Label(_root, Translator.ReadReceipt_Card_Title);
        _root.SetVisible(false);

        _icon = WinoIcons.Label(viewModel.HeaderGlyph, 16);
        _icon.AddCssClass("accent");
        var title = Gtk.Label.New(Translator.ReadReceipt_Card_Title);
        title.AddCssClass("heading");
        title.SetEllipsize(Pango.EllipsizeMode.End);
        title.SetXalign(0);
        _subtitle.AddCssClass("caption");
        _subtitle.AddCssClass("dim-label");
        _subtitle.SetEllipsize(Pango.EllipsizeMode.End);
        _subtitle.SetHexpand(true);
        _subtitle.SetXalign(0);
        var toggleContent = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        toggleContent.Append(_icon);
        toggleContent.Append(title);
        toggleContent.Append(_subtitle);
        _toggle.SetChild(toggleContent);
        _toggle.AddCssClass("flat");
        _toggle.SetHexpand(true);

        // No suggested action: a receipt tells the sender something about the user, so the card pushes neither answer.
        foreach (var (button, name) in new[] { (_send, Translator.Buttons_Send), (_dontSend, Translator.ReadReceipt_Card_DontSend), (_dontAskAgain, Translator.ReadReceipt_Card_DontAskAgain) })
        {
            button.AddCssClass("caption");
            button.SetValign(Gtk.Align.Center);
            WinoA11y.Label(button, name);
            _buttons.Append(button);
        }
        _buttons.SetValign(Gtk.Align.Center);

        _chevron = WinoIcons.Button(WinoIconGlyph.ChevronDown, Translator.ReadReceipt_Card_Title, 12);
        _chevron.SetValign(Gtk.Align.Center);

        _header.AddCssClass("wino-invitation-header");
        _header.SetSizeRequest(-1, 40);
        _header.SetMarginTop(5);
        _header.SetMarginEnd(12);
        _header.SetMarginBottom(5);
        _header.SetMarginStart(6);
        _header.Append(_toggle);
        _header.Append(_buttons);
        _header.Append(_chevron);

        _stackedRow.SetMarginEnd(12);
        _stackedRow.SetMarginBottom(8);
        _stackedRow.SetMarginStart(12);
        _stackedRow.SetVisible(false);

        _detail.SetWrap(true);
        _detail.SetWrapMode(Pango.WrapMode.WordChar);
        _detail.SetXalign(0);
        var cautionIcon = WinoIcons.Label(WinoIconGlyph.Warning, 12);
        cautionIcon.AddCssClass("warning");
        cautionIcon.SetValign(Gtk.Align.Start);
        _cautionText.SetWrap(true);
        _cautionText.SetWrapMode(Pango.WrapMode.WordChar);
        _cautionText.SetXalign(0);
        _cautionText.SetHexpand(true);
        _caution.Append(cautionIcon);
        _caution.Append(_cautionText);
        var body = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
        body.SetMarginTop(12);
        body.SetMarginEnd(12);
        body.SetMarginBottom(12);
        body.SetMarginStart(12);
        body.Append(_detail);
        body.Append(_caution);
        var bodyBox = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        bodyBox.Append(Gtk.Separator.New(Gtk.Orientation.Horizontal));
        bodyBox.Append(body);
        _revealer.SetTransitionType(Gtk.RevealerTransitionType.SlideDown);
        _revealer.SetTransitionDuration(150);
        _revealer.SetRevealChild(false);
        _revealer.SetChild(bodyBox);

        _root.Append(_header);
        _root.Append(_stackedRow);
        _root.Append(_revealer);

        _subscriptions.Add(GtkSignals.OnClicked(_toggle, Toggle));
        _subscriptions.Add(GtkSignals.OnClicked(_chevron, Toggle));
        _subscriptions.Add(GtkSignals.OnClicked(_send, Send));
        _subscriptions.Add(GtkSignals.OnClicked(_dontSend, DontSend));
        _subscriptions.Add(GtkSignals.OnClicked(_dontAskAgain, DontAskAgain));

        _propertyChanged = (_, _) => _ = _dispatcher.ExecuteOnUIThread(_apply.Request);
        _viewModel.PropertyChanged += _propertyChanged;
        Apply();
    }

    public Gtk.Widget Root => _root;

    /// <summary>Below the wide reader the three answers move to a row of their own, so the card stays inside the reader's minimum width.</summary>
    public bool Stacked
    {
        get => _stacked;
        set
        {
            if (_stacked == value || _disposed) return;
            _stacked = value;
            if (_buttons.GetParent() is Gtk.Box parent) parent.Remove(_buttons);
            if (value)
            {
                _stackedRow.Append(_buttons);
            }
            else
            {
                _header.InsertChildAfter(_buttons, _toggle);
            }
            _stackedRow.SetVisible(value);
        }
    }

    public string Describe()
    {
        var vm = _viewModel;
        return $"readReceipt visible={vm.IsVisible} expanded={vm.IsExpanded} sending={vm.IsSending} glyph={vm.HeaderGlyph} summary=\"{_subtitle.GetText()}\" " +
            $"detail=\"{vm.DetailText}\" caution={vm.HasCaution} cautionText=\"{vm.CautionText}\" send={_send.GetSensitive()} dontSend={_dontSend.GetSensitive()} " +
            $"dontAskAgain={_dontAskAgain.GetSensitive()} stacked={_stacked} revealed={_revealer.GetRevealChild()} shown={_root.GetVisible()}";
    }

    public void Send() => Run(_viewModel.SendCommand);

    public void DontSend() => Run(_viewModel.DeclineCommand);

    public void DontAskAgain() => Run(_viewModel.NeverAskCommand);

    public void Toggle()
    {
        if (!_disposed) _viewModel.IsExpanded = !_viewModel.IsExpanded;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _viewModel.PropertyChanged -= _propertyChanged;
        _apply.Dispose();
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
    }

    private void Run(IAsyncRelayCommand command)
    {
        if (_disposed || !command.CanExecute(null)) return;
        Observe(command.ExecuteAsync(null));
    }

    private async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { _error(exception); }
    }

    private void Apply()
    {
        if (_disposed) return;
        var vm = _viewModel;
        _root.SetVisible(vm.IsVisible);
        if (!vm.IsVisible) return;

        WinoIcons.SetGlyph(_icon, WinoIcons.Glyph(vm.HeaderGlyph));
        _subtitle.SetText(vm.SummaryText);
        _subtitle.SetTooltipText(vm.SummaryText);
        _send.SetSensitive(vm.SendCommand.CanExecute(null));
        _dontSend.SetSensitive(vm.DeclineCommand.CanExecute(null));
        _dontAskAgain.SetSensitive(vm.NeverAskCommand.CanExecute(null));

        var expanded = vm.IsExpanded;
        var expansion = expanded ? Translator.WinoIntelligence_Expanded : Translator.WinoIntelligence_Collapsed;
        var toggleName = $"{Translator.ReadReceipt_Card_Title}, {expansion}";
        WinoA11y.Label(_toggle, toggleName);
        if (_chevron.GetChild() is Gtk.Label chevronGlyph) WinoIcons.SetGlyph(chevronGlyph, WinoIcons.Glyph(expanded ? WinoIconGlyph.ChevronUp : WinoIconGlyph.ChevronDown));
        WinoA11y.Label(_chevron, toggleName);
        _chevron.SetTooltipText(expansion);
        _detail.SetText(vm.DetailText);
        _cautionText.SetText(vm.CautionText);
        _caution.SetVisible(vm.HasCaution);
        _revealer.SetRevealChild(expanded);
    }
}
