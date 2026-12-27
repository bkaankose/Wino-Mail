namespace Wino.Core.Domain.Enums;

/// <summary>Why a mail file cannot be read.</summary>
public enum MailFileImportFileError
{
    /// <summary>The file is missing, damaged, or is no Outlook data file.</summary>
    Unreadable,

    /// <summary>Another app, normally Outlook, has the file locked.</summary>
    InUse
}
