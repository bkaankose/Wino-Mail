#nullable enable
using System;

namespace Wino.Core.Domain.Interfaces;

/// <summary>Draws a sanitized SVG logo into a square PNG. Supplied by hosts that carry the mail renderer.</summary>
public interface IVectorLogoRasterizer
{
    /// <summary>The PNG bytes, or null when the SVG cannot be read or drawn.</summary>
    byte[]? RasterizeSvg(ReadOnlySpan<byte> svg, int pixelSize);
}
