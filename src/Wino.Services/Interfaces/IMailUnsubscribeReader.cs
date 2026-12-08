using MimeKit;
using Wino.Core.Domain.Models.Reader;

namespace Wino.Services.Interfaces;

public interface IMailUnsubscribeReader
{
    /// <summary>
    /// Null when the message offers no usable method.
    /// </summary>
    UnsubscribeInfo Read(MimeMessage message);
}
