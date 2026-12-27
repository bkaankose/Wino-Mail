using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.Linux.Rendering;
using Wino.Mail.Rendering;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;
using MailView = Wino.Tuval.Gtk.MailView;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// A sample conversation in the real reader, so that the reply style shows as it will in a message: the same renderer,
/// colours, font and light or dark message. Its replies open and close.
/// </summary>
internal sealed class ReplyStylePreview : IDisposable
{
    private const int PreviewHeight = 340;

    private readonly IPreferencesService _preferences;
    private readonly IDispatcher _dispatcher;
    private readonly LinuxEngineSystemSettings _systemSettings;
    private readonly EngineReaderPresentation _presentation = new();
    private readonly MailView _view = new();
    private readonly EngineMailMessageReader _reader;
    private readonly ReplyBubblePresenter _bubbles;
    private readonly IDisposable _themeChanged;
    private readonly IDisposable _mapped;
    private IDisposable? _showLater;
    private bool _isShown;
    private bool _disposed;

    public ReplyStylePreview(MailEngineHost engineHost, LinuxEngineSystemSettings systemSettings, IPreferencesService preferences, IDispatcher dispatcher)
    {
        _preferences = preferences;
        _dispatcher = dispatcher;
        _systemSettings = systemSettings;

        var frame = Adw.Bin.New();
        frame.AddCssClass(WinoCssClass.ReaderBody);
        frame.SetOverflow(Gtk.Overflow.Hidden);
        frame.SetSizeRequest(-1, PreviewHeight);
        frame.SetChild(_view.Widget);
        Root = frame;
        WinoA11y.Label(_view.FocusWidget, Translator.SettingsRendering_ConversationStyle_Preview);

        _reader = ReplyStyleSample.CreateReader(_view, engineHost, _presentation);
        _bubbles = AdwaitaReplyBubbles.Create(_reader, systemSettings, preferences, dispatcher, null);
        _preferences.PreferenceChanged += PreferenceChanged;
        _systemSettings.Changed += SystemSettingsChanged;
        _themeChanged = GtkSignals.OnNotify(Adw.StyleManager.GetDefault(), "dark", ApplyPresentation);
        // The page is built with the preview folded away: the engine starts when it is first seen.
        _mapped = GtkSignals.Connect<Gtk.Widget>(h => frame.OnMap += h, h => frame.OnMap -= h, (_, _) => Show());
    }

    public Gtk.Widget Root { get; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _mapped.Dispose();
        _showLater?.Dispose();
        _themeChanged.Dispose();
        _systemSettings.Changed -= SystemSettingsChanged;
        _preferences.PreferenceChanged -= PreferenceChanged;
        _bubbles.StopWatching();
        if (_isShown)
        {
            _ = _reader.ClearAsync();
            _reader.Detach();
        }
        _view.Dispose();
    }

    // A message is laid out for the width at the start of its load, so it waits for the first allocation.
    private void Show()
    {
        if (_isShown || _disposed || !Root.GetMapped()) return;
        if (_view.Widget.GetWidth() <= 0)
        {
            _showLater?.Dispose();
            _showLater = MainLoop.Delay(30, Show);
            return;
        }

        _isShown = true;
        _bubbles.StartWatching();
        ApplyPresentation();
        _reader.Attach();
        _ = ReplyStyleSample.ShowAsync(_reader);
    }

    private void SystemSettingsChanged(object? sender, EventArgs e)
    {
        if (_isShown) _bubbles.Apply();
        ApplyPresentation();
    }

    private void PreferenceChanged(object? sender, string name)
    {
        if (ReplyStyleSample.IsPresentationPreference(name)) _ = _dispatcher.ExecuteOnUIThread(ApplyPresentation);
    }

    private void ApplyPresentation()
    {
        if (_disposed || !_isShown) return;
        ReplyStyleSample.ApplyPreferences(_presentation, _preferences, Adw.StyleManager.GetDefault().Dark);
        _presentation.IsHighContrast = _systemSettings.IsHighContrast;
        _presentation.TextScale = LinuxEngineSystemSettings.TextScale;
        _presentation.ApplyTo(_view);
    }
}
