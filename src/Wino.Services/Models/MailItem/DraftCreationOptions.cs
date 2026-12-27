using System;
using MimeKit;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Launch;

namespace Wino.Services.Models.MailItem;

public class DraftCreationOptions
{
    public DraftCreationReason Reason { get; set; }

    /// <summary>
    /// Optional plain-text content inserted at the editable start of a generated draft.
    /// </summary>
    public string InitialBodyText { get; set; }

    /// <summary>
    /// Used for forward/reply
    /// </summary>
    public ReferencedMessage ReferencedMessage { get; set; }

    /// <summary>
    /// The draft opens in the composer, so a reply to an OpenPGP encrypted message may quote its text: the draft is then
    /// stored encrypted. Leave it off for a draft that is sent without the composer.
    /// </summary>
    public bool OpensInComposer { get; set; }

    /// <summary>
    /// Used to create mails from Mailto links
    /// </summary>
    public MailToUri MailToUri { get; set; }

    /// <summary>
    /// The user did not start this draft in the app (an AI app did), so the app lists it and does not open the composer.
    /// </summary>
    public bool IsCreatedInBackground { get; set; }

    /// <summary>Completes the new message before the draft is stored for the first time.</summary>
    public Action<MimeMessage> CompleteMessage { get; set; }
}

public class ReferencedMessage
{
    public MailCopy MailCopy { get; set; }
    public MimeMessage MimeMessage { get; set; }
}
