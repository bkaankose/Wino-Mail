#nullable enable
namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>A node or subnode: its data tree and the tree of its own subnodes (0 when it has none).</summary>
internal readonly record struct PstNode(uint Id, ulong DataBlockId, ulong SubnodeBlockId, uint ParentId);
