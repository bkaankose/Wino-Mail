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

    /// <summary>
    /// The moment the header names, from any text beside the sender ("Am 5. Dez. 2026 um 15:04 schrieb ...", or a
    /// Turkish or Chinese header with the date after the sender). Null when it is not certain.
    /// </summary>
    public static DateTime? ReadMoment(TrimmedBlock block)
    {
        if (Read(block) is { } date && WrittenDate.Read(date) is { } moment)
            return moment;

        if (block.HeaderText is not { Length: > 0 } header || FindSender(block, header) is not { } sender)
            return null;

        var before = header[..sender.Start];
        var text = before.AsSpan().ContainsAnyInRange('0', '9') ? before : header[sender.End..];

        return text.Length <= MaxLength ? WrittenDate.Read(text) : null;
    }

    private static (int Start, int End)? FindSender(TrimmedBlock block, string header)
    {
        var sender = string.IsNullOrWhiteSpace(block.SenderName) ? block.SenderAddress : block.SenderName;

        if (string.IsNullOrWhiteSpace(sender) || header.IndexOf(sender, StringComparison.OrdinalIgnoreCase) is not (>= 0 and var start))
            return null;

        var end = start + sender.Length;

        if (block.SenderAddress is { Length: > 0 } address && header.IndexOf(address, start, StringComparison.OrdinalIgnoreCase) is >= 0 and var position)
            end = Math.Max(end, position + address.Length);

        return (start, end);
    }

    public static string? Read(TrimmedBlock block)
    {
        if (block.HeaderText is not { Length: > 0 } header || FindSender(block, header) is not { } sender)
            return null;

        string date;
        var before = header[..sender.Start].Trim();

        if (before.EndsWith(',') || before.EndsWith('،'))
        {
            date = before[..^1];

            if (date.StartsWith("On ", StringComparison.OrdinalIgnoreCase))
                date = date[3..];
        }
        else
        {
            date = OutlookDate().Match(header[sender.End..]).Groups["date"].Value;
        }

        date = date.Trim();

        return date.Length <= MaxLength && date.AsSpan().ContainsAnyInRange('0', '9') ? date : null;
    }
}
