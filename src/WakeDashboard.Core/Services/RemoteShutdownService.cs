using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WakeDashboard.Core.Models;

namespace WakeDashboard.Core.Services;

public sealed record ShutdownCommandResult(bool Success, string Message);

public sealed record SignedShutdownPayload(
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("force")] bool Force,
    [property: JsonPropertyName("timestamp")] long Timestamp,
    [property: JsonPropertyName("nonce")] string Nonce,
    [property: JsonPropertyName("signature")] string Signature);

public sealed record AgentResponse(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("message")] string? Message);

public static class ShutdownRequestSigner
{
    public static SignedShutdownPayload CreateSignedPayload(
        string secretToken,
        bool force,
        DateTimeOffset? now = null,
        string? nonce = null)
    {
        if (string.IsNullOrWhiteSpace(secretToken))
        {
            throw new InvalidOperationException("Shutdown token cannot be empty.");
        }

        var ts = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var requestNonce = string.IsNullOrWhiteSpace(nonce) ? Guid.NewGuid().ToString("N") : nonce;
        var canonical = BuildCanonicalString("shutdown", force, ts, requestNonce);
        var signature = ComputeHmacHex(secretToken.Trim(), canonical);

        return new SignedShutdownPayload("shutdown", force, ts, requestNonce, signature);
    }

    public static string BuildCanonicalString(string action, bool force, long timestamp, string nonce) =>
        $"{action}:{(force ? "1" : "0")}:{timestamp}:{nonce}";

    public static string ComputeHmacHex(string secretToken, string message)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secretToken);
        var msgBytes = Encoding.UTF8.GetBytes(message);
        var hash = HMACSHA256.HashData(keyBytes, msgBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool VerifyPayload(SignedShutdownPayload payload, string secretToken, DateTimeOffset? now = null, int maxSkewSeconds = 60)
    {
        if (string.IsNullOrWhiteSpace(secretToken) ||
            !string.Equals(payload.Action, "shutdown", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(payload.Nonce) ||
            string.IsNullOrWhiteSpace(payload.Signature))
        {
            return false;
        }

        var currentTs = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        if (Math.Abs(currentTs - payload.Timestamp) > maxSkewSeconds)
        {
            return false;
        }

        var expected = ComputeHmacHex(
            secretToken.Trim(),
            BuildCanonicalString(payload.Action, payload.Force, payload.Timestamp, payload.Nonce));

        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected),
            Encoding.ASCII.GetBytes(payload.Signature.ToLowerInvariant()));
    }
}

public interface IRemoteShutdownService
{
    Task<ShutdownCommandResult> SendShutdownAsync(
        TargetDeviceConfig config,
        string? preferredIp = null,
        bool force = false,
        CancellationToken cancellationToken = default);
}

public sealed class RemoteShutdownService : IRemoteShutdownService
{
    public async Task<ShutdownCommandResult> SendShutdownAsync(
        TargetDeviceConfig config,
        string? preferredIp = null,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        var targetHost = !string.IsNullOrWhiteSpace(preferredIp)
            ? preferredIp.Trim()
            : (!string.IsNullOrWhiteSpace(config.Hostname) ? config.Hostname.Trim() : config.LastKnownIp.Trim());

        if (string.IsNullOrWhiteSpace(targetHost))
        {
            return new ShutdownCommandResult(false, "No target IP or hostname is configured.");
        }

        return config.ShutdownMode switch
        {
            ShutdownMethod.Agent => await SendViaAgentAsync(targetHost, config.ShutdownPort, config.ShutdownToken, force, cancellationToken).ConfigureAwait(false),
            ShutdownMethod.WindowsRpc => await SendViaWindowsRpcAsync(
                !string.IsNullOrWhiteSpace(config.Hostname) ? config.Hostname.Trim() : targetHost,
                force,
                cancellationToken).ConfigureAwait(false),
            _ => new ShutdownCommandResult(false, $"Unsupported shutdown mode: {config.ShutdownMode}")
        };
    }

    private static async Task<ShutdownCommandResult> SendViaAgentAsync(
        string host,
        int port,
        string secretToken,
        bool force,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(secretToken))
        {
            return new ShutdownCommandResult(
                false,
                "Shutdown token is missing. Re-run Configure-TargetPC.ps1 on the Windows 10 PC and re-import windows-pc-config.json, or switch Shutdown Method to Windows RPC in Settings.");
        }

        var effectivePort = port > 0 ? port : 9876;

        try
        {
            using var client = new TcpClient();
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectCts.CancelAfter(TimeSpan.FromSeconds(4));

            await client.ConnectAsync(host, effectivePort, connectCts.Token).ConfigureAwait(false);

            using var stream = client.GetStream();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);

            var payload = ShutdownRequestSigner.CreateSignedPayload(secretToken, force);
            var jsonLine = JsonSerializer.Serialize(payload);
            await writer.WriteLineAsync(jsonLine.AsMemory(), connectCts.Token).ConfigureAwait(false);

            var responseLine = await reader.ReadLineAsync(connectCts.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(responseLine))
            {
                return new ShutdownCommandResult(false, $"WakeDashboard Agent on {host}:{effectivePort} closed the connection without a response.");
            }

            var response = JsonSerializer.Deserialize<AgentResponse>(responseLine);
            if (response is null)
            {
                return new ShutdownCommandResult(false, "Invalid response from WakeDashboard Agent.");
            }

            return new ShutdownCommandResult(response.Ok, response.Message ?? (response.Ok ? "Shutdown initiated." : "Shutdown rejected by agent."));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ShutdownCommandResult(
                false,
                $"Timed out connecting to WakeDashboard Shutdown Agent on {host}:{effectivePort}. Make sure Configure-TargetPC.ps1 was run as Administrator on the target PC.");
        }
        catch (SocketException ex)
        {
            return new ShutdownCommandResult(
                false,
                $"Could not reach WakeDashboard Shutdown Agent on {host}:{effectivePort} ({ex.Message}). Run Configure-TargetPC.ps1 as Administrator on the target PC.");
        }
    }

    private static async Task<ShutdownCommandResult> SendViaWindowsRpcAsync(
        string targetHost,
        bool force,
        CancellationToken cancellationToken)
    {
        var forceArg = force ? " /f" : string.Empty;
        var psi = new ProcessStartInfo
        {
            FileName = "shutdown.exe",
            Arguments = $"/s /m \\\\{targetHost} /t 3{forceArg} /c \"Shutdown requested by WakeDashboard\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            return new ShutdownCommandResult(false, "Failed to start shutdown.exe.");
        }

        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var stdErr = (await proc.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false)).Trim();
        var stdOut = (await proc.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false)).Trim();

        if (proc.ExitCode == 0)
        {
            return new ShutdownCommandResult(true, $"Windows RPC shutdown command accepted by {targetHost}.");
        }

        var detail = !string.IsNullOrWhiteSpace(stdErr) ? stdErr : stdOut;
        return new ShutdownCommandResult(
            false,
            $"Windows RPC shutdown failed (exit {proc.ExitCode}): {detail}. Consider using WakeDashboard Agent mode or saving admin credentials for \\\\{targetHost}.");
    }
}
