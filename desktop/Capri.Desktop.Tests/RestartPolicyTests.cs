using Capri.Desktop.Core.Supervision;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class RestartPolicyTests
{
    [Fact]
    public void RestartPolicy_Applies_Backoff_And_Trips_Fault_After_Max_Restarts()
    {
        var policy = new RestartPolicy(maxRestartsPerWindow: 5);
        var t0 = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(TimeSpan.FromMilliseconds(500), policy.TryScheduleRestart(t0));
        Assert.Equal(TimeSpan.FromMilliseconds(1000), policy.TryScheduleRestart(t0.AddSeconds(5)));
        Assert.Equal(TimeSpan.FromMilliseconds(2000), policy.TryScheduleRestart(t0.AddSeconds(10)));
        Assert.Equal(TimeSpan.FromMilliseconds(5000), policy.TryScheduleRestart(t0.AddSeconds(15)));
        Assert.Equal(TimeSpan.FromMilliseconds(5000), policy.TryScheduleRestart(t0.AddSeconds(20)));

        // 6th crash within 60 seconds MUST fault (return null)
        Assert.Null(policy.TryScheduleRestart(t0.AddSeconds(25)));

        // After rolling 60s window expires, restarts recover and RecordHealthy resets backoff
        policy.RecordHealthy();
        Assert.Equal(TimeSpan.FromMilliseconds(500), policy.TryScheduleRestart(t0.AddSeconds(70)));
    }
}
