using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using PtcXaeMcp.WinForms.Diagnostics;

namespace PtcXaeMcp.WinForms.Mcp;

/// <summary>
/// Replaces the idle session pruning of ModelContextProtocol.AspNetCore 1.4.2. There, a session that a client ends while the
/// pruning looks at it throws ObjectDisposedException, and the service then closes every session and stops the web host: the
/// window stays open, the port is dead (seen live). Fixed upstream in 2.5.0 (csharp-sdk pull request 2081); with that version
/// this class can go. Here such a round is skipped and the next one, 5 s later, prunes.
/// </summary>
internal sealed class SessionPruning : BackgroundService
{
    private const string OriginalName = "ModelContextProtocol.AspNetCore.IdleTrackingBackgroundService";
    private const string ManagerName = "ModelContextProtocol.AspNetCore.StatefulSessionManager";
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private readonly Func<CancellationToken, Task> _prune;
    private readonly Func<Task> _closeAll;
    private readonly TimeProvider _time;

    internal SessionPruning(Func<CancellationToken, Task> prune, Func<Task> closeAll, TimeProvider time) =>
        (_prune, _closeAll, _time) = (prune, closeAll, time);

    /// <summary>
    /// Takes the SDK's service out and puts this one in. False, with nothing changed, when the SDK is built differently.
    /// </summary>
    public static bool Install(IServiceCollection services)
    {
        var original = services.FirstOrDefault(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType?.FullName == OriginalName);
        var managerType = original?.ImplementationType!.Assembly.GetType(ManagerName);
        var prune = managerType?.GetMethod("PruneIdleSessionsAsync", [typeof(CancellationToken)]);
        var closeAll = managerType?.GetMethod("DisposeAllSessionsAsync", Type.EmptyTypes);
        if (original is null || prune?.ReturnType != typeof(Task) || closeAll?.ReturnType != typeof(Task)) return false;

        services.Remove(original);
        services.AddSingleton<IHostedService>(provider =>
        {
            object manager = provider.GetRequiredService(managerType!);
            return new SessionPruning(
                prune.CreateDelegate<Func<CancellationToken, Task>>(manager),
                closeAll.CreateDelegate<Func<Task>>(manager),
                provider.GetRequiredService<IOptions<HttpServerTransportOptions>>().Value.TimeProvider);
        });
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var timer = new PeriodicTimer(Interval, _time);
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try { await _prune(stoppingToken); }
                catch (ObjectDisposedException)
                {
                    HostLog.Shared.Info("Idle session pruning skipped one round: a client ended its session at the same moment.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Pruning only frees memory; it must never take the server down.
                    HostLog.Shared.WriteException("Idle session pruning failed", ex, Thread.CurrentThread.Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        finally
        {
            await _closeAll();
        }
    }
}
