using Avalonia.Logging;

using Microsoft.Extensions.Logging;

using AvaloniaLevel = Avalonia.Logging.LogEventLevel;
using Nexaflow.Session.Services.Logging;

namespace Nexaflow.Shell.Services;

/// <summary>
/// Avalonia's binding errors, handed to the app's logs under <c>--uiTest</c> in the category the session writes to
/// <c>binding-errors.log</c> (<see cref="BindingErrorLogProvider"/>), where a journey fails on a binding Avalonia could not
/// resolve — which it would otherwise tell only a trace listener. Everything else Avalonia logs is left where it was.
/// </summary>
internal sealed class BindingErrorSink(ILogger log) : ILogSink
{
    /// <summary>Puts the sink in place of Avalonia's own, returning what puts that back.</summary>
    public static IDisposable Attach(ILoggerFactory logs)
    {
        var before = Logger.Sink;
        Logger.Sink = new BindingErrorSink(logs.CreateLogger(BindingErrorLogProvider.Category));
        return new Restore(before);
    }

    public bool IsEnabled(AvaloniaLevel level, string area)
        => area == LogArea.Binding && level >= AvaloniaLevel.Warning;

    public void Log(AvaloniaLevel level, string area, object? source, string messageTemplate)
        => Log(level, area, source, messageTemplate, []);

    public void Log(AvaloniaLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
    {
        if (!IsEnabled(level, area)) return;
        log.LogWarning("{Source}: " + messageTemplate, [source?.GetType().Name ?? "-", .. propertyValues]);
    }

    private sealed class Restore(ILogSink? before) : IDisposable
    {
        public void Dispose() => Logger.Sink = before;
    }
}
