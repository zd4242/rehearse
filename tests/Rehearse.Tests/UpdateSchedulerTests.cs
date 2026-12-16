using System.Reactive.Concurrency;
using Rehearse.Features.MainWindow;

namespace Rehearse.Tests;

public sealed class UpdateSchedulerTests
{
    [Fact]
    public void FiresAfterInitialDelayAndPeriodicInterval()
    {
        var clock = new HistoricalScheduler();
        var hits = 0;
        using var scheduler = new UpdateScheduler(clock, () => 0.5, () => hits++);

        scheduler.Start();
        Assert.Equal(0, hits);

        clock.AdvanceBy(UpdateScheduler.InitialDelay);
        Assert.Equal(1, hits);

        clock.AdvanceBy(UpdateScheduler.Interval - TimeSpan.FromSeconds(1));
        Assert.Equal(1, hits);

        clock.AdvanceBy(TimeSpan.FromSeconds(1));
        Assert.Equal(2, hits);
    }

    [Fact]
    public void RespectsJitterBoundsAndStopsOnDispose()
    {
        var clock = new HistoricalScheduler();
        var hits = 0;
        using var scheduler = new UpdateScheduler(clock, () => 0.0, () => hits++);

        scheduler.Start();
        clock.AdvanceBy(UpdateScheduler.InitialDelay);
        Assert.Equal(1, hits);

        var minInterval = UpdateScheduler.Interval * (1 - UpdateScheduler.Spread);
        clock.AdvanceBy(minInterval);
        Assert.Equal(2, hits);

        scheduler.Dispose();
        clock.AdvanceBy(UpdateScheduler.Interval * 3);
        Assert.Equal(2, hits);
    }
}
