using System.Net;
using System.Net.Http.Headers;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PtcXaeMcp.WinForms.Mcp;

namespace PtcXaeMcp.Tests;

/// <summary>A client that ends its session while idle sessions are pruned must not stop the server.</summary>
public sealed class SessionPruningTests
{
    [Fact]
    public async Task Sessions_that_end_during_the_pruning_do_not_stop_the_server()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddMcpServer().WithHttpTransport(o => { o.SessionMode = ModelContextProtocol.AspNetCore.HttpServerSessionMode.Stateful; o.TimeProvider = new RushedTime(); });
        SessionPruning.Install(builder.Services).Should().BeTrue("the SDK must still have the parts this replaces");
        await using var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.MapMcp("/");
        await app.StartAsync();
        string url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var stopping = app.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;

        using var http = new HttpClient { BaseAddress = new Uri(url) };
        using var time = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        time.CancelAfter(TimeSpan.FromSeconds(3));
        int rounds = 0;
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            try
            {
                while (!time.IsCancellationRequested)
                {
                    string id = await Open(http, time.Token);
                    using var delete = new HttpRequestMessage(HttpMethod.Delete, "/");
                    delete.Headers.Add("mcp-session-id", id);
                    using var deleted = await http.SendAsync(delete, time.Token);
                    Interlocked.Increment(ref rounds);
                }
            }
            catch (OperationCanceledException) when (time.IsCancellationRequested) { /* time is over */ }
        })));

        stopping.IsCancellationRequested.Should().BeFalse();
        rounds.Should().BeGreaterThan(20);
        (await Open(http, CancellationToken.None)).Should().NotBeEmpty("the server still takes sessions");
        await app.StopAsync();
    }

    [Fact]
    public async Task A_failing_round_is_skipped_and_the_sessions_are_closed_only_at_the_end()
    {
        int rounds = 0, closed = 0;
        var third = new TaskCompletionSource();
        using var pruning = new SessionPruning(_ =>
        {
            int n = Interlocked.Increment(ref rounds);
            if (n == 3) third.TrySetResult();
            throw n == 1 ? new ObjectDisposedException("cts") : new InvalidOperationException("other");
        }, () => { closed++; return Task.CompletedTask; }, new RushedTime());

        await pruning.StartAsync(CancellationToken.None);
        await third.Task.WaitAsync(TimeSpan.FromSeconds(10));
        closed.Should().Be(0);
        await pruning.StopAsync(CancellationToken.None);
        closed.Should().Be(1);
    }

    [Fact]
    public void An_unknown_sdk_leaves_the_services_unchanged()
    {
        var services = new ServiceCollection();
        SessionPruning.Install(services).Should().BeFalse();
        services.Should().BeEmpty();
    }

    /// <summary>Timers fire back to back, so that the pruning meets a session that is just ending.</summary>
    private sealed class RushedTime : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new Rush(callback, state);

        private sealed class Rush : ITimer
        {
            private volatile bool _stopped;

            public Rush(TimerCallback callback, object? state) =>
                Task.Factory.StartNew(() => { while (!_stopped) { callback(state); Thread.Yield(); } },
                    CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() => _stopped = true;
            public ValueTask DisposeAsync() { _stopped = true; return ValueTask.CompletedTask; }
        }
    }

    private static async Task<string> Open(HttpClient http, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/")
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""",
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var response = await http.SendAsync(request, token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return response.Headers.GetValues("mcp-session-id").Single();
    }
}
