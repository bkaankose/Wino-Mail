#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Wino.AI;
using Wino.Core.Domain.Interfaces;

namespace Wino.Services.LocalAi;

/// <summary>
/// Wino.AI's services in a container of their own. <see cref="WinoAiOptions"/> needs the app data folder, which each host
/// fills in only after registration, so the container is built on first use from <see cref="IApplicationConfiguration"/>.
/// The text analyzers run the all-language model bundled in the app (Models/Nlu, beside Magika), so Wino.AI gets no
/// HttpClient and never fetches the model manifest or downloads a model.
/// </summary>
public sealed class WinoAiServices : IDisposable
{
    public const string ModelsFolderName = "Models";

    private readonly ServiceProvider _provider;

    public WinoAiServices(IApplicationConfiguration configuration)
    {
        var options = new WinoAiOptions
        {
            ModelsFolder = Path.Combine(configuration.ApplicationDataFolderPath, ModelsFolderName),
            Logger = new SerilogAiLogger(),
            ModelFolderOverrides = ReadModelFolderOverrides()
        };

        _provider = new ServiceCollection().AddWinoAi(options).BuildServiceProvider();
    }

    public T Get<T>() where T : notnull => _provider.GetRequiredService<T>();

    public void Dispose() => _provider.Dispose();

    /// <summary>
    /// Debug builds read WINO_AI_MODEL_DIRS ("nlu-all=C:\models\pilot") to run a pilot model from a folder instead of
    /// the bundled one. Release builds use the bundled model only.
    /// </summary>
    private static Dictionary<string, string> ReadModelFolderOverrides()
    {
        var overrides = new Dictionary<string, string>(StringComparer.Ordinal);
#if DEBUG
        var value = Environment.GetEnvironmentVariable("WINO_AI_MODEL_DIRS");
        if (string.IsNullOrWhiteSpace(value))
            return overrides;

        foreach (var entry in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = entry.IndexOf('=');
            if (separator > 0 && separator < entry.Length - 1)
                overrides[entry[..separator].Trim()] = entry[(separator + 1)..].Trim();
        }
#endif
        return overrides;
    }
}
