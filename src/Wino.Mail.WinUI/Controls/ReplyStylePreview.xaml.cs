using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Rendering;
using Wino.Mail.WinUI.Rendering;
using Wino.Tuval.WinUI;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// A sample conversation in the real reader, so that the reply style shows as it will in a message: the same renderer,
/// colours, font and light or dark message. Its replies open and close.
/// </summary>
public sealed partial class ReplyStylePreview : UserControl
{
    private readonly IPreferencesService _preferencesService = App.Current.Services.GetRequiredService<IPreferencesService>();
    private readonly IUnderlyingThemeService _underlyingThemeService = App.Current.Services.GetRequiredService<IUnderlyingThemeService>();
    private readonly EngineReaderPresentation _presentation = new();
    private readonly MailView _view = new();
    private readonly EngineMailMessageReader _reader;
    private readonly ReplyBubblePresenter _bubbles;

    public ReplyStylePreview()
    {
        InitializeComponent();

        AutomationProperties.SetAutomationId(_view, "ReplyStylePreview");
        AutomationProperties.SetName(_view, Translator.SettingsRendering_ConversationStyle_Preview);
        _view.ContentCornerRadius = ViewHost.CornerRadius;
        ViewHost.Children.Add(_view);

        _reader = ReplyStyleSample.CreateReader(_view, App.Current.Services.GetRequiredService<MailEngineHost>(), _presentation);
        _bubbles = FluentReplyBubbles.Create(_reader, Palette, _preferencesService, null, null);

        Loaded += PreviewLoaded;
        Unloaded += PreviewUnloaded;
        ActualThemeChanged += (_, _) => ApplyPresentation();
    }

    private async void PreviewLoaded(object sender, RoutedEventArgs e)
    {
        _presentation.AppearanceChanged -= AppearanceChanged;
        _presentation.AppearanceChanged += AppearanceChanged;
        _presentation.StartWatching(XamlRoot);
        _preferencesService.PreferenceChanged -= PreferenceChanged;
        _preferencesService.PreferenceChanged += PreferenceChanged;
        _bubbles.StartWatching();
        ApplyPresentation();

        await ReplyStyleSample.ShowAsync(_reader);
    }

    private void PreviewUnloaded(object sender, RoutedEventArgs e)
    {
        _bubbles.StopWatching();
        _preferencesService.PreferenceChanged -= PreferenceChanged;
        _presentation.StopWatching();
        _presentation.AppearanceChanged -= AppearanceChanged;
        _reader.Detach();
    }

    private void AppearanceChanged(object? sender, EventArgs e) => ApplyPresentation();

    private void PreferenceChanged(object? sender, string propertyName)
    {
        if (ReplyStyleSample.IsPresentationPreference(propertyName))
            DispatcherQueue.TryEnqueue(ApplyPresentation);
    }

    private void ApplyPresentation()
    {
        var isDark = ReplyStyleSample.ApplyPreferences(_presentation, _preferencesService, _underlyingThemeService.IsUnderlyingThemeDark());
        ViewHost.RequestedTheme = isDark ? ElementTheme.Dark : ElementTheme.Light;
        _presentation.ApplyTo(_view);
    }
}
