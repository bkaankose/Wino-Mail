namespace Wino.Core.Domain.Models.Contacts;

/// <summary>vCard text for one or more contacts, with the file name to suggest for it.</summary>
public sealed record ContactVCardFile(string FileName, string Content);
