using System;
using System.Globalization;
using System.Net;
using System.Text;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using MimeKit;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels;
using Wino.Mail.WinUI.Rendering;
using Wino.Tuval.Theme;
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

        _reader = new EngineMailMessageReader(_view, App.Current.Services.GetRequiredService<MailEngineHost>(), _presentation,
            static () => throw new NotSupportedException(), static () => false);
        _bubbles = new ReplyBubblePresenter(_reader, Palette, _preferencesService, null, null);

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

        try
        {
            var options = new MailRenderingOptions
            {
                RemoteContent = RemoteContentMode.BlockAll,
                FoldEarlierMessages = true,
                FoldConversation = true
            };
            await _reader.RenderAsync(new MailMessageRenderRequest(CreateSample(), null, options, false), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The reply style preview could not be shown.");
        }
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
        if (propertyName is nameof(IPreferencesService.ReaderContentTheme) or nameof(IPreferencesService.ReaderDarkModeMethod)
            or nameof(IPreferencesService.ReaderFont) or nameof(IPreferencesService.ReaderFontSize))
        {
            DispatcherQueue.TryEnqueue(ApplyPresentation);
        }
    }

    private void ApplyPresentation()
    {
        var isDark = _preferencesService.ReaderContentTheme switch
        {
            MailContentTheme.Light => false,
            MailContentTheme.Dark => true,
            _ => _underlyingThemeService.IsUnderlyingThemeDark()
        };

        ViewHost.RequestedTheme = isDark ? ElementTheme.Dark : ElementTheme.Light;
        _presentation.IsDark = isDark;
        _presentation.Method = _preferencesService.ReaderDarkModeMethod == MailDarkModeMethod.Inverted ? DarkModeMethod.Inverted : DarkModeMethod.Adaptive;
        _presentation.SetTypography(_preferencesService.ReaderFont, _preferencesService.ReaderFontSize);
        _presentation.ApplyTo(_view);
    }

    private static MimeMessage CreateSample()
    {
        (string Name, string Address, string Text, int Hours)[] replies =
        [
            ("Ada Lindqvist", "ada@example.com", Translator.SettingsRendering_ConversationStyle_SampleReply1, 3),
            ("Omar Haddad", "omar@example.com", Translator.SettingsRendering_ConversationStyle_SampleReply2, 21),
            ("Mei Tanaka", "mei@example.com", Translator.SettingsRendering_ConversationStyle_SampleReply3, 29)
        ];

        var html = new StringBuilder("<div>").Append(WebUtility.HtmlEncode(Translator.SettingsRendering_ConversationStyle_SampleMessage)).Append("</div><br>");

        foreach (var (name, address, text, hours) in replies)
        {
            var date = DateTime.Now.AddHours(-hours).ToString("ddd, MMM d, yyyy 'at' h:mm tt", CultureInfo.InvariantCulture);
            html.Append(CultureInfo.InvariantCulture, $"<div class=\"gmail_quote\"><div class=\"gmail_attr\">On {date}, {name} &lt;{address}&gt; wrote:<br></div><blockquote class=\"gmail_quote\"><div>{WebUtility.HtmlEncode(text)}</div>");
        }

        foreach (var _ in replies)
            html.Append("</blockquote></div>");

        return new MimeMessage { Body = new TextPart("html") { Text = html.ToString() } };
    }
}
