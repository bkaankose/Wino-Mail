#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Reader;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

public partial class ComposePageViewModel
{
    private const int ReplyAllRecipientLimit = 10;

    private readonly IMailProviderRegistry? _providerRegistry;

    /// <summary>
    /// Looks the draft over for the problems the user chose in Settings and asks what to do about them. True sends,
    /// false keeps the composer open. A fix or a description is applied and the draft is checked again.
    /// </summary>
    private async Task<bool> ConfirmDraftChecksAsync()
    {
        if (DraftChecks is not { } checks)
            return true;

        var analysis = await AnalyzeForSendAsync(checks);

        if (!PreferencesService.IsDraftCheckEnabled)
            return true;

        var imageDescriptions = PreferencesService.IsDraftImageDescriptionCheckEnabled;
        var readableText = PreferencesService.IsDraftReadableTextCheckEnabled;
        var maximumBytes = PreferencesService.IsDraftMessageSizeCheckEnabled ? GetAccountMessageLimit() : 0;
        var hasEngineChecks = imageDescriptions || readableText || maximumBytes > 0;
        var hasManyReplyRecipients = PreferencesService.IsDraftReplyAllCheckEnabled && IsReplyToManyRecipients();

        if (!hasEngineChecks && !hasManyReplyRecipients && !IsAttachmentMissing(analysis))
            return true;

        try
        {
            var attachmentPhrase = IsAttachmentMissing(analysis) ? await FindAttachmentPhraseAsync(checks) : null;

            while (true)
            {
                var issues = hasEngineChecks
                    ? new List<ComposeDraftIssue>(await checks.CheckAsync(imageDescriptions, readableText, maximumBytes))
                    : [];

                if (hasManyReplyRecipients)
                    issues.Insert(0, new ComposeDraftIssue(ComposeDraftCheckKind.ReplyAllRecipients, 0, false, string.Empty));

                if (IsAttachmentMissing(analysis))
                    issues.Insert(0, new ComposeDraftIssue(ComposeDraftCheckKind.MissingAttachment, 0, false, analysis));

                if (issues.Count == 0)
                    return true;

                var result = await _dialogService.ShowDraftCheckDialogAsync(issues.Select(issue => ToDialogItem(issue, maximumBytes, attachmentPhrase)).ToList());

                switch (result.Choice)
                {
                    case DraftCheckDialogChoice.SendAnyway:
                        return true;
                    case DraftCheckDialogChoice.IssueAction when result.IssueIndex >= 0 && result.IssueIndex < issues.Count:
                        var issue = issues[result.IssueIndex];

                        switch (result.Action)
                        {
                            case DraftCheckIssueAction.Show:
                                await checks.SelectAsync(issue);
                                return false;
                            case DraftCheckIssueAction.Fix:
                                if (await checks.FixAsync(issue))
                                    _dialogService.InfoBarMessage(Translator.DraftCheckDialog_Title, Translator.DraftCheck_TextFixed, InfoBarMessageType.Information);
                                break;
                            case DraftCheckIssueAction.Describe:
                                await checks.DescribeAsync(issue);
                                break;
                            case DraftCheckIssueAction.NotNeeded:
                                await checks.MarkDecorativeAsync(issue);
                                break;
                            case DraftCheckIssueAction.Attach:
                                await AttachFilesAsync();
                                break;
                        }

                        break;
                    default:
                        return false;
                }
            }
        }
        catch (Exception ex)
        {
            // A check that fails must not keep the user from sending.
            Log.Warning(ex, "The checks before sending failed; the message is sent without them.");
            return true;
        }
    }

    /// <summary>
    /// The draft does not record whether Reply or Reply all created it, so a reply with many recipients counts as one to
    /// all. Some servers and mail apps also set In-Reply-To on forwards; those are told apart by their subject.
    /// </summary>
    private bool IsReplyToManyRecipients()
        => !string.IsNullOrEmpty(CurrentMimeMessage?.InReplyTo)
            && !IsForwardSubject(Subject)
            && ToItems.Count + CCItems.Count + BCCItems.Count > ReplyAllRecipientLimit;

    private static bool IsForwardSubject(string? subject)
        => subject?.TrimStart() is { } text
            && (text.StartsWith("FW:", StringComparison.OrdinalIgnoreCase) || text.StartsWith("Fwd:", StringComparison.OrdinalIgnoreCase));

    private long GetAccountMessageLimit()
    {
        var account = CurrentMailDraftItem?.MailCopy?.AssignedAccount ?? ComposingAccount;

        return account is not null && _providerRegistry?.GetTraits(account.ProviderType).MaximumMessageBytes is long limit ? limit : 0;
    }

    private static DraftCheckIssueItem ToDialogItem(ComposeDraftIssue issue, long maximumBytes, string? attachmentPhrase) => issue.Kind switch
    {
        ComposeDraftCheckKind.ImageDescription => new DraftCheckIssueItem(
            Translator.DraftCheck_ImageTitle, Translator.DraftCheck_ImageDetail,
            CanShow: false, CanFix: false, CanDescribe: true, CanMarkNotNeeded: true),
        ComposeDraftCheckKind.ReadableText => new DraftCheckIssueItem(
            Translator.DraftCheck_ReadableTitle,
            string.Format(CultureInfo.CurrentCulture, Translator.DraftCheck_ReadableDetailFormat, issue.Measured.ToString("0.0", CultureInfo.CurrentCulture)),
            CanShow: true, CanFix: issue.CanFix, CanDescribe: false, CanMarkNotNeeded: false),
        ComposeDraftCheckKind.MissingAttachment => new DraftCheckIssueItem(
            Translator.DraftCheck_MissingAttachmentTitle,
            string.IsNullOrEmpty(attachmentPhrase)
                ? Translator.DraftCheck_MissingAttachmentDetail
                : string.Format(CultureInfo.CurrentCulture, Translator.DraftCheck_MissingAttachmentQuoteFormat, attachmentPhrase),
            CanShow: false, CanFix: false, CanDescribe: false, CanMarkNotNeeded: false, CanAttach: true),
        ComposeDraftCheckKind.ReplyAllRecipients => new DraftCheckIssueItem(
            Translator.DraftCheck_ReplyAllTitle, Translator.DraftCheck_ReplyAllDetail,
            CanShow: false, CanFix: false, CanDescribe: false, CanMarkNotNeeded: false),
        _ => new DraftCheckIssueItem(
            string.Format(CultureInfo.CurrentCulture, Translator.DraftCheck_SizeTitleFormat, FormatBytes(issue.Measured)),
            string.Format(CultureInfo.CurrentCulture, Translator.DraftCheck_SizeDetailFormat, FormatBytes(maximumBytes)),
            CanShow: false, CanFix: false, CanDescribe: false, CanMarkNotNeeded: false)
    };

    /// <summary>
    /// The words that mention the attachment ("see attached"), for the dialog to quote. The model only says the text
    /// mentions one, so the words are looked up in the user's own text; null when none of the known words is there.
    /// </summary>
    private static async Task<string?> FindAttachmentPhraseAsync(IComposeDraftChecks checks)
    {
        try
        {
            var text = await checks.GetOwnTextAsync();
            var match = AttachmentPhrase().Match(text);
            return match.Success ? match.Value.Trim() : null;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Reading the message text for the attachment check failed.");
            return null;
        }
    }

    [GeneratedRegex(@"(?:[\p{L}'’]+[ \t]+)?\b(?:attach\w*|enclos\w*|anbei|anhang\w*|angeh[äa]ngt\w*|beigef[üu]gt\w*|ekte(?:ki)?\b|ekli\b|ekledim|ekliyorum|iliştir\w*|влож\w*|прикреп\w*|приложен\w*|adjunt\w*|pièces?\s+jointes?|ci-joint\w*|allegat\w*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AttachmentPhrase();

    private static string FormatBytes(double bytes)
        => bytes >= 1024 * 1024
            ? $"{(bytes / (1024 * 1024)).ToString("0.0", CultureInfo.CurrentCulture)} MB"
            : $"{Math.Max(1, Math.Round(bytes / 1024)).ToString(CultureInfo.CurrentCulture)} KB";
}
