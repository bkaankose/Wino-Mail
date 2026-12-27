#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using Wino.AI;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Mcp;
using Wino.Services.Extensions;
using Wino.Services.Interfaces;
using Wino.Tuval.Dom;
using Wino.Tuval.Html;
using Wino.Tuval.Primitives;

namespace Wino.Core.Services.Mcp;

/// <param name="Name">The check's name for the AI app.</param>
/// <param name="Detail">What is wrong and what to do, for the AI app.</param>
internal sealed record McpDraftIssue(string Name, string Detail, McpApprovalWarning Warning);

/// <summary>
/// The user's "Check before sending" settings for mail that does not go through the composer. The AI app hears of a
/// problem first; if it sends the same mail again, the user sees it in the approval window.
/// </summary>
public sealed partial class McpDraftChecks(IPreferencesService preferences, IMailProviderRegistry providers, ILocalAiService localAi)
{
    private const int ReplyAllRecipientLimit = 10;

    internal async Task<List<McpDraftIssue>> FindAsync(string html, int attachmentCount, bool isReply, int recipientCount, CancellationToken ct)
    {
        var issues = new List<McpDraftIssue>();
        if (preferences.IsDraftCheckEnabled && attachmentCount == 0)
        {
            var text = MailHtmlText.ToReadableText(html);
            var phrase = AttachmentPhrase().Match(text) is { Success: true } match ? match.Value : null;

            // The local model needs Pro. Without it the known words decide, so the check also works on Plus.
            var isMentioned = localAi.IsAvailable
                ? (await localAi.AnalyzeAsync(text, AnalyzerProfile.Compose, ct).ConfigureAwait(false)).Signals.Contains(TextSignal.AttachmentMention)
                : phrase is not null;
            if (isMentioned)
            {
                issues.Add(new McpDraftIssue("missing_attachment",
                    phrase is null ? "The mail speaks of an attachment, but no file is attached." : $"The mail says '{phrase}', but no file is attached.",
                    new McpApprovalWarning(Translator.DraftCheck_MissingAttachmentTitle, Translator.DraftCheck_MissingAttachmentDetail, CanAttach: true)));
            }
        }

        if (preferences.IsDraftImageDescriptionCheckEnabled && HasPictureWithoutDescription(html))
        {
            issues.Add(new McpDraftIssue("image_description", "A picture has no description (alt text) for people who use a screen reader.",
                new McpApprovalWarning(Translator.DraftCheck_ImageTitle, Translator.DraftCheck_ImageDetail, CanAttach: false)));
        }

        if (preferences.IsDraftReadableTextCheckEnabled && McpHtmlStyle.LowestContrast(html) is { } contrast)
        {
            issues.Add(new McpDraftIssue("hard_to_read_text", string.Create(CultureInfo.InvariantCulture, $"Some text is hard to read: its contrast is {contrast:0.0}:1 and must be at least 4.5:1. Change the text color or the background."),
                new McpApprovalWarning(Translator.DraftCheck_ReadableTitle, string.Format(CultureInfo.CurrentCulture, Translator.DraftCheck_ReadableDetailFormat, contrast.ToString("0.0", CultureInfo.CurrentCulture)), CanAttach: false)));
        }

        if (preferences.IsDraftReplyAllCheckEnabled && isReply && recipientCount > ReplyAllRecipientLimit)
        {
            issues.Add(new McpDraftIssue("reply_all", $"This reply goes to {recipientCount} people. Ask the user if all of them must get it.",
                new McpApprovalWarning(Translator.DraftCheck_ReplyAllTitle, Translator.DraftCheck_ReplyAllDetail, CanAttach: false)));
        }

        return issues;
    }

    /// <summary>Why the server would refuse the message for its size, or null.</summary>
    internal string? SizeProblem(MailAccount account, MimeMessage message)
    {
        if (providers.GetTraits(account.ProviderType).MaximumMessageBytes is not { } limit || limit <= 0)
            return null;

        using var measure = new MimeKit.IO.MeasuringStream();
        message.WriteTo(measure);
        return measure.Length <= limit
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"The mail is {measure.Length / 1048576.0:0.#} MB, but this account sends at most {limit / 1048576} MB. Ask the user for smaller files.");
    }

    private static bool HasPictureWithoutDescription(string html)
    {
        foreach (var element in TreeOrder.Descendants(HtmlParser.ParseDocument(html)))
        {
            if (element.IsHtml(KnownAtoms.Img) && !element.HasAttribute(KnownAtoms.Alt))
                return true;
        }

        return false;
    }

    [GeneratedRegex(@"(?:[\p{L}'’]+[ \t]+)?\b(?:attach\w*|enclos\w*|anbei|anhang\w*|angeh[äa]ngt\w*|beigef[üu]gt\w*|ekte(?:ki)?\b|ekli\b|ekledim|ekliyorum|iliştir\w*|влож\w*|прикреп\w*|приложен\w*|adjunt\w*|pièces?\s+jointes?|ci-joint\w*|allegat\w*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AttachmentPhrase();
}
