#nullable enable
using System;

namespace Wino.Core.Services.MailFileImport;

/// <summary>A folder for the imported mail could not be created in the account.</summary>
internal sealed class MailFileImportFolderException(string message, Exception? innerException) : Exception(message, innerException);
