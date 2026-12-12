#nullable enable

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// The outcome of joining, asking to join, cancelling a request or accepting an invitation. On success
/// <see cref="State"/> is the state read again after the server confirmed; on failure it is the unchanged state.
/// </summary>
public sealed class OrganizationJoinResult
{
    public bool IsSuccess { get; init; }

    /// <summary>One of <see cref="JoinOrganizationStatuses"/> after a join; null otherwise.</summary>
    public string? Status { get; init; }

    public string? ErrorCode { get; init; }

    /// <summary>The API's own message, shown as is.</summary>
    public string? ErrorMessage { get; init; }

    public OrganizationState State { get; init; } = OrganizationState.None;

    public static OrganizationJoinResult Success(OrganizationState state, string? status = null)
        => new() { IsSuccess = true, State = state, Status = status };

    public static OrganizationJoinResult Failure(OrganizationState state, string? errorCode, string? errorMessage)
        => new() { State = state, ErrorCode = errorCode, ErrorMessage = errorMessage };
}
