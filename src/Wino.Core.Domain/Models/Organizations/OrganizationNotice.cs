#nullable enable
using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// A one-time organization notice the shell shows (announcement, overdue invoice, offboarding, welcome, policy change,
/// report verdict, join offer). Its action opens <see cref="Target"/>, or Settings > Business when that is null.
/// </summary>
public sealed record OrganizationNotice(
    InfoBarMessageType Type,
    string Title,
    string Message,
    string ActionText,
    Uri? Target)
{
    public bool OpensBusinessPage => Target is null;
}
