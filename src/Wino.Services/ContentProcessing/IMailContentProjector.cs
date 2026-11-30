#nullable enable
using System;
using Wino.Mail.Contracts.Content;

namespace Wino.Services.ContentProcessing;

public interface IMailContentProjector
{
    MailContentProjectionResult Project(string html, MailContentProjectionProfile profile, int maxInputCharacters = 1000000);
}
