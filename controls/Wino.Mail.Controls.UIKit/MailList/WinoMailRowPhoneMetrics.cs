using Wino.Mail.Controls.Core.MailRow;

namespace Wino.Mail.Controls.UIKit.MailList;

/// <summary>
/// Measurements of the iPhone and iPad mail row for each density. The shared <see cref="WinoMailRowMetrics"/> keep the
/// desktop values, which the Mac and Windows rows read; this table is read by the UIKit row only.
/// </summary>
public static class WinoMailRowPhoneMetrics
{
    /// <summary>Content starts and ends this far from the row edges.</summary>
    public const double SideInset = 16;

    public const double AvatarSpacing = 12;
    public const double LineSpacing = 1;
    public const double SubjectPointSize = 15;
    public const double PreviewPointSize = 15;
    public const double DatePointSize = 13;
    public const double IndicatorSize = 15;
    public const double UnreadDotSize = 8;

    public static double AvatarSize(WinoMailRowDensity density) => density switch
    {
        WinoMailRowDensity.Compact => 32,
        WinoMailRowDensity.Spacious => 44,
        _ => 40
    };

    /// <summary>Point size of the sender line: Subheadline, Callout or Body.</summary>
    public static double SenderPointSize(WinoMailRowDensity density) => density switch
    {
        WinoMailRowDensity.Compact => 15,
        WinoMailRowDensity.Spacious => 17,
        _ => 16
    };

    public static int PreviewLines(WinoMailRowDensity density) => density switch
    {
        WinoMailRowDensity.Compact => 0,
        WinoMailRowDensity.Spacious => 2,
        _ => 1
    };

    public static double VerticalPadding(WinoMailRowDensity density) => density switch
    {
        WinoMailRowDensity.Compact => 11.5,
        WinoMailRowDensity.Spacious => 14.5,
        _ => 12
    };

    /// <summary>Width of the text column in a row <paramref name="rowWidth"/> wide; errs narrow so a predicted wrap is never missed.</summary>
    public static double TextWidth(double rowWidth, WinoMailRowDensity density, WinoMailRowKind kind, bool showPicture)
    {
        double width = rowWidth - 2 * SideInset;
        if (kind == WinoMailRowKind.ThreadChild) width -= WinoMailRowMetrics.ChildIndent(density);
        if (showPicture) width -= AvatarSize(density) + AvatarSpacing;
        return width - 1;
    }

    /// <summary>
    /// Row height from the platform's one-line label height. Detailed rows add the preview lines and
    /// <paramref name="tileLines"/> wrapped tile lines.
    /// </summary>
    public static double HeightFor(WinoMailRowDensity density, int tileLines, Func<double, double> lineHeight)
    {
        ArgumentNullException.ThrowIfNull(lineHeight);

        double content = lineHeight(SenderPointSize(density)) + LineSpacing + lineHeight(SubjectPointSize);
        int previewLines = PreviewLines(density);
        if (previewLines > 0) content += LineSpacing + previewLines * lineHeight(PreviewPointSize);
        if (tileLines > 0)
            content += LineSpacing + WinoMailRowMetrics.TileLineTopMargin(density) + tileLines * WinoMailRowMetrics.TileHeight + (tileLines - 1) * WinoMailRowMetrics.TileLineSpacing;

        double chrome = 2 * VerticalPadding(density);
        return Math.Max(Math.Ceiling(content + chrome), AvatarSize(density) + chrome);
    }
}
