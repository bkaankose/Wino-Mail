#nullable enable
using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Exceptions;

public class MailFileImportFileException(MailFileImportFileError error, Exception innerException)
    : Exception(innerException.Message, innerException)
{
    public MailFileImportFileError Error { get; } = error;
}
