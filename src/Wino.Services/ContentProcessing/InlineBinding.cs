#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using HtmlAgilityPack;

namespace Wino.Services.ContentProcessing;

internal sealed record InlineBinding(HtmlNode? Node, string? Literal, string OpeningTag, string ClosingTag)
{
    public bool IsLiteral => Literal != null;

    public static InlineBinding ForLiteral(string literal)
    {
        return new InlineBinding(null, literal, string.Empty, string.Empty);
    }

    public static InlineBinding ForElement(HtmlNode node)
    {
        StringBuilder stringBuilder = new StringBuilder().Append('<').Append(node.OriginalName);
        foreach (HtmlAttribute item in (IEnumerable<HtmlAttribute>)node.Attributes)
        {
            stringBuilder.Append(' ').Append(item.OriginalName).Append("=\"")
                .Append(HtmlText.QuoteRawAttribute(item.Value ?? string.Empty))
                .Append('"');
        }
        stringBuilder.Append('>');
        return new InlineBinding(node, null, stringBuilder.ToString(), "</" + node.OriginalName + ">");
    }
}
