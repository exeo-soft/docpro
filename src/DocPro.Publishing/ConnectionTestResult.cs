namespace DocPro.Publishing;

/// <summary>
/// The three connection-test levels from PLAN.md §6.3. <see cref="CanWrite"/> is the one that
/// actually matters — a read-only API key passes the first two and fails on the first real
/// entry.
/// </summary>
public sealed record ConnectionTestResult(bool IsReachable, bool IsAuthenticated, bool CanWrite, string? ErrorMessage)
{
    public bool IsFullyConnected => IsReachable && IsAuthenticated && CanWrite;
}
