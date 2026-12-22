using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Helpers;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Inserts an email template: To, subject, body and signature, with the placeholders filled in. While one of them could
/// not be, <see cref="UnresolvedPlaceholders"/> names it.
/// </summary>
public partial class ComposePageViewModel
{
    private static readonly TimeSpan PlaceholderScanDelay = TimeSpan.FromMilliseconds(400);

    private bool _isTemplateSignature;
    private IComposeTemplateEditor? _templateEditor;
    private CancellationTokenSource? _placeholderScan;

    /// <summary>Set by a head while its composer can take a template.</summary>
    public IComposeTemplateEditor? TemplateEditor
    {
        get => _templateEditor;
        set
        {
            if (ReferenceEquals(_templateEditor, value)) return;

            if (_templateEditor is { } previous) previous.ContentChanged -= TemplateEditor_ContentChanged;
            _templateEditor = value;
            if (value is not null) value.ContentChanged += TemplateEditor_ContentChanged;

            ResetPlaceholders();
        }
    }

    /// <summary>The placeholders of the inserted template that are still in the message; empty when there are none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnresolvedPlaceholders))]
    public partial string UnresolvedPlaceholders { get; set; } = string.Empty;

    public bool HasUnresolvedPlaceholders => !string.IsNullOrEmpty(UnresolvedPlaceholders);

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

        var values = await GetPlaceholderValuesAsync();
        AccountSignature? signature = null;
        await ExecuteUIThread(() =>
        {
            if (!string.IsNullOrWhiteSpace(template.Subject) && string.IsNullOrWhiteSpace(Subject))
                Subject = TemplatePlaceholders.ResolveSubject(template.Subject, values);

            values = values with { Subject = Subject };
            signature = GetTemplateSignature(template);
        });

        await editor.ApplyTemplateAsync(template.HtmlContent ?? string.Empty, signature?.HtmlBody,
            placeholder => TemplatePlaceholders.Resolve(placeholder, values, false));

        await ExecuteUIThread(() =>
        {
            _insertedSignatureHtml = signature?.HtmlBody;
            _isTemplateSignature = template.SignatureKind != EmailTemplateSignatureKind.AccountDefault;
            SelectedSignature = signature;
        });

        await FindUnresolvedPlaceholdersAsync();
    }

    /// <summary>Fills in the placeholders again, for example after a recipient was added.</summary>
    [RelayCommand]
    private async Task RetryPlaceholdersAsync()
    {
        if (TemplateEditor is not { } editor) return;

        var values = await GetPlaceholderValuesAsync();
        await ExecuteUIThread(() =>
        {
            Subject = TemplatePlaceholders.ResolveSubject(Subject, values);
            values = values with { Subject = Subject };
        });

        await editor.ResolvePlaceholdersAsync(placeholder => TemplatePlaceholders.Resolve(placeholder, values, false));
        await FindUnresolvedPlaceholdersAsync();
    }

    private async Task<TemplatePlaceholderValues> GetPlaceholderValuesAsync()
    {
        var account = ComposingAccount;
        var alias = SelectedAlias;
        var address = alias?.AliasAddress ?? account?.Address;
        var name = account?.Name;

        if (account is not null && !string.IsNullOrWhiteSpace(address))
        {
            var mailboxes = await _folderService.GetSharedMailboxesAsync(account.Id).ConfigureAwait(false);
            var shared = mailboxes.FirstOrDefault(mailbox => string.Equals(mailbox.Address, address.Trim(), StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(shared?.DisplayName)) name = shared.DisplayName;
        }

        string[] recipients = [];
        await ExecuteUIThread(() => recipients = ToItems.Select(item => string.IsNullOrWhiteSpace(item.Name) ? item.Address : item.Name).ToArray());

        return new TemplatePlaceholderValues
        {
            AccountName = name,
            AccountAddress = address,
            SenderName = string.IsNullOrWhiteSpace(alias?.AliasSenderName) ? account?.SenderName : alias.AliasSenderName,
            Recipients = recipients,
            Now = DateTime.Now,
            Culture = CultureInfo.CurrentCulture
        };
    }

    private async Task FindUnresolvedPlaceholdersAsync()
    {
        if (TemplateEditor is not { } editor) return;

        var found = await editor.GetPlaceholdersAsync();
        await ExecuteUIThread(() =>
        {
            if (!ReferenceEquals(editor, TemplateEditor)) return;

            UnresolvedPlaceholders = string.Join(", ", TemplatePlaceholders.FindInSubject(Subject)
                .Concat(found.Select(placeholder => placeholder.Text))
                .Select(TemplatePlaceholders.Shorten)
                .Distinct(StringComparer.Ordinal));
        });
    }

    partial void OnSubjectChanged(string value) => QueuePlaceholderScan();

    private void TemplateEditor_ContentChanged(object? sender, EventArgs e) => QueuePlaceholderScan();

    // Only the text of a template is looked at: braces the user types in a message mean nothing.
    private async void QueuePlaceholderScan()
    {
        if (!HasUnresolvedPlaceholders) return;

        _placeholderScan?.Cancel();
        var scan = _placeholderScan = new CancellationTokenSource();

        try
        {
            await Task.Delay(PlaceholderScanDelay, scan.Token);
            await FindUnresolvedPlaceholdersAsync();
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "The placeholders of the template could not be read.");
        }
        finally
        {
            scan.Dispose();
            if (ReferenceEquals(_placeholderScan, scan)) _placeholderScan = null;
        }
    }

    private void ResetPlaceholders()
    {
        _placeholderScan?.Cancel();
        _placeholderScan = null;
        UnresolvedPlaceholders = string.Empty;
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
