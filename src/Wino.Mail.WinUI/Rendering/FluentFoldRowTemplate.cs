using Wino.Tuval;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>
/// The reply bubbles of conversation folding in the reader: every earlier message is a card of its own (the card fill
/// and stroke, 8 px corners) with a 46 px header and the chevron glyph of Segoe Fluent Icons. The colours are the Fluent theme resources
/// (CardBackgroundFillColorDefault, CardStrokeColorDefault, TextFillColorPrimary and TextFillColorSecondary) for the
/// message's light or dark theme; forced colours use the system colours.
/// </summary>
internal static class FluentFoldRowTemplate
{
    public static FoldRowTemplate Instance { get; } = new("""
        .bubble {
          margin: 8px 0;
          border: 1px solid rgba(0, 0, 0, 0.1);
          border-radius: 8px;
          background: rgba(255, 255, 255, 0.7);
        }
        .body { padding: 4px 16px 18px; }
        .row {
          display: flex;
          align-items: center;
          box-sizing: border-box;
          min-height: 46px;
          padding: 0 0 0 16px;
          border-radius: 7px;
          font-family: "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif;
          font-size: 14px;
          color: rgba(0, 0, 0, 0.8956);
        }
        .row.expanded { border-radius: 7px 7px 0 0; }
        .text { flex: 1 1 auto; min-width: 0; overflow: hidden; white-space: nowrap; text-overflow: ellipsis; }
        .title { font-weight: 600; }
        .subtitle { margin-left: 8px; font-size: 12px; color: rgba(0, 0, 0, 0.6063); }
        .chevron {
          flex: none;
          display: block;
          width: 32px;
          height: 32px;
          margin: 0 8px 0 20px;
          line-height: 32px;
          text-align: center;
          font-family: "Segoe Fluent Icons", "Segoe MDL2 Assets";
          font-size: 12px;
          color: rgba(0, 0, 0, 0.6063);
        }
        .row.folded .chevron::before { content: "\E70D"; }
        .row.expanded .chevron::before { content: "\E70E"; }
        @media (prefers-color-scheme: dark) {
          .bubble { border-color: rgba(255, 255, 255, 0.08); background: rgba(255, 255, 255, 0.0512); }
          .row { color: #ffffff; }
          .subtitle, .chevron { color: rgba(255, 255, 255, 0.786); }
        }
        @media (forced-colors: active) {
          .bubble { border-color: CanvasText; background: Canvas; }
          .row { color: CanvasText; }
          .subtitle, .chevron { color: CanvasText; }
        }
        """) { Bubbles = true };
}
