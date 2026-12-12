#nullable enable
using System;
using Wino.Core.Domain;

namespace Wino.Mail.ViewModels;

/// <summary>One pending invitation on the join step of the work email sign-in.</summary>
public sealed class BusinessInviteItem
{
    public BusinessInviteItem(Guid id, string organizationName, string? invitedByEmail, Uri? logoUri, bool isFull)
    {
        Id = id;
        OrganizationName = organizationName;
        InvitedByText = string.IsNullOrWhiteSpace(invitedByEmail) ? string.Empty : string.Format(Translator.BusinessSignIn_InvitedBy, invitedByEmail.Trim());
        LogoUrl = logoUri?.AbsoluteUri ?? string.Empty;
        LogoName = string.Format(Translator.BusinessSignIn_LogoName, organizationName);
        IsFull = isFull;
    }

    public Guid Id { get; }

    public string OrganizationName { get; }

    public string InvitedByText { get; }

    public bool HasInvitedBy => InvitedByText.Length > 0;

    /// <summary>The anonymous logo address; empty without a logo.</summary>
    public string LogoUrl { get; }

    public bool HasLogo => LogoUrl.Length > 0;

    public string LogoName { get; }

    /// <summary>The organization reached its account limit: the B13 text shows instead of Join.</summary>
    public bool IsFull { get; }

    public bool CanJoin => !IsFull;

    public string FullText => Translator.BusinessSignIn_Full;
}
