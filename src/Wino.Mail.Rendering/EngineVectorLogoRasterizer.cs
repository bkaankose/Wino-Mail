using System;
using System.IO;
using System.Numerics;
using System.Threading;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Tuval.Dom;
using Wino.Tuval.Html;
using Wino.Tuval.Paint;
using Wino.Tuval.Policy;
using Wino.Tuval.Primitives;

namespace Wino.Mail.Rendering;

/// <summary>
/// Draws BIMI logos with the renderer: the file is parsed and sanitized the way the reader treats an SVG image, then
/// painted into a bitmap target of the engine's backend and saved as PNG.
/// </summary>
public sealed class EngineVectorLogoRasterizer(MailEngineHost host) : IVectorLogoRasterizer
{
    private static readonly ILogger Logger = Log.ForContext<EngineVectorLogoRasterizer>();

    private readonly Lock _gate = new();
    private SanitizerPolicy? _policy;

    public byte[]? RasterizeSvg(ReadOnlySpan<byte> svg, int pixelSize)
    {
        if (svg.IsEmpty || pixelSize <= 0)
            return null;

        lock (_gate)
        {
            try
            {
                _policy ??= MailPolicy.Default.Sanitizer with { SvgContent = ElementAction.Keep };

                var document = HtmlParser.ParseDocument(svg, "utf-8");
                Sanitizer.Sanitize(document, _policy, ContentContext.Reader);
                if (FindSvgRoot(document) is not { } root)
                    return null;

                var backend = host.Backend;
                using var target = backend.Graphics.CreateBitmapTarget(pixelSize, pixelSize, 1f);
                var sink = target.BeginDraw(Rgba.Transparent, Matrix3x2.Identity);
                try
                {
                    SvgImage.Draw(root, sink, new PxRect(0, 0, pixelSize, pixelSize), backend.Text, Rgba.Black, asImage: true);
                }
                finally
                {
                    target.EndDraw();
                }

                using var png = new MemoryStream();
                target.SavePng(png);
                return png.Length > 0 ? png.ToArray() : null;
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Could not draw an SVG logo");
                return null;
            }
        }
    }

    private static Element? FindSvgRoot(Document document)
    {
        var budget = 256;
        for (Node? node = document.FirstChild; node is not null && budget-- > 0; node = node.FirstChild ?? Following(node))
        {
            if (node is Element element && SvgImage.IsRoot(element))
                return element;
        }

        return null;
    }

    private static Node? Following(Node node)
    {
        for (Node? n = node; n is not null; n = n.Parent)
        {
            if (n.NextSibling is { } next)
                return next;
        }

        return null;
    }
}
