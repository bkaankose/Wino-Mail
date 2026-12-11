#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Serilog.Events;

namespace Wino.Services.LocalAi;

/// <summary>Writes Wino.AI's transition lines to the Client log through Serilog, keeping their message templates.</summary>
internal sealed class SerilogAiLogger : ILogger
{
    private const string OriginalFormatKey = "{OriginalFormat}";

    private Serilog.ILogger? _root;
    private Serilog.ILogger? _contextLogger;

    // Follows Serilog.Log.Logger instead of capturing it once: a head can build Wino.AI's services before WinoLogger
    // configures Serilog (macOS does), and a logger taken then would stay the silent default for the whole run.
    private Serilog.ILogger Logger
    {
        get
        {
            var root = Serilog.Log.Logger;
            if (!ReferenceEquals(root, _root) || _contextLogger is null)
            {
                _contextLogger = root.ForContext(Serilog.Core.Constants.SourceContextPropertyName, "Wino.AI");
                _root = root;
            }

            return _contextLogger;
        }
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && Logger.IsEnabled(ToSerilog(logLevel));

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
            return;

        var level = ToSerilog(logLevel);
        if (state is IReadOnlyList<KeyValuePair<string, object?>> values)
        {
            string? template = null;
            var arguments = new List<object?>(values.Count);
            foreach (var pair in values)
            {
                if (pair.Key == OriginalFormatKey)
                    template = pair.Value as string;
                else
                    arguments.Add(pair.Value);
            }

            if (template is not null)
            {
                Logger.Write(level, exception, template, arguments.ToArray());
                return;
            }
        }

        Logger.Write(level, exception, "{Message}", formatter(state, exception));
    }

    private static LogEventLevel ToSerilog(LogLevel level) => level switch
    {
        LogLevel.Trace => LogEventLevel.Verbose,
        LogLevel.Debug => LogEventLevel.Debug,
        LogLevel.Information => LogEventLevel.Information,
        LogLevel.Warning => LogEventLevel.Warning,
        LogLevel.Error => LogEventLevel.Error,
        _ => LogEventLevel.Fatal
    };
}
