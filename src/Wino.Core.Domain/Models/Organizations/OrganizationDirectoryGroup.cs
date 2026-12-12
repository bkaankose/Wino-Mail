#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>A Wino Business group with its members resolved against the company directory.</summary>
public sealed record OrganizationDirectoryGroup(Guid Id, string Name, string? Description, IReadOnlyList<OrganizationDirectoryEntryDto> Members);
