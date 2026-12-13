using System;
using System.Collections.Generic;
using Wino.AI;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.Core.IntelligenceTileBar;
using Wino.Core.Domain.Enums;
using Wino.Mail.Contracts.Intelligence;
using Wino.Services.LocalAi;

namespace Wino.Mail.ViewModels.Data;

/// <summary>
/// Builds the indicator tiles shown on a mail row.
/// Only priority and smart labels remain: deadlines, needs-reply and the briefing-fact
/// category all came from inferences the decision model cannot make. On rows only the device labelled, the local
/// model's verdict adds three things: a one-time code shows as a Copy code chip in place of the action, the action label
/// reads as the action's verb, and potential junk replaces every other chip.
/// </summary>
public static class MailIntelligenceTileFactory
{
    public static readonly string PriorityGlyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.Warning);

    /// <summary>Glyph used for a smart label that has no recognizable icon of its own.</summary>
    public static readonly string FallbackSmartLabelGlyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.Flag);

    public static readonly string PotentialJunkGlyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.ShieldError);

    public static readonly string CopyCodeGlyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.Copy);

    public static IReadOnlyList<WinoIntelligenceTile> Create(MailIntelligenceMetadata metadata)
        => Create(metadata, excludedIndicatorIds: null);

    public static IReadOnlyList<WinoIntelligenceTile> Create(
        MailIntelligenceMetadata metadata,
        IReadOnlySet<string> excludedIndicatorIds)
    {
        if (metadata is null)
        {
            return [];
        }

        var localAction = LocalMailAction.Parse(metadata.LocalAction);
        if (localAction is { IsPotentialJunk: true })
        {
            // Junk shows nothing else, so a scam never carries a reassuring category or a call to act.
            if (IsExcluded(IntelligenceIndicatorId.PotentialJunk, excludedIndicatorIds))
                return [];

            var junk = Translator.IntelligenceTile_LabelPotentialJunk;
            return new WinoIntelligenceTile[] { new(WinoIntelligenceTileKind.SmartLabel, PotentialJunkGlyph, junk, junk, isWarning: true) };
        }

        var tiles = new List<WinoIntelligenceTile>();
        var showsCode = localAction is { HasCode: true } && !IsExcluded(IntelligenceIndicatorId.ForSmartLabel(MailSmartLabel.Action).Value, excludedIndicatorIds);

        if (metadata.IsHighPriority && !IsExcluded(IntelligenceIndicatorId.Priority, excludedIndicatorIds))
        {
            var isUrgent = string.Equals(metadata.Priority, "urgent", StringComparison.OrdinalIgnoreCase);
            var priority = isUrgent
                ? Translator.IntelligenceTile_PriorityUrgent
                : Translator.IntelligenceTile_PriorityHigh;
            tiles.Add(new(WinoIntelligenceTileKind.Priority, PriorityGlyph, priority, priority, isWarning: true));
        }

        foreach (var name in metadata.Labels)
        {
            if (!Enum.TryParse<MailSmartLabel>(name, ignoreCase: true, out var label) || !Enum.IsDefined(label))
            {
                continue;
            }

            if (IsExcluded(IntelligenceIndicatorId.ForSmartLabel(label).Value, excludedIndicatorIds))
            {
                continue;
            }

            if (label == MailSmartLabel.Action && showsCode && localAction is { } codeAction)
            {
                tiles.Add(CreateCopyCodeTile(codeAction));
                showsCode = false;
                continue;
            }

            if (label == MailSmartLabel.Action && localAction is { NeedsAction: true } action)
            {
                tiles.Add(CreateActionTile(action));
                continue;
            }

            var text = GetSmartLabelText(label);
            tiles.Add(new(
                WinoIntelligenceTileKind.SmartLabel,
                GetSmartLabelGlyph(label),
                text,
                text,
                isWarning: label == MailSmartLabel.Important));
        }

        // A mail with a code and no action label still offers the code, first among its labels.
        if (showsCode && localAction is { } codeOnly)
            tiles.Insert(tiles.Count > 0 && tiles[0].Kind == WinoIntelligenceTileKind.Priority ? 1 : 0, CreateCopyCodeTile(codeOnly));

        return tiles;
    }

    // List tiles cannot be clicked; the reader header's Copy code button copies the code.
    private static WinoIntelligenceTile CreateCopyCodeTile(LocalMailAction action)
    {
        var text = Translator.Intelligence_ActionCopyCode;
        return new(WinoIntelligenceTileKind.SmartLabel, CopyCodeGlyph, text, text, isWarning: action.Status == MailActionStatus.Required);
    }

    private static WinoIntelligenceTile CreateActionTile(LocalMailAction action)
    {
        var verb = GetActionVerb(action.Type);
        return new(
            WinoIntelligenceTileKind.SmartLabel,
            GetSmartLabelGlyph(MailSmartLabel.Action),
            verb ?? Translator.IntelligenceTile_LabelActionRequired,
            verb is null ? Translator.IntelligenceTile_LabelActionRequired : string.Format(Translator.IntelligenceTile_ActionRequiredFormat, verb),
            isWarning: action.Status == MailActionStatus.Required);
    }

    /// <summary>
    /// The chip text for an action type, a short verb; null for <see cref="MailActionType.None"/> and for Pay, Update
    /// details and Approve, which misled on real mail and read as "Action required".
    /// </summary>
    public static string GetActionVerb(MailActionType type) => type switch
    {
        MailActionType.Reply => Translator.IntelligenceTile_ActionReply,
        MailActionType.Submit => Translator.IntelligenceTile_ActionSubmit,
        MailActionType.Sign => Translator.IntelligenceTile_ActionSign,
        MailActionType.Verify => Translator.IntelligenceTile_ActionVerify,
        MailActionType.Confirm => Translator.IntelligenceTile_ActionConfirm,
        MailActionType.Upload => Translator.IntelligenceTile_ActionUpload,
        MailActionType.Download => Translator.IntelligenceTile_ActionDownload,
        MailActionType.ProvideInformation => Translator.IntelligenceTile_ActionProvideInformation,
        MailActionType.SelectOption => Translator.IntelligenceTile_ActionSelectOption,
        MailActionType.Schedule => Translator.IntelligenceTile_ActionSchedule,
        MailActionType.Attend => Translator.IntelligenceTile_ActionAttend,
        MailActionType.Collect => Translator.IntelligenceTile_ActionCollect,
        MailActionType.Renew => Translator.IntelligenceTile_ActionRenew,
        MailActionType.ResolveIssue => Translator.IntelligenceTile_ActionResolveIssue,
        MailActionType.ReviewDocument => Translator.IntelligenceTile_ActionReviewDocument,
        MailActionType.ContactSupport => Translator.IntelligenceTile_ActionContactSupport,
        MailActionType.Cancel => Translator.IntelligenceTile_ActionCancel,
        MailActionType.ReturnItem => Translator.IntelligenceTile_ActionReturnItem,
        _ => null
    };

    private static bool IsExcluded(string indicatorId, IReadOnlySet<string> excludedIndicatorIds)
        => !IntelligenceVisibilityPolicy.IsVisible(
            excludedIndicatorIds,
            new IntelligenceIndicatorId(indicatorId));

    // WinoIcons glyphs, one per label so a tile is recognizable before its text is read.
    public static string GetSmartLabelGlyph(MailSmartLabel label) => label switch
    {
        MailSmartLabel.Important => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Star),
        MailSmartLabel.Action => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Flash),
        MailSmartLabel.Finance => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Payment),
        MailSmartLabel.Travel => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Airplane),
        MailSmartLabel.Social => WinoIconGlyphs.GetGlyph(WinoIconGlyph.People),
        MailSmartLabel.Newsletter => WinoIconGlyphs.GetGlyph(WinoIconGlyph.News),
        MailSmartLabel.Receipt => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Cart),
        MailSmartLabel.Security => WinoIconGlyphs.GetGlyph(WinoIconGlyph.LockClosed),
        MailSmartLabel.Shipping => WinoIconGlyphs.GetGlyph(WinoIconGlyph.Package),
        _ => FallbackSmartLabelGlyph
    };

    public static string GetSmartLabelText(MailSmartLabel label) => label switch
    {
        MailSmartLabel.Important => Translator.IntelligenceTile_LabelImportant,
        MailSmartLabel.Action => Translator.IntelligenceTile_LabelActionRequired,
        MailSmartLabel.Finance => Translator.IntelligenceTile_LabelFinance,
        MailSmartLabel.Travel => Translator.IntelligenceTile_LabelTravel,
        MailSmartLabel.Social => Translator.IntelligenceTile_LabelSocial,
        MailSmartLabel.Newsletter => Translator.IntelligenceTile_LabelNewsletter,
        MailSmartLabel.Receipt => Translator.IntelligenceTile_LabelReceipt,
        MailSmartLabel.Security => Translator.IntelligenceTile_LabelSecurity,
        MailSmartLabel.Shipping => Translator.IntelligenceTile_LabelShipping,
        _ => label.ToString()
    };

    /// <summary>Localized label text for a label name as stored locally, lowercase.</summary>
    public static string GetSmartLabelText(string label)
        => Enum.TryParse<MailSmartLabel>(label, ignoreCase: true, out var parsed)
            ? GetSmartLabelText(parsed)
            : label;

    public static string GetPriorityText(string priority) => priority.ToLowerInvariant() switch
    {
        "low" => Translator.IntelligenceTile_PriorityLow,
        "high" => Translator.IntelligenceTile_PriorityHigh,
        "urgent" => Translator.IntelligenceTile_PriorityUrgent,
        _ => Translator.IntelligenceTile_PriorityNormal
    };
}
