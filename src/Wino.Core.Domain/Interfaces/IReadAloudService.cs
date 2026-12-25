#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Wino.Core.Domain.Interfaces;

/// <summary>Speaks text with the voice and speed the user chose in the operating system.</summary>
public interface IReadAloudService
{
    /// <summary>
    /// Speaks <paramref name="text"/> and completes when it was spoken to the end. Only one text is spoken at a time:
    /// a new call stops the one before it. A stopped call throws <see cref="OperationCanceledException"/>, whether
    /// <paramref name="cancellationToken"/> or a newer call stopped it; any other exception means speech failed.
    /// </summary>
    Task SpeakAsync(string text, CancellationToken cancellationToken);
}
