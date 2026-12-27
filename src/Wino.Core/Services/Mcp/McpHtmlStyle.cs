#nullable enable
using System.Collections.Generic;
using System.Linq;
using Wino.Tuval.Dom;
using Wino.Tuval.Html;
using Wino.Tuval.Policy;
using Wino.Tuval.Primitives;
using Wino.Tuval.Style;

namespace Wino.Core.Services.Mcp;

/// <summary>What a reader sees of an HTML mail, from its computed styles.</summary>
internal static class McpHtmlStyle
{
    private const float SmallestVisibleFontPx = 2;
    private const float LowestVisibleOpacity = 0.05f;
    private const double LowestVisibleContrast = 1.1;

    /// <summary>
    /// The HTML without the text the sender hid: not displayed, almost no size, transparent, or in the colour of its
    /// background. Style sheets count, not only the styles on the elements.
    /// </summary>
    public static string RemoveHiddenText(string html)
    {
        var document = HtmlParser.ParseDocument(html, new HtmlParseOptions { StandardsMode = true });
        var style = Compute(document);
        var hidden = new List<Node>();
        foreach (var element in TreeOrder.Descendants(document))
        {
            if (style.GetStyle(element) is not { } computed)
                continue;

            if (computed.IsDisplayNone || computed.Visual.Opacity < LowestVisibleOpacity || IsCollapsed(computed))
                hidden.Add(element);
            else if (HasOwnText(element) && IsTextInvisible(element, computed, style))
                hidden.AddRange(OwnText(element));
        }

        foreach (var node in hidden.Where(static node => node is not Element element || (!element.IsHtml(KnownAtoms.Html) && !element.IsHtml(KnownAtoms.Head) && !element.IsHtml(KnownAtoms.Body))))
            node.Remove();
        return HtmlSerializer.Serialize(document);
    }

    /// <summary>
    /// The contrast of the hardest text to read, or null when all of it passes. The composer has its own check on the
    /// open editor; this one reads the HTML with the same limits (WCAG AA) and leaves text on pictures alone.
    /// </summary>
    public static double? LowestContrast(string html)
    {
        var document = HtmlParser.ParseDocument(html, new HtmlParseOptions { StandardsMode = true });
        var style = Compute(document);
        double? lowest = null;
        foreach (var element in TreeOrder.Descendants(document))
        {
            if (!HasOwnText(element) || style.GetStyle(element) is not { IsDisplayNone: false } computed || !computed.Text.Visible || computed.Color.A == 0
                || Backdrop(element, style) is not { } backdrop)
                continue;

            var size = computed.Font.SizePx;
            var isLarge = size >= 24 || (size >= 18.66f && computed.Font.Weight >= 700);
            var ratio = Rgba.ContrastRatio(computed.Color.BlendOver(backdrop), backdrop);
            if (ratio < (isLarge ? 3 : 4.5) && ratio < (lowest ?? double.MaxValue))
                lowest = ratio;
        }

        return lowest;
    }

    private static bool HasOwnText(Element element)
    {
        for (var child = element.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is Text text && !string.IsNullOrWhiteSpace(text.Data))
                return true;
        }

        return false;
    }

    private static Rgba? Backdrop(Element element, StyleEngine style)
    {
        var layers = new Stack<Rgba>();
        for (Element? current = element; current is not null; current = current.Parent as Element)
        {
            if (style.GetStyle(current) is not { } computed)
                continue;
            if (computed.Background.HasImage)
                return null;
            if (computed.Background.Color.A == 0)
                continue;

            layers.Push(computed.Background.Color);
            if (computed.Background.Color.A == 255)
                break;
        }

        var backdrop = Rgba.White;
        while (layers.TryPop(out var layer))
            backdrop = layer.BlendOver(backdrop);
        return backdrop;
    }

    private static StyleEngine Compute(Document document)
    {
        var style = new StyleEngine(document, new StyleEngineOptions { CssPolicy = MailPolicy.Default.Css })
        {
            Environment = new StyleEnvironment { Viewport = new PxSize(800, 600) }
        };
        style.Update();
        return style;
    }

    private static bool IsTextInvisible(Element element, ComputedStyle computed, StyleEngine style)
    {
        if (!computed.Text.Visible || computed.Font.SizePx < SmallestVisibleFontPx || computed.Color.A == 0)
            return true;

        return Backdrop(element, style) is { } backdrop && Rgba.ContrastRatio(computed.Color.BlendOver(backdrop), backdrop) < LowestVisibleContrast;
    }

    private static bool IsCollapsed(ComputedStyle computed)
        => computed.Box.OverflowY != Overflow.Visible && (IsZero(computed.Box.MaxHeight) || IsZero(computed.Box.Height));

    private static bool IsZero(Length length) => length == Length.Px(0);

    private static IEnumerable<Node> OwnText(Element element)
    {
        for (var child = element.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is Text)
                yield return child;
        }
    }
}
