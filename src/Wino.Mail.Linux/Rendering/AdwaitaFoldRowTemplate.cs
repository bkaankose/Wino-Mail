using Wino.Core.Domain.Enums;

namespace Wino.Mail.Linux.Rendering;

/// <summary>
/// The reply bubbles of conversation folding in the reader, drawn as Adwaita cards: 12 px corners, the card's soft shadow
/// instead of a border, the font of the system and a chevron at the end. The colours are libadwaita's card, hover and
/// active values for a light and a dark message; high contrast uses the system colours.
/// </summary>
internal static class AdwaitaFoldRowTemplate
{
    /// <param name="accent">The accent colour as #RRGGBB, for the focus ring; null keeps the renderer's ring.</param>
    public static string CreateSheet(ConversationReplyStyle style, string? accent)
        => Base + Layout(style)
            + (accent is null ? string.Empty : $"\n.row.focused {{ outline-color: {accent}; }}\n")
            + HighContrast;

    private const string Base = """
        .bubble {
          margin: 8px 3px;
          border: 0 solid transparent;
          border-radius: 12px;
          background: #ffffff;
          box-shadow: 0 0 0 1px rgba(0, 0, 6, 0.05), 0 1px 3px 1px rgba(0, 0, 6, 0.07), 0 2px 6px 2px rgba(0, 0, 6, 0.03);
        }
        .row {
          display: flex;
          align-items: center;
          box-sizing: border-box;
          padding: 0 12px 0 14px;
          border-radius: 12px;
          font-family: system-ui, "Adwaita Sans", Cantarell, sans-serif;
          font-size: 15px;
          line-height: 21px;
          color: rgba(0, 0, 6, 0.8);
        }
        .row.expanded { border-radius: 12px 12px 0 0; }
        .row.hovered { background: rgba(0, 0, 6, 0.04); }
        .row.pressed { background: rgba(0, 0, 6, 0.08); }
        .body { padding: 4px 14px 16px; border-radius: 0 0 12px 12px; }
        .text { flex: 1 1 auto; min-width: 0; }
        .title, .subtitle, .preview { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .title { font-weight: 700; }
        .subtitle, .preview { font-size: 13px; line-height: 18px; color: rgba(0, 0, 6, 0.6); }
        .chevron { flex: none; display: block; width: 16px; height: 16px; margin-left: 12px; margin-top: 3px; color: rgba(0, 0, 6, 0.6); }
        @media (prefers-color-scheme: dark) {
          .bubble { background: #36363a; box-shadow: 0 0 0 1px rgba(0, 0, 6, 0.1), 0 1px 3px 1px rgba(0, 0, 6, 0.16), 0 2px 6px 2px rgba(0, 0, 6, 0.08); }
          .row { color: #ffffff; }
          .row.hovered { background: rgba(255, 255, 255, 0.05); }
          .row.pressed { background: rgba(255, 255, 255, 0.1); }
          .subtitle, .preview, .chevron { color: rgba(255, 255, 255, 0.7); }
        }

        """;

    private static string Layout(ConversationReplyStyle style) => style switch
    {
        ConversationReplyStyle.OneLine => """
            .row { min-height: 46px; }
            .text { display: flex; align-items: baseline; }
            .title { flex: 0 1 auto; min-width: 0; }
            .subtitle { flex: none; margin-left: auto; padding-left: 12px; }
            """,
        ConversationReplyStyle.CompactGroup => """
            .bubble { margin: 0 2px; border: 1px solid rgba(0, 0, 6, 0.08); border-top-width: 0; border-radius: 0; box-shadow: none; }
            .bubble.first { margin-top: 8px; border-top-width: 1px; border-top-left-radius: 12px; border-top-right-radius: 12px; }
            .bubble.last { margin-bottom: 8px; border-bottom-left-radius: 12px; border-bottom-right-radius: 12px; box-shadow: 0 4px 5px -2px rgba(0, 0, 6, 0.12); }
            .row, .row.expanded { min-height: 40px; border-radius: 0; font-size: 14px; }
            .row.first { border-top-left-radius: 11px; border-top-right-radius: 11px; }
            .row.last.folded { border-bottom-left-radius: 11px; border-bottom-right-radius: 11px; }
            .body { border-radius: 0; }
            .bubble.last .body { border-radius: 0 0 11px 11px; }
            .text { display: flex; align-items: baseline; }
            .title { flex: 0 1 auto; min-width: 0; }
            .row.folded .title { max-width: max(7em, 30%); }
            .preview { display: block; flex: 1 1 0; min-width: 0; margin-left: 10px; }
            .row.expanded .preview { visibility: hidden; }
            .subtitle { flex: none; padding-left: 12px; }
            @media (prefers-color-scheme: dark) {
              .bubble { border-color: rgba(255, 255, 255, 0.09); }
              .bubble.last { box-shadow: 0 4px 5px -2px rgba(0, 0, 6, 0.3); }
            }
            """,
        _ => """
            .row { min-height: 58px; padding-top: 7px; padding-bottom: 7px; }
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
              font-weight: 700;
              color: #ffffff;
            }
            .title, .subtitle { display: block; }
            .body { padding-left: clamp(14px, 100% - 460px, 58px); }
            """
    };

    private const string HighContrast = """

        @media (forced-colors: active) {
          .bubble { background: Canvas; box-shadow: 0 0 0 1px CanvasText; }
          .row { color: CanvasText; }
          .row.hovered, .row.pressed { background: Canvas; }
          .row.focused { outline-color: CanvasText; }
          .subtitle, .preview, .chevron { color: CanvasText; }
        }
        """;
}
