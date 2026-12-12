#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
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

    /// <summary>
    /// Adds the action smart label for mail the model says needs action (required or conditional), so filters and
    /// settings for "Action required" cover it; potential junk never gets it.
    /// </summary>
    public LocalMailLabelSet WithAction(MailAction? action)
    {
        if (IsPotentialJunk || action is not { NeedsAction: true } || SmartLabels.Contains(MailSmartLabel.Action))
            return this;

        var labels = new List<MailSmartLabel>(SmartLabels) { MailSmartLabel.Action };
        labels.Sort();
        return new LocalMailLabelSet(labels, IsPotentialJunk);
    }
}

/// <summary>
/// Maps the local model's mail labels onto the smart labels Wino Intelligence produces. The local model never decides
/// important, priority or the briefing: those stay with Intelligence. Action comes from the action heads, not the
/// labels (<see cref="LocalMailLabelSet.WithAction"/>).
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

    /// <summary>The bundled pack's labels carry Intelligence's names; important is never local.</summary>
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

/// <summary>
/// The local model's action and junk verdict for one mail, as <c>ClassificationArtifact.LocalAction</c> stores it:
/// "junk" for potential junk, otherwise "&lt;status&gt;" or "&lt;status&gt;:&lt;type&gt;" in lower case (for example
/// "required:pay", "conditional:verify", "optional:download"), and null when the model saw no action. The type is left
/// out when the model named none or was unsure of it.
/// </summary>
public readonly record struct LocalMailAction(bool IsPotentialJunk, MailActionStatus Status, MailActionType Type)
{
    public const string JunkCode = "junk";

    /// <summary>Below this type probability the chip says "Action required" instead of a guessed verb.</summary>
    public const float MinimumTypeConfidence = 0.5f;

    public bool NeedsAction => !IsPotentialJunk && Status is MailActionStatus.Required or MailActionStatus.Conditional;

    public static string? Format(MailAction? action, bool isPotentialJunk)
    {
        if (isPotentialJunk)
            return JunkCode;

        if (action is null || action.Status == MailActionStatus.None || !Enum.IsDefined(action.Status))
            return null;

        var status = StatusCode(action.Status);
        return action.Type == MailActionType.None || !Enum.IsDefined(action.Type) || action.TypeConfidence < MinimumTypeConfidence
            ? status
            : $"{status}:{action.Type.ToString().ToLowerInvariant()}";
    }

    public static LocalMailAction? Parse(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;

        if (string.Equals(code, JunkCode, StringComparison.Ordinal))
            return new LocalMailAction(true, MailActionStatus.None, MailActionType.None);

        var separator = code.IndexOf(':');
        var statusPart = separator < 0 ? code : code[..separator];
        var status = statusPart switch
        {
            "required" => MailActionStatus.Required,
            "conditional" => MailActionStatus.Conditional,
            "optional" => MailActionStatus.Optional,
            "completed" => MailActionStatus.Completed,
            "waiting" => MailActionStatus.WaitingOnOtherParty,
            _ => MailActionStatus.None,
        };

        if (status == MailActionStatus.None)
            return null;

        var type = MailActionType.None;
        if (separator >= 0 && Enum.TryParse<MailActionType>(code[(separator + 1)..], ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
            type = parsed;

        return new LocalMailAction(false, status, type);
    }

    private static string StatusCode(MailActionStatus status) => status switch
    {
        MailActionStatus.Required => "required",
        MailActionStatus.Conditional => "conditional",
        MailActionStatus.Optional => "optional",
        MailActionStatus.Completed => "completed",
        _ => "waiting",
    };
}
