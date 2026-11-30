#nullable enable
using System;
namespace Wino.Services.ContentProcessing;

public sealed record SanitizedMailBody(string SecurityCleanText, string DequotedText);
