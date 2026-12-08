using Wino.Core.Domain.Models.Folders;

namespace Wino.Mail.ViewModels.Data;

/// <summary>A virtual folder with the folders it searched when the menu was built.</summary>
public sealed record ResolvedVirtualFolder(VirtualFolderDefinition Definition, VirtualFolderResolution Resolution);
