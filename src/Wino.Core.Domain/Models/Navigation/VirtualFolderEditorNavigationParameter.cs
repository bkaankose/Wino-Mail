#nullable enable
using System;

namespace Wino.Core.Domain.Models.Navigation;

/// <summary>Opens the virtual folder editor. A null id creates a folder; <paramref name="ContextAccountId"/> is the account the user came from.</summary>
public sealed record VirtualFolderEditorNavigationParameter(Guid? VirtualFolderId, Guid? ContextAccountId);
