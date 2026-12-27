using System;
using System.Globalization;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.ViewModels;
using Wino.Tuval;
using Wino.Tuval.Theme;

namespace Wino.Mail.Rendering;

/// <summary>The sample conversation of the "Earlier message style" preview, shown in a head's own reader.</summary>
public static class ReplyStyleSample
{
    /// <summary>A reader for the sample: it has no account, so it never opens an encrypted message or a link.</summary>
    public static EngineMailMessageReader CreateReader(IMailView view, MailEngineHost engineHost, EngineReaderPresentation presentation)
        => new(view, engineHost, presentation, static () => throw new NotSupportedException(), static () => false);

    public static async Task ShowAsync(EngineMailMessageReader reader)
    {
        try
        {
            var options = new MailRenderingOptions
            {
                RemoteContent = RemoteContentMode.BlockAll,
                FoldEarlierMessages = true,
                FoldConversation = true
            };
            await reader.RenderAsync(new MailMessageRenderRequest(CreateMessage(), null, options, false), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The reply style preview could not be shown.");
        }
    }

    /// <summary>The user's reader theme, dark mode method and font, as a message gets them.</summary>
    /// <returns>Whether the sample is shown dark.</returns>
    public static bool ApplyPreferences(EngineReaderPresentation presentation, IPreferencesService preferences, bool isAppDark)
    {
        var isDark = preferences.ReaderContentTheme switch
        {
            MailContentTheme.Light => false,
            MailContentTheme.Dark => true,
            _ => isAppDark
        };

        presentation.IsDark = isDark;
        presentation.Method = preferences.ReaderDarkModeMethod == MailDarkModeMethod.Inverted ? DarkModeMethod.Inverted : DarkModeMethod.Adaptive;
        presentation.SetTypography(preferences.ReaderFont, preferences.ReaderFontSize);
        return isDark;
    }

    /// <summary>Whether <see cref="ApplyPreferences"/> gives another result after this preference changed.</summary>
    public static bool IsPresentationPreference(string propertyName)
        => propertyName is nameof(IPreferencesService.ReaderContentTheme) or nameof(IPreferencesService.ReaderDarkModeMethod)
            or nameof(IPreferencesService.ReaderFont) or nameof(IPreferencesService.ReaderFontSize);

    private static MimeMessage CreateMessage()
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
