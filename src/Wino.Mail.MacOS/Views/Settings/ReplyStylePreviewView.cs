using AppKit;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Rendering;
using Wino.Mail.Rendering;
using Wino.Presentation.AppKit;
using Wino.Tuval.Accessibility;
using MailView = Wino.Tuval.AppKit.MailView;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// A sample conversation in the real reader, so that the reply style shows as it will in a message: the same renderer,
/// colours, font and light or dark message. Its replies open and close, and the preview is as high as they are.
/// </summary>
internal sealed class ReplyStylePreviewView : NSView
{
    // Until the sample is laid out; about its height with every reply closed.
    private const int InitialHeight = 200;
    private const int MinimumHeight = 80;

    private readonly IPreferencesService _preferences;
    private readonly IDispatcher _dispatcher;
    private readonly EngineReaderPresentation _presentation = new();
    private readonly MailView _view = new() { TranslatesAutoresizingMaskIntoConstraints = false };
    private readonly EngineMailMessageReader _reader;
    private readonly ReplyBubblePresenter _bubbles;
    private readonly NSLayoutConstraint _height;
    private readonly NSObject _colorsChanged;
    private readonly NSObject _contrastChanged;
    private bool _isShown;
    private bool _isReleased;

    public ReplyStylePreviewView(MailEngineHost engineHost, IPreferencesService preferences, IDispatcher dispatcher)
    {
        _preferences = preferences;
        _dispatcher = dispatcher;
        TranslatesAutoresizingMaskIntoConstraints = false;
        _height = HeightAnchor.ConstraintEqualTo(InitialHeight);
        _height.Active = true;

        var frame = new WinoSurfaceView { Stroke = WinoStyle.Separator, CornerRadius = 6 };
        WinoLayout.Fill(_view, frame, 1);
        WinoLayout.Fill(frame, this);
        _view.AccessibilityContext = new AccessibilityContext { BodyName = Translator.SettingsRendering_ConversationStyle_Preview };

        _reader = ReplyStyleSample.CreateReader(_view, engineHost, _presentation);
        _bubbles = AppKitReplyBubbles.Create(_reader, preferences, dispatcher, null);
        _view.ContentSizeChanged += ContentSizeChanged;
        _preferences.PreferenceChanged += PreferenceChanged;
        _colorsChanged = NSNotificationCenter.DefaultCenter.AddObserver(NSColor.SystemColorsChanged, _ => Refresh());
        _contrastChanged = NSWorkspace.SharedWorkspace.NotificationCenter.AddObserver(NSWorkspace.DisplayOptionsDidChangeNotification, _ => Refresh());
    }

    public override void Layout()
    {
        base.Layout();
        if (!_isReleased) _bubbles.SetWidth(_view.Frame.Width);
        Show();
    }

    private void ContentSizeChanged(object? sender, EventArgs args) => UpdateHeight();

    private void UpdateHeight()
    {
        if (_isReleased || !_reader.HasMessage || _view.Reader is not { } reader) return;
        var height = (nfloat)Math.Max(MinimumHeight, Math.Ceiling(reader.NaturalHeight) + 2);
        if (_height.Constant != height) _height.Constant = height;
    }

    public override void ViewDidUnhide()
    {
        base.ViewDidUnhide();
        NeedsLayout = true;
    }

    // The engine starts when the preview is first seen, with the width the message is laid out for.
    private void Show()
    {
        if (Window is null || IsHiddenOrHasHiddenAncestor || _view.Frame.Width <= 0 || _isShown || _isReleased) return;
        _isShown = true;
        _bubbles.StartWatching();
        ApplyPresentation();
        _reader.Attach();
        _ = ShowSampleAsync();
    }

    private async Task ShowSampleAsync()
    {
        await ReplyStyleSample.ShowAsync(_reader);
        UpdateHeight();
    }

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        ApplyPresentation();
    }

    /// <summary>Stops the engine view; the page calls it when it is released.</summary>
    public void Release()
    {
        if (_isReleased) return;
        _isReleased = true;
        _view.ContentSizeChanged -= ContentSizeChanged;
        _colorsChanged.Dispose();
        _contrastChanged.Dispose();
        _preferences.PreferenceChanged -= PreferenceChanged;
        _bubbles.StopWatching();
        if (!_isShown) return;
        _ = _reader.ClearAsync();
        _reader.Detach();
    }

    private void Refresh()
    {
        if (!_isShown || _isReleased) return;
        _bubbles.Apply();
        ApplyPresentation();
    }

    private void PreferenceChanged(object? sender, string name)
    {
        if (ReplyStyleSample.IsPresentationPreference(name)) _ = _dispatcher.ExecuteOnUIThread(ApplyPresentation);
    }

    private void ApplyPresentation()
    {
        if (!_isShown || _isReleased) return;
        ReplyStyleSample.ApplyPreferences(_presentation, _preferences, WinoIcons.IsDark(EffectiveAppearance));
        _presentation.IsHighContrast = NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldIncreaseContrast;
        _presentation.ApplyTo(_view);
    }
}
