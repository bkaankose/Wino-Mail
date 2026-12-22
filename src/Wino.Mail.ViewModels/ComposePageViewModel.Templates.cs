using System.Linq;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.ViewModels;

/// <summary>Inserts an email template: To, subject, body and signature.</summary>
public partial class ComposePageViewModel
{
    private bool _isTemplateSignature;

    /// <summary>Set by a head while its composer can take a template.</summary>
    public IComposeTemplateEditor? TemplateEditor { get; set; }

    private bool IsReply
        => CurrentMimeMessage is { } mime && (!string.IsNullOrEmpty(mime.InReplyTo) || mime.References.Count > 0);

    /// <summary>Reloads <see cref="AvailableEmailTemplates"/>, for example before showing the picker.</summary>
    public Task RefreshEmailTemplatesAsync() => LoadEmailTemplatesAsync();

    /// <summary>
    /// Replaces the user's own text with the template. To and the subject are filled only while the draft has none, so
    /// a reply, a forward and what the user typed keep theirs.
    /// </summary>
    public async Task ApplyTemplateAsync(EmailTemplate? template)
    {
        if (template is null || TemplateEditor is not { } editor) return;

        await ApplyTemplateRecipientsAsync(template, editor);

        AccountSignature? signature = null;
        await ExecuteUIThread(() =>
        {
            ApplyTemplateSubject(template);
            signature = GetTemplateSignature(template);
        });

        await editor.ApplyTemplateAsync(template.HtmlContent ?? string.Empty, signature?.HtmlBody);

        await ExecuteUIThread(() =>
        {
            _insertedSignatureHtml = signature?.HtmlBody;
            _isTemplateSignature = template.SignatureKind != EmailTemplateSignatureKind.AccountDefault;
            SelectedSignature = signature;
        });
    }

    private async Task ApplyTemplateRecipientsAsync(EmailTemplate template, IComposeTemplateEditor editor)
    {
        if (string.IsNullOrWhiteSpace(template.To) || !CanTakeTemplateRecipients()) return;

        // A forward names no message in its headers; only its quote tells it from a new message.
        if (await editor.HasQuotedOriginalAsync()) return;

        var recipients = await ResolveTypedRecipientsAsync(ComposeRecipientRules.ParseList(template.To), []).ConfigureAwait(false);

        await ExecuteUIThread(() =>
        {
            if (!CanTakeTemplateRecipients()) return;

            foreach (var recipient in recipients)
                TryAddRecipient(ToItems, recipient);
        });
    }

    private bool CanTakeTemplateRecipients()
        => !IsReply && ToItems.Count == 0 && CCItems.Count == 0 && BCCItems.Count == 0;

    private void ApplyTemplateSubject(EmailTemplate template)
    {
        if (string.IsNullOrWhiteSpace(template.Subject) || !string.IsNullOrWhiteSpace(Subject)) return;

        Subject = template.Subject;
    }

    private AccountSignature? GetTemplateSignature(EmailTemplate template)
    {
        if (template.SignatureKind == EmailTemplateSignatureKind.None) return null;

        if (template.SignatureKind == EmailTemplateSignatureKind.Specific
            && AvailableSignatures.FirstOrDefault(signature => signature.Id == template.SignatureId) is { } specific)
        {
            return specific;
        }

        // The signature the user chose for this message stays; the one of a template inserted before does not.
        return _isTemplateSignature
            ? AvailableSignatures.FirstOrDefault(signature => signature.Id == _defaultSignatureId)
            : SelectedSignature;
    }
}
