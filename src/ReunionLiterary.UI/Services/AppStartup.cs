using Microsoft.Extensions.DependencyInjection;

namespace ReunionLiterary.UI.Services;

/// <summary>
/// Work that must finish before the first page shows: migrations, the built-in templates, the local user
/// (<see cref="Data.DatabaseInitializer"/>). Hosts add steps; <c>MainLayout</c> awaits them once and shows
/// "Loading…" or the error meanwhile, so the local apps never block their window while it runs.
/// </summary>
public sealed class AppStartup
{
    private readonly IServiceScopeFactory _scopes;
    private readonly List<StartupStep> _steps;
    private readonly Lock _lock = new();
    private Task? _started;

    /// <param name="scopes">Creates a scope per step.</param>
    /// <param name="steps">Every registered <see cref="StartupStep"/>, run in registration order, each in its own service scope.</param>
    public AppStartup(IServiceScopeFactory scopes, IEnumerable<StartupStep> steps)
    {
        _scopes = scopes;
        _steps = [.. steps];
    }

    /// <summary>Runs the steps the first time it's called; later calls wait for the same run. A failed run is retried on the next call.</summary>
    public Task EnsureStartedAsync()
    {
        lock (_lock)
        {
            if (_started is null || _started.IsFaulted)
            {
                _started = RunAsync();
            }

            return _started;
        }
    }

    private async Task RunAsync()
    {
        foreach (var step in _steps)
        {
            await using var scope = _scopes.CreateAsyncScope();
            await step.Run(scope.ServiceProvider, CancellationToken.None).ConfigureAwait(false);
        }
    }
}

/// <summary>One startup step; register it as a singleton (<c>services.AddSingleton(new StartupStep(...))</c>).</summary>
public sealed record StartupStep(Func<IServiceProvider, CancellationToken, Task> Run);
