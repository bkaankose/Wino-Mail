using System;
using System.Text.RegularExpressions;
using Wino.Tuval;

namespace Wino.Mail.Rendering;

/// <summary>
/// The date a reply's own header shows, as it is written there: what stands before the sender in "On (date), (sender) wrote:",
/// or the second line of an Outlook header ("From: ... Sent: (date) To: ..."). Null for any other header.
/// </summary>
internal static partial class ReplyHeaderDate
{
    private const int MaxLength = 80;

    // The label after the date is one word, so "AM To:" does not count as a label.
    [GeneratedRegex(@"^[^\d:：]*[:：]\s*(?<date>[^\d:：]*\d.*?)\s+[^\d\s:：]+\s?[:：](\s|$)", RegexOptions.CultureInvariant)]
    private static partial Regex OutlookDate();

    public static string? Read(TrimmedBlock block)
    {
        var sender = string.IsNullOrWhiteSpace(block.SenderName) ? block.SenderAddress : block.SenderName;

        if (block.HeaderText is not { Length: > 0 } header || string.IsNullOrWhiteSpace(sender))
            return null;

        var start = header.IndexOf(sender, StringComparison.OrdinalIgnoreCase);

        if (start < 0)
            return null;

        string date;
        var before = header[..start].Trim();

        if (before.EndsWith(',') || before.EndsWith('،'))
        {
            date = before[..^1];

            if (date.StartsWith("On ", StringComparison.OrdinalIgnoreCase))
                date = date[3..];
        }
        else
        {
            var end = start + sender.Length;

            if (block.SenderAddress is { Length: > 0 } address && header.IndexOf(address, start, StringComparison.OrdinalIgnoreCase) is >= 0 and var position)
                end = Math.Max(end, position + address.Length);

            date = OutlookDate().Match(header[end..]).Groups["date"].Value;
        }

        date = date.Trim();

        return date.Length <= MaxLength && date.AsSpan().ContainsAnyInRange('0', '9') ? date : null;
    }
}
