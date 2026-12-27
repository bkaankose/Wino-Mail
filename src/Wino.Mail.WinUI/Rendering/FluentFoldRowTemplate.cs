using System.Globalization;
using Windows.UI;
using Wino.Core.Domain.Enums;
using Wino.Tuval;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>The bubble colours of one theme, as the ReplyBubble brushes of Styles/Colors.xaml resolve them.</summary>
internal sealed record ReplyBubbleColors(
    Color Background, Color BackgroundPointerOver, Color BackgroundPressed,
    Color Border, Color BorderPointerOver, Color BorderPressed,
    Color ContentBackground,
    Color ChevronPointerOver, Color ChevronPressed,
    Color Foreground, Color SecondaryForeground);

/// <summary>
/// The reply bubbles of conversation folding in the reader, drawn as a WinUI Expander: its header, border, chevron
/// button and content area, in one of three layouts. Both themes are in one sheet, because the message can be light in a
/// dark app and the reverse; high contrast uses the system colours.
/// </summary>
internal static class FluentFoldRowTemplate
{
    public static string CreateSheet(ConversationReplyStyle style, ReplyBubbleColors light, ReplyBubbleColors dark)
        => Base + Layout(style) + Colors(light)
            + "@media (prefers-color-scheme: dark) {" + Colors(dark) + "}"
            + HighContrast;

    public static FoldRowTemplate Create(ConversationReplyStyle style, string sheet) => new(sheet)
    {
        Bubbles = true,
        MaxTitleLength = style == ConversationReplyStyle.CompactGroup ? CompactNameLength : 0,
    };

    private const int CompactNameLength = 20;

    private const string Base = """
        .bubble { border: 1px solid; border-radius: 4px; margin: 4px 0; }
        .row {
          display: flex;
          align-items: center;
          box-sizing: border-box;
          padding: 0 0 0 16px;
          border-radius: 3px;
          font-family: "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif;
          font-size: 14px;
          line-height: 20px;
        }
        .row.expanded { border-bottom-width: 1px; border-bottom-style: solid; border-radius: 3px 3px 0 0; }
        .body { padding: 16px; border-radius: 0 0 3px 3px; }
        .text { flex: 1 1 auto; min-width: 0; }
        .title, .subtitle, .preview { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .title { font-weight: 600; }
        .subtitle { font-size: 12px; line-height: 16px; }
        .chevron {
          flex: none;
          display: block;
          width: 32px;
          height: 32px;
          margin: 0 8px 0 20px;
          border-radius: 4px;
          line-height: 32px;
          text-align: center;
          font-family: "Segoe Fluent Icons", "Segoe MDL2 Assets";
          font-size: 12px;
        }
        .row.folded .chevron::before { content: "\E70D"; }
        .row.expanded .chevron::before { content: "\E70E"; }
        """;

    private static string Layout(ConversationReplyStyle style) => style switch
    {
        ConversationReplyStyle.OneLine => """
            .row { min-height: 40px; }
            .text { display: flex; align-items: baseline; }
            .title { flex: 0 1 auto; min-width: 0; }
            .subtitle { flex: none; margin-left: auto; padding-left: 12px; }
            """,
        ConversationReplyStyle.CompactGroup => """
            .bubble { margin: 0; border-top-width: 0; border-radius: 0; }
            .bubble.first { margin-top: 4px; border-top-width: 1px; border-top-left-radius: 4px; border-top-right-radius: 4px; }
            .bubble.last { margin-bottom: 4px; border-bottom-left-radius: 4px; border-bottom-right-radius: 4px; }
            .row { min-height: 34px; padding-left: 12px; border-radius: 0; font-size: 13px; }
            .row.first { border-top-left-radius: 3px; border-top-right-radius: 3px; }
            .row.last.folded { border-bottom-left-radius: 3px; border-bottom-right-radius: 3px; }
            .body { padding: 12px; border-radius: 0; }
            .bubble.last .body { border-radius: 0 0 3px 3px; }
            .text { display: flex; align-items: baseline; }
            .title { flex: 0 1 auto; min-width: 0; }
            .row.folded .title { max-width: max(7em, 30%); }
            .preview { display: block; flex: 1 1 0; min-width: 0; margin-left: 10px; font-size: 12px; }
            .row.expanded .preview { visibility: hidden; }
            .subtitle { flex: none; padding-left: 12px; }
            .chevron { width: 26px; height: 26px; margin: 0 4px 0 12px; line-height: 26px; font-size: 10px; }
            """,
        _ => """
            .row { min-height: 52px; padding-top: 7px; padding-bottom: 7px; }
            .picture {
              flex: none;
              display: block;
              width: 32px;
              height: 32px;
              margin-right: 12px;
              border-radius: 16px;
              line-height: 32px;
              text-align: center;
              font-size: 13px;
              font-weight: 600;
              color: #ffffff;
            }
            .title, .subtitle { display: block; }
            .body { padding-left: clamp(16px, 100% - 460px, 60px); }
            """
    };

    private static string Colors(ReplyBubbleColors c) => $$"""

        .bubble, .row { border-color: {{Css(c.Border)}}; }
        .bubble.hovered, .row.hovered { border-color: {{Css(c.BorderPointerOver)}}; }
        .bubble.pressed, .row.pressed { border-color: {{Css(c.BorderPressed)}}; }
        .row { background: {{Css(c.Background)}}; color: {{Css(c.Foreground)}}; }
        .row.hovered { background: {{Css(c.BackgroundPointerOver)}}; }
        .row.pressed { background: {{Css(c.BackgroundPressed)}}; }
        .body { background: {{Css(c.ContentBackground)}}; }
        .subtitle, .preview { color: {{Css(c.SecondaryForeground)}}; }
        .row.hovered .chevron { background: {{Css(c.ChevronPointerOver)}}; }
        .row.pressed .chevron { background: {{Css(c.ChevronPressed)}}; }

        """;

    private const string HighContrast = """
        @media (forced-colors: active) {
          .bubble, .row { border-color: ButtonText; }
          .row { background: ButtonFace; color: ButtonText; }
          .row.hovered, .row.pressed { background: ButtonFace; border-color: Highlight; }
          .bubble.hovered, .bubble.pressed { border-color: Highlight; }
          .body { background: Canvas; }
          .subtitle, .preview, .chevron { color: ButtonText; }
          .row.hovered .chevron, .row.pressed .chevron { background: ButtonFace; }
        }
        """;

    private static string Css(Color color)
        => string.Create(CultureInfo.InvariantCulture, $"rgba({color.R}, {color.G}, {color.B}, {color.A / 255.0:0.####})");
}
