namespace WakeDashboard.Core.Models;

public sealed record WakeAttemptLog(
    DateTimeOffset Timestamp,
    string Level,
    string Message)
{
    public string Formatted => $"[{Timestamp:HH:mm:ss}] [{Level}] {Message}";
}
