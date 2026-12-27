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
/// colours, font and light or dark message. Its replies open and close.
/// </summary>
internal sealed class ReplyStylePreviewView : NSView
{
    private const int PreviewHeight = 300;

    private readonly IPreferencesService _preferences;
    private readonly IDispatcher _dispatcher;
    private readonly EngineReaderPresentation _presentation = new();
    private readonly MailView _view = new() { TranslatesAutoresizingMaskIntoConstraints = false };
    private readonly EngineMailMessageReader _reader;
    private readonly ReplyBubblePresenter _bubbles;
    private readonly NSObject _colorsChanged;
    private readonly NSObject _contrastChanged;
    private bool _isShown;
    private bool _isReleased;

    public ReplyStylePreviewView(MailEngineHost engineHost, IPreferencesService preferences, IDispatcher dispatcher)
    {
        _preferences = preferences;
        _dispatcher = dispatcher;
        TranslatesAutoresizingMaskIntoConstraints = false;
        HeightAnchor.ConstraintEqualTo(PreviewHeight).Active = true;

        var frame = new WinoSurfaceView { Stroke = WinoStyle.Separator, CornerRadius = 6 };
        WinoLayout.Fill(_view, frame, 1);
        WinoLayout.Fill(frame, this);
        _view.AccessibilityContext = new AccessibilityContext { BodyName = Translator.SettingsRendering_ConversationStyle_Preview };

        _reader = ReplyStyleSample.CreateReader(_view, engineHost, _presentation);
        _bubbles = AppKitReplyBubbles.Create(_reader, preferences, dispatcher, null);
        _preferences.PreferenceChanged += PreferenceChanged;
        _colorsChanged = NSNotificationCenter.DefaultCenter.AddObserver(NSColor.SystemColorsChanged, _ => Refresh());
        _contrastChanged = NSWorkspace.SharedWorkspace.NotificationCenter.AddObserver(NSWorkspace.DisplayOptionsDidChangeNotification, _ => Refresh());
    }

    public override void Layout()
    {
        base.Layout();
        Show();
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
        _ = ReplyStyleSample.ShowAsync(_reader);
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
