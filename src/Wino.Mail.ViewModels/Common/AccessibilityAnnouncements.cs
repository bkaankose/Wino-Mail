using System;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accessibility;

namespace Wino.Mail.ViewModels.Common;

/// <summary>
/// The "Announce results" option: hands short results to the screen reader while it is in effect, and does nothing otherwise.
/// </summary>
public sealed class AccessibilityAnnouncements(IScreenReaderAnnouncer announcer, AccessibilityBehavior accessibility)
{
    public bool IsInEffect => accessibility.AnnounceResults;

    public void Announce(string? message)
    {
        if (string.IsNullOrWhiteSpace(message) || !accessibility.AnnounceResults)
            return;

        try
        {
            announcer.Announce(message);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "An accessibility announcement could not be raised.");
        }
    }

    /// <summary>The result of a mail action started from the keyboard; null for actions that have no result text.</summary>
    public static string? GetMailOperationResult(MailOperation operation, string? targetFolderName = null) => operation switch
    {
        MailOperation.SoftDelete or MailOperation.HardDelete => Translator.AccessibilityMode_AnnounceDeleted,
        MailOperation.Archive => Translator.AccessibilityMode_AnnounceArchived,
        MailOperation.UnArchive => Translator.AccessibilityMode_AnnounceUnarchived,
        MailOperation.Move or MailOperation.MoveToJunk when !string.IsNullOrWhiteSpace(targetFolderName)
            => string.Format(Translator.AccessibilityMode_AnnounceMovedTo, targetFolderName),
        MailOperation.Move or MailOperation.MoveToJunk => Translator.AccessibilityMode_AnnounceMoved,
        MailOperation.SetFlag => Translator.AccessibilityMode_AnnounceFlagged,
        MailOperation.ClearFlag => Translator.AccessibilityMode_AnnounceUnflagged,
        MailOperation.MarkAsRead => Translator.AccessibilityMode_AnnounceMarkedRead,
        MailOperation.MarkAsUnread => Translator.AccessibilityMode_AnnounceMarkedUnread,
        _ => null
    };
}
