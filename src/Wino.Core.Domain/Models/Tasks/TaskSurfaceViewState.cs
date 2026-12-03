using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Tasks;

/// <summary>The sort order and completion filter the user picked for one To Do list or smart view on this device.</summary>
public readonly record struct TaskSurfaceViewState(TaskSortKind Sort, TaskCompletionScope Scope);
