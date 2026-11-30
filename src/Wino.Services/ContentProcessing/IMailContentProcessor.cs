#nullable enable
using System;
using System.Collections.Generic;
using Wino.Mail.Contracts.Content;

namespace Wino.Services.ContentProcessing;

public interface IMailContentProcessor
{
    PreparedMailContent Prepare(IReadOnlyList<MailAddress> from, string subject, MailBodyContent body, MailContentProfile profile);
}
