#nullable enable
using Wino.Mail.Contracts.Content;

namespace Wino.Services.ContentProcessing;

public interface IMailContentProjector
{
    /// <summary>Throws <see cref="System.ArgumentOutOfRangeException"/> when the HTML is too large to project.</summary>
    MailContentProjectionResult Project(string html, MailContentProjectionProfile profile);
}
