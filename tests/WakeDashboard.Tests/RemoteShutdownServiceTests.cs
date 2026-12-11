using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using WakeDashboard.Core.Models;
using WakeDashboard.Core.Services;
using Xunit;

namespace WakeDashboard.Tests;

public sealed class RemoteShutdownServiceTests
{
    [Fact]
    public void CreateAndVerifySignedPayload_ValidSecretAndWindow_ReturnsTrue()
    {
        var now = new DateTimeOffset(2026, 12, 11, 7, 0, 0, TimeSpan.Zero);
        var payload = ShutdownRequestSigner.CreateSignedPayload("test-secret-token", force: false, now: now, nonce: "abc123");

        Assert.True(ShutdownRequestSigner.VerifyPayload(payload, "test-secret-token", now.AddSeconds(15)));
        Assert.False(ShutdownRequestSigner.VerifyPayload(payload, "wrong-secret-token", now.AddSeconds(15)));
        Assert.False(ShutdownRequestSigner.VerifyPayload(payload, "test-secret-token", now.AddSeconds(90)));
        Assert.False(ShutdownRequestSigner.VerifyPayload(payload with { Force = true }, "test-secret-token", now.AddSeconds(15)));
    }

    [Fact]
    public async Task SendShutdownAsync_AgentModeMissingToken_ReturnsHelpfulFailure()
    {
        var service = new RemoteShutdownService();
        var config = new TargetDeviceConfig
        {
            Hostname = "windows-pc",
            ShutdownMode = ShutdownMethod.Agent,
            ShutdownToken = ""
        };

        var result = await service.SendShutdownAsync(config, "192.168.1.50");

        Assert.False(result.Success);
        Assert.Contains("token", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendShutdownAsync_AgentModeTalksToTcpListenerWithSignedPayload()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        const string secret = "unit-test-shutdown-secret";

        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

            var line = await reader.ReadLineAsync();
            var received = JsonSerializer.Deserialize<SignedShutdownPayload>(line!);
            var ok = received is not null && ShutdownRequestSigner.VerifyPayload(received, secret);

            await writer.WriteLineAsync(JsonSerializer.Serialize(new AgentResponse(ok, ok ? "Shutdown initiated (3s)." : "Unauthorized")));
        });

        var service = new RemoteShutdownService();
        var config = new TargetDeviceConfig
        {
            Hostname = "windows-pc",
            ShutdownMode = ShutdownMethod.Agent,
            ShutdownPort = port,
            ShutdownToken = secret
        };

        var result = await service.SendShutdownAsync(config, "127.0.0.1");
        await serverTask;

        Assert.True(result.Success);
        Assert.Contains("Shutdown initiated", result.Message);
    }
}
