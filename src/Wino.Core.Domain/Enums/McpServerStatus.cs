namespace Wino.Core.Domain.Enums;

public enum McpServerStatus
{
    Off,
    Running,

    /// <summary>The server is on but could not listen, for example because another program uses the port.</summary>
    Failed
}
