#nullable enable
using System;
using System.IO;

namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>The file, or the part that was read, does not follow the PST format (MS-PST).</summary>
internal sealed class PstFormatException(string message, Exception? innerException = null) : IOException(message, innerException);
