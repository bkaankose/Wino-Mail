using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wino.Core.Apple.Bindings.DeviceAi;

/// <summary>The values <c>wino_dai_state</c> returns.</summary>
public enum DeviceAiState
{
    Available = 0,
    DeviceNotEligible = 1,
    AppleIntelligenceNotEnabled = 2,
    ModelNotReady = 3,
    SystemTooOld = 4,
    Other = 5
}

/// <param name="Status">completed, canceled, unavailable, blocked, unsupportedLanguage, tooLong or failed.</param>
public sealed record DeviceAiReply(string Status, string Text, string? Error = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DeviceAiReply))]
internal sealed partial class DeviceAiJsonContext : JsonSerializerContext;

/// <summary>The text model of Apple Intelligence (FoundationModels). Safe to call on every system Wino supports.</summary>
public static class DeviceAiClient
{
    public static DeviceAiState GetState()
        => DeviceAiNative.State() is var state and >= 0 and <= (int)DeviceAiState.Other ? (DeviceAiState)state : DeviceAiState.Other;

    /// <summary>The BCP 47 code of the language the text is written in, or null when it is not clear.</summary>
    public static unsafe string? DetectLanguage(string text)
    {
        const int capacity = 32;
        var buffer = stackalloc byte[capacity];
        return DeviceAiNative.Language(text, buffer, capacity) ? Marshal.PtrToStringUTF8((nint)buffer) : null;
    }

    public static async Task<DeviceAiReply> GenerateAsync(string instructions, string prompt, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Only has to differ from the requests that run at the same time.
        var id = (ulong)Random.Shared.NextInt64();
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = GCHandle.Alloc(reply);
        try
        {
            DeviceAiNative.Generate(id, instructions, prompt, DeviceAiNative.ReplyCallback, GCHandle.ToIntPtr(handle));
        }
        catch
        {
            handle.Free();
            throw;
        }

        // The native side always answers, also after a cancel, so the handle is freed exactly once.
        await using var registration = cancellationToken.Register(static state => DeviceAiNative.Cancel((ulong)state!), id);
        var json = await reply.Task.ConfigureAwait(false);
        return JsonSerializer.Deserialize(json, DeviceAiJsonContext.Default.DeviceAiReply)
            ?? new DeviceAiReply("failed", string.Empty, "empty reply");
    }
}
