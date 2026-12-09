using System;

namespace Wino.Core.Domain.Exceptions;

/// <summary>The server reported a message larger than the download accepts, so its body was not fetched.</summary>
public sealed class MimeMessageTooLargeException(long size, long maximumBytes)
    : Exception($"The message is {size} bytes, more than the {maximumBytes} bytes accepted.")
{
    public long Size { get; } = size;

    public long MaximumBytes { get; } = maximumBytes;
}
