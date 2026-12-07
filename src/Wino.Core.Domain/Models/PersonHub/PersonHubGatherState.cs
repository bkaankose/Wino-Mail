namespace Wino.Core.Domain.Models.PersonHub;

public sealed record PersonHubGatherState(bool IsGathering, int PendingCount, int ProcessedCount, int FailedCount, bool HasMoreToSearch)
{
    public static PersonHubGatherState Idle { get; } = new(false, 0, 0, 0, false);
}
