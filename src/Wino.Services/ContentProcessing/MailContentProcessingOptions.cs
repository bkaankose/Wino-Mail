#nullable enable
using System;
namespace Wino.Services.ContentProcessing;

public sealed record MailContentProcessingOptions(int MaxInputCharacters = 1000000);
