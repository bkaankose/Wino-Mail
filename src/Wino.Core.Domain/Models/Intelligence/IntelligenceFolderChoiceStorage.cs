#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Wino.Core.Domain.Models.Intelligence;

/// <summary>
/// One line per folder Wino Intelligence reads: the flags, a tab, then the remote folder id. The flags come first
/// so a folder id is read whole whatever it contains.
/// </summary>
public static class IntelligenceFolderChoiceStorage
{
    private const char SmartLabelsFlag = 'L';
    private const char BriefingFlag = 'B';

    public static IReadOnlyDictionary<string, (bool SmartLabels, bool Briefing)> Parse(string? value)
    {
        var choices = new Dictionary<string, (bool SmartLabels, bool Briefing)>(StringComparer.Ordinal);
        foreach (var line in (value ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = line.IndexOf('\t');
            if (separator <= 0 || separator == line.Length - 1)
                continue;

            var flags = line[..separator];
            var folderId = line[(separator + 1)..].TrimEnd('\r');
            var smartLabels = flags.Contains(SmartLabelsFlag);
            var briefing = flags.Contains(BriefingFlag);
            if (!string.IsNullOrWhiteSpace(folderId) && (smartLabels || briefing))
                choices[folderId] = (smartLabels, briefing);
        }

        return choices;
    }

    public static string Serialize(IReadOnlyDictionary<string, (bool SmartLabels, bool Briefing)> choices)
    {
        var builder = new StringBuilder();
        foreach (var (folderId, flags) in choices.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(folderId) || !(flags.SmartLabels || flags.Briefing))
                continue;

            if (builder.Length > 0)
                builder.Append('\n');
            if (flags.SmartLabels)
                builder.Append(SmartLabelsFlag);
            if (flags.Briefing)
                builder.Append(BriefingFlag);
            builder.Append('\t').Append(folderId);
        }

        return builder.ToString();
    }
}
