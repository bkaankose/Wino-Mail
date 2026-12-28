using Wino.Core.Domain.Enums;

namespace Wino.Mail.MacOS.Rendering;

/// <summary>The system colours the reply bubbles take, as CSS colours resolved for one appearance.</summary>
internal sealed record ReplyBubbleColors(string Separator, string Accent);

/// <summary>
/// The reply bubbles of conversation folding in the reader, drawn as AppKit disclosure boxes: compact rows with 7 pt
/// corners, the system's separator colour, 13 pt text in the reader's font and the system's disclosure triangle at the
/// start. An open reply's text starts below the name. The row keeps the arrow pointer and has a faint fill under it. Both
/// themes are in one sheet, because the message can be light in a dark app and the reverse; high contrast uses the
/// system colours.
/// </summary>
internal static class AppKitFoldRowTemplate
{
    public static string CreateSheet(ConversationReplyStyle style, ReplyBubbleColors light, ReplyBubbleColors dark, string? readerFont)
        => Base.Replace(FontPlaceholder, FontFamily(readerFont), StringComparison.Ordinal) + Layout(style) + Colors(light)
            + "@media (prefers-color-scheme: dark) {" + DarkFills + Colors(dark) + "}"
            + HighContrast;

    private const string FontPlaceholder = "/*font*/";

    // Mail text without a font of its own is in the reader font, and in Helvetica when the Mac does not have that font.
    private static string FontFamily(string? readerFont)
    {
        var name = new string([.. (readerFont ?? string.Empty).Split(',')[0].Where(static c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.')]).Trim();
        return name.Length == 0 ? "Helvetica" : $"\"{name}\", Helvetica";
    }

    private const string Base = """
        .bubble { margin: 5px 0; border: 1px solid; border-radius: 7px; background: rgba(0, 0, 0, 0.03); }
        .row {
          display: flex;
          align-items: center;
          box-sizing: border-box;
          padding: 0 10px 0 8px;
          border-radius: 6px;
          cursor: default;
          font-family: /*font*/;
          font-size: 13px;
          line-height: 17px;
          color: rgba(0, 0, 0, 0.85);
        }
        .row.expanded { border-radius: 6px 6px 0 0; }
        .row.hovered { background: rgba(0, 0, 0, 0.03); }
        .row.pressed { background: rgba(0, 0, 0, 0.07); }
        .body { padding: 5px 12px 11px 28px; border-radius: 0 0 6px 6px; }
        .text { flex: 1 1 auto; min-width: 0; }
        .title, .subtitle, .preview { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .title { font-weight: 600; }
        .subtitle, .preview { font-size: 11px; line-height: 14px; color: rgba(0, 0, 0, 0.55); }
        .chevron {
          order: -1;
          flex: none;
          display: block;
          width: 14px;
          height: 16px;
          margin-right: 6px;
          color: rgba(0, 0, 0, 0.5);
        }

        """;

    private static string Layout(ConversationReplyStyle style) => style switch
    {
        ConversationReplyStyle.OneLine => """
            .row { min-height: 30px; }
            .text { display: flex; align-items: baseline; }
            .title { flex: 0 1 auto; min-width: 0; }
            .subtitle { flex: none; margin-left: auto; padding-left: 12px; }

            """,
        ConversationReplyStyle.CompactGroup => """
            .bubble { margin: 0; border-top-width: 0; border-radius: 0; }
            .bubble.first { margin-top: 5px; border-top-width: 1px; border-top-left-radius: 7px; border-top-right-radius: 7px; }
            .bubble.last { margin-bottom: 5px; border-bottom-left-radius: 7px; border-bottom-right-radius: 7px; }
            .row, .row.expanded { min-height: 25px; border-radius: 0; }
            .row.first { border-top-left-radius: 6px; border-top-right-radius: 6px; }
            .row.last.folded { border-bottom-left-radius: 6px; border-bottom-right-radius: 6px; }
            .body { border-radius: 0; }
            .bubble.last .body { border-radius: 0 0 6px 6px; }
            .text { display: flex; align-items: baseline; }
            .title { flex: 0 1 auto; min-width: 0; }
            .row.folded .title { max-width: max(7em, 30%); }
            .preview { display: block; flex: 1 1 0; min-width: 0; margin-left: 10px; }
            .row.expanded .preview { visibility: hidden; }
            .subtitle { flex: none; padding-left: 12px; }

            """,
        _ => """
            .row { min-height: 42px; padding-top: 5px; padding-bottom: 5px; }
            .picture {
              flex: none;
              display: block;
              width: 26px;
              height: 26px;
              margin-right: 10px;
              border-radius: 13px;
              line-height: 26px;
              text-align: center;
              font-size: 10px;
              font-weight: 600;
              color: #ffffff;
            }
            .title, .subtitle { display: block; }
            /* Below the name, or at the edge in a reader too narrow for that (less than 320 px). */
            .body { padding-left: clamp(12px, 10000% - 32000px, 64px); }

            """
    };

    private const string DarkFills = """

        .bubble { background: rgba(255, 255, 255, 0.055); }
        .row { color: rgba(255, 255, 255, 0.9); }
        .row.hovered { background: rgba(255, 255, 255, 0.04); }
        .row.pressed { background: rgba(255, 255, 255, 0.1); }
        .subtitle, .preview { color: rgba(255, 255, 255, 0.6); }
        .chevron { color: rgba(255, 255, 255, 0.55); }

        """;

    private static string Colors(ReplyBubbleColors colors) => $$"""

        .bubble { border-color: {{colors.Separator}}; }
        .bubble.focused { outline-color: {{colors.Accent}}; }

        """;

    private const string HighContrast = """
        @media (forced-colors: active) {
          .bubble { border-color: CanvasText; background: Canvas; outline-color: Canvas; }
          .row { color: CanvasText; }
          .row.hovered, .row.pressed { background: Canvas; }
          .bubble.focused { outline-color: CanvasText; }
          .subtitle, .preview, .chevron { color: CanvasText; }
        }
        """;
}
