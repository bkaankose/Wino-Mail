namespace Wino.Core.Domain.Models.AdvancedSearch;

/// <summary>What the search index does now, for the Storage page.</summary>
public enum SearchIndexState
{
    Idle,

    /// <summary>Downloaded mail waits to be written to the index, or is being written.</summary>
    Indexing,

    /// <summary>The index is written again from the downloaded mail on the device, on request or after damage.</summary>
    Rebuilding
}
