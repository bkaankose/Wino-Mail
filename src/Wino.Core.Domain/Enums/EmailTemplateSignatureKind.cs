namespace Wino.Core.Domain.Enums;

/// <summary>The signature that goes into a message with an email template.</summary>
public enum EmailTemplateSignatureKind
{
    /// <summary>The composing account's own choice for the message.</summary>
    AccountDefault,
    None,

    /// <summary>One saved signature. The account default stands in when it is deleted or belongs to another account.</summary>
    Specific
}
