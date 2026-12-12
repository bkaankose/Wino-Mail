#nullable enable
using System;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// The answer to a work email sign-in code request (<c>POST api/v1/auth/business/code</c>). The API answers the same for
/// every address, so success says nothing about whether the address belongs to anyone.
/// </summary>
public sealed class BusinessSignInCodeResult
{
    public bool IsSuccess { get; init; }

    public int ExpiresInSeconds { get; init; }

    public int ResendAfterSeconds { get; init; }

    public string? ErrorCode { get; init; }

    public string? ErrorMessage { get; init; }

    /// <summary>The API's <c>Retry-After</c> on a 429.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>Until when the address can't sign in after three wrong codes.</summary>
    public DateTimeOffset? BlockedUntilUtc { get; init; }

    public static BusinessSignInCodeResult Success(int expiresInSeconds, int resendAfterSeconds)
        => new() { IsSuccess = true, ExpiresInSeconds = expiresInSeconds, ResendAfterSeconds = resendAfterSeconds };

    public static BusinessSignInCodeResult Failure(string? errorCode, string? errorMessage = null, TimeSpan? retryAfter = null, DateTimeOffset? blockedUntilUtc = null)
        => new() { ErrorCode = errorCode, ErrorMessage = errorMessage, RetryAfter = retryAfter, BlockedUntilUtc = blockedUntilUtc };
}
