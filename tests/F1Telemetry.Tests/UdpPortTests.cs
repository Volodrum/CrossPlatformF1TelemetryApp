using System.Net;
using System.Net.Sockets;
using F1Telemetry.Core;
using F1Telemetry.Core.Engine;
using F1Telemetry.Ingest;
using F1Telemetry.Simulation;

namespace F1Telemetry.Tests;

/// <summary>Changing the UDP port in the settings moves the running listener, without restarting the app.</summary>
public sealed class UdpPortTests
{
    private readonly PacketStatistics _stats = new();

    private static UdpClient Listen(int port = 0) => new(new IPEndPoint(IPAddress.Any, port));

    private static int PortOf(UdpClient client) => ((IPEndPoint)client.Client.LocalEndPoint!).Port;

    private static int FreePort()
    {
        using var client = Listen();
        return PortOf(client);
    }

    /// <summary>Sends datagrams to the port until one is counted (the listener binds on its own thread).</summary>
    private async Task<bool> ReceivesAsync(int port, double seconds = 5)
    {
        using var game = new UdpClient();
        var before = _stats.Total;
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (_stats.Total == before && DateTime.UtcNow < deadline)
        {
            await game.SendAsync(new byte[64], new IPEndPoint(IPAddress.Loopback, port), TestContext.Current.CancellationToken);
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        return _stats.Total > before;
    }

    [Fact]
    public async Task A_new_port_is_listened_to_at_once_and_the_old_one_is_released()
    {
        int first = FreePort(), second = FreePort();
        await using var pipeline = new TelemetryPipeline(new SessionEngine(), _stats);
        await pipeline.StartAsync(new UdpPacketSource(first));
        Assert.True(await ReceivesAsync(first));

        Assert.True(await pipeline.MoveUdpAsync(second));

        Assert.Equal($"UDP :{second}", pipeline.ActiveSource?.Name);
        Assert.True(await ReceivesAsync(second));
        using var released = Listen(first); // throws if the old listener still holds it
    }

    [Fact]
    public async Task The_same_port_leaves_a_working_listener_alone()
    {
        var port = FreePort();
        await using var pipeline = new TelemetryPipeline(new SessionEngine(), _stats);
        await pipeline.StartAsync(new UdpPacketSource(port));
        Assert.True(await ReceivesAsync(port));
        var source = pipeline.ActiveSource;

        Assert.False(await pipeline.MoveUdpAsync(port));

        Assert.Same(source, pipeline.ActiveSource);
    }

    [Fact]
    public async Task A_port_in_use_is_reported_and_the_old_one_keeps_working()
    {
        var port = FreePort();
        using var other = Listen();
        await using var pipeline = new TelemetryPipeline(new SessionEngine(), _stats);
        await pipeline.StartAsync(new UdpPacketSource(port));
        Assert.True(await ReceivesAsync(port));

        await Assert.ThrowsAsync<SocketException>(() => pipeline.MoveUdpAsync(PortOf(other)));

        Assert.Equal($"UDP :{port}", pipeline.ActiveSource?.Name);
        Assert.True(await ReceivesAsync(port));
    }

    [Fact]
    public async Task A_listener_that_could_not_start_is_retried_on_the_same_port()
    {
        var other = Listen();
        var port = PortOf(other);
        await using var pipeline = new TelemetryPipeline(new SessionEngine(), _stats);
        var failed = new TaskCompletionSource();
        pipeline.Faulted += _ => failed.TrySetResult();
        await pipeline.StartAsync(new UdpPacketSource(port));
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        other.Dispose();

        Assert.True(await pipeline.MoveUdpAsync(port));

        Assert.True(await ReceivesAsync(port));
    }

    [Fact]
    public async Task Another_source_or_none_is_not_replaced()
    {
        var port = FreePort();
        await using var pipeline = new TelemetryPipeline(new SessionEngine(), _stats);
        Assert.False(await pipeline.MoveUdpAsync(port));
        Assert.Null(pipeline.ActiveSource);

        var demo = new SimulatorPacketSource(() => new SimulationOptions { Laps = 1, PitOnLap = 0, TickRateHz = 5, Seed = 1 });
        await pipeline.StartAsync(demo);

        Assert.False(await pipeline.MoveUdpAsync(port));

        Assert.Same(demo, pipeline.ActiveSource);
    }
}
