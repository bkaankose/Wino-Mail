#nullable enable
using System;
using System.Collections.Generic;
using Wino.AI;
using Wino.Mail.Contracts.Intelligence;
using Wino.Services.ContentProcessing;

namespace Wino.Services.LocalAi;

/// <param name="SmartLabels">Wino Intelligence's smart labels the local model found, in the contract's order.</param>
/// <param name="IsPotentialJunk">The local-only junk label (spam, scam or phishing); Intelligence has no such label.</param>
public sealed record LocalMailLabelSet(IReadOnlyList<MailSmartLabel> SmartLabels, bool IsPotentialJunk)
{
    public static LocalMailLabelSet Empty { get; } = new(Array.Empty<MailSmartLabel>(), false);

    /// <summary>The smart labels as <c>ClassificationArtifact.Labels</c> and the mail list store them: lower case contract names.</summary>
    public IReadOnlyList<string> LabelNames
    {
        get
        {
            var names = new string[SmartLabels.Count];
            for (var i = 0; i < names.Length; i++)
                names[i] = SmartLabels[i].ToString().ToLowerInvariant();

            return names;
        }
    }
}

/// <summary>
/// Maps the local model's mail labels onto the smart labels Wino Intelligence produces. The local model never decides
/// important, action, priority or the briefing: those stay with Intelligence.
/// </summary>
public static class LocalMailLabels
{
    /// <summary>
    /// The model input for a message prepared as for Intelligence: the same sender ("Name &lt;address&gt;") and the same
    /// current-message body without links. The local model reads "From", "Subject" and the body without a "Body: " prefix;
    /// Wino.AI builds that text.
    /// </summary>
    public static MailLabelInput CreateInput(PreparedMailContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new MailLabelInput(content.From, content.Subject, content.Body);
    }

    public static LocalMailLabelSet Map(MailLabelResult? result)
    {
        if (result is null || result.Head == MailLabelHead.None)
            return LocalMailLabelSet.Empty;

        var labels = new List<MailSmartLabel>();
        var junk = false;
        foreach (var score in result.Scores)
        {
            if (!score.IsOn)
                continue;

            if (result.Head == MailLabelHead.Labels && score.Name == MailLabelNames.Junk)
            {
                junk = true;
                continue;
            }

            if ((result.Head == MailLabelHead.Labels ? FromLabel(score.Name) : FromCategory(score.Name)) is { } label && !labels.Contains(label))
                labels.Add(label);
        }

        labels.Sort();
        return labels.Count == 0 && !junk ? LocalMailLabelSet.Empty : new LocalMailLabelSet(labels, junk);
    }

    /// <summary>The bundled pack's labels carry Intelligence's names; important and action are never local.</summary>
    private static MailSmartLabel? FromLabel(string name) => name switch
    {
        MailLabelNames.Finance => MailSmartLabel.Finance,
        MailLabelNames.Newsletter => MailSmartLabel.Newsletter,
        MailLabelNames.Receipt => MailSmartLabel.Receipt,
        MailLabelNames.Security => MailSmartLabel.Security,
        MailLabelNames.Shipping => MailSmartLabel.Shipping,
        MailLabelNames.Social => MailSmartLabel.Social,
        MailLabelNames.Travel => MailSmartLabel.Travel,
        _ => null
    };

    /// <summary>
    /// pack-v9 and earlier: only the categories that mean the same as a smart label. Intelligence's newsletter covers
    /// bulk marketing, so promotion is a newsletter; its social covers personal contacts, so personal is social;
    /// transactional, notification and work have no single label.
    /// </summary>
    private static MailSmartLabel? FromCategory(string name) => name switch
    {
        "newsletter" or "promotion" => MailSmartLabel.Newsletter,
        "security" => MailSmartLabel.Security,
        "personal" => MailSmartLabel.Social,
        _ => null
    };
}
