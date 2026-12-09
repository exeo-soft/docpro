namespace DocPro.Web;

/// <summary>
/// How many circuits each user has open, across the whole app. Singleton.
/// </summary>
/// <remarks>
/// A circuit is counted from the moment it opens until the server disposes it. A tab that is
/// reloaded or closed normally lets go at once (the browser sends a disconnect as the page
/// unloads); one lost to a crash or a dropped network stays counted for the disconnected-circuit
/// retention period, three minutes by default.
/// </remarks>
internal sealed class OpenCircuits
{
    /// <summary>
    /// Tabs per user. More than anyone cataloguing keeps open, and still a hard ceiling on what
    /// one account — or one stolen cookie — can make the server hold in memory.
    /// </summary>
    public const int PerUserLimit = 10;

    private readonly Dictionary<string, int> _countsByUser = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    /// <summary>Counts one more circuit for <paramref name="userId"/>, unless that would pass the limit.</summary>
    public bool TryOpen(string userId)
    {
        lock (_gate)
        {
            var count = _countsByUser.GetValueOrDefault(userId);
            if (count >= PerUserLimit)
            {
                return false;
            }

            _countsByUser[userId] = count + 1;
            return true;
        }
    }

    public void Close(string userId)
    {
        lock (_gate)
        {
            if (!_countsByUser.TryGetValue(userId, out var count))
            {
                return;
            }

            // Dropped at zero so the table holds only people with something open.
            if (count <= 1)
            {
                _countsByUser.Remove(userId);
            }
            else
            {
                _countsByUser[userId] = count - 1;
            }
        }
    }

    public int CountFor(string userId)
    {
        lock (_gate)
        {
            return _countsByUser.GetValueOrDefault(userId);
        }
    }

    /// <summary>For tests: how many users currently have an entry.</summary>
    internal int TrackedUsers
    {
        get
        {
            lock (_gate)
            {
                return _countsByUser.Count;
            }
        }
    }
}
