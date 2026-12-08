#nullable enable
namespace Wino.Services.ContentProcessing;

public sealed record PreparedMailContent(string From, string Subject, string Body, string ContentHash);
