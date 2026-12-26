#nullable enable
using System;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.ViewModels.Data;

/// <summary>One choice of the signature picker on the email template page.</summary>
public sealed record EmailTemplateSignatureOption(string Name, EmailTemplateSignatureKind Kind, Guid? SignatureId);
