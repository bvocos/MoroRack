using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Api.Tests;

/// <summary>Junta lo que la API escribe en el registro, para revisar qué queda y en qué nivel.</summary>
internal sealed class RegistroCapturado : ILoggerProvider
{
    public sealed record Linea(string Categoria, LogLevel Nivel, string Mensaje);

    public ConcurrentQueue<Linea> Lineas { get; } = new();

    public ILogger CreateLogger(string categoria) => new Registrador(this, categoria);
    public void Dispose() { }

    private sealed class Registrador(RegistroCapturado registro, string categoria) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel nivel) => true;
        public void Log<TState>(LogLevel nivel, EventId id, TState estado, Exception? error, Func<TState, Exception?, string> formato) =>
            registro.Lineas.Enqueue(new(categoria, nivel, formato(estado, error)));
    }
}
