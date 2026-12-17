namespace Capri.Desktop.Core.Supervision;

/// <summary>
/// Exponential backoff capped at N restarts within a rolling 60-second window.
/// Matches contracts/README.md: 500ms -> 1000ms -> 2000ms -> 5000ms, max 5 per 60s.
/// </summary>
public sealed class RestartPolicy
{
    public static readonly TimeSpan[] DefaultBackoff =
    [
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(1000),
        TimeSpan.FromMilliseconds(2000),
        TimeSpan.FromMilliseconds(5000),
    ];

    private readonly int _maxRestartsPerWindow;
    private readonly TimeSpan _window;
    private readonly TimeSpan[] _backoff;
    private readonly Queue<DateTimeOffset> _recentRestarts = new();
    private int _consecutiveFailures;

    public int MaxRestartsPerWindow => _maxRestartsPerWindow;

    public RestartPolicy(
        int maxRestartsPerWindow = 5,
        TimeSpan? window = null,
        TimeSpan[]? backoffSchedule = null)
    {
        _maxRestartsPerWindow = Math.Max(1, maxRestartsPerWindow);
        _window = window ?? TimeSpan.FromSeconds(60);
        _backoff = backoffSchedule is { Length: > 0 } ? backoffSchedule : DefaultBackoff;
    }

    public TimeSpan? TryScheduleRestart(DateTimeOffset now)
    {
        while (_recentRestarts.Count > 0 && now - _recentRestarts.Peek() > _window)
        {
            _recentRestarts.Dequeue();
        }

        if (_recentRestarts.Count >= _maxRestartsPerWindow)
        {
            return null;
        }

        _recentRestarts.Enqueue(now);
        int idx = Math.Min(_consecutiveFailures, _backoff.Length - 1);
        _consecutiveFailures++;
        return _backoff[idx];
    }

    public void RecordHealthy()
    {
        _consecutiveFailures = 0;
    }

    public void Reset()
    {
        _recentRestarts.Clear();
        _consecutiveFailures = 0;
    }
}
