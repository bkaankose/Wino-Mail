using System;
using SQLite;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Entities.Mail;

public class EmailTemplate
{
    [PrimaryKey]
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    /// <summary>Fills an empty draft subject when the template is applied. Rows from before the column existed read null.</summary>
    public string Subject { get; set; } = string.Empty;

    public string HtmlContent { get; set; } = string.Empty;

    /// <summary>Comma separated recipients for a draft that has none. Rows from before the column existed read null.</summary>
    public string To { get; set; } = string.Empty;

    public EmailTemplateSignatureKind SignatureKind { get; set; }

    /// <summary>The signature of <see cref="EmailTemplateSignatureKind.Specific"/>; it may be deleted by now.</summary>
    public Guid? SignatureId { get; set; }
}
