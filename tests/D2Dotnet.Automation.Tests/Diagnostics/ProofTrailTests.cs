using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Tests.Diagnostics;

/// <summary>
/// The trail of stage 69's step 3 (.claude/rules/design.md; ProofTrail, over IScreenshots): its run folder, the old trails
/// pruned, its numbered pictures named after the area and the moment, the key moments, arrivals and deaths taken, a failure
/// pictured in the trail or as a plain screenshot.
/// </summary>
public sealed class ProofTrailTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "D2Dotnet-trail", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    // What the trail asks of the screenshots.
    internal sealed class RecordingScreenshots(string folder) : IScreenshots
    {
        public List<string> Calls { get; } = [];

        public string Folder => folder;

        public string? Screenshot(string reason)
        {
            Calls.Add($"Screenshot {reason}");
            return reason;
        }

        public string? Save(string folder, string prefix, string reason, bool log)
        {
            Calls.Add($"Save {Path.GetRelativePath(Folder, folder)} {prefix} {reason} {log}");
            return reason;
        }

        public void KeepWithinBudget() => Calls.Add("KeepWithinBudget");

        public void Flush() => Calls.Add("Flush");
    }

    [Fact]
    public void The_trail_takes_nothing_until_started_and_a_failure_is_a_plain_screenshot()
    {
        var events = new AutomationEventBus();
        var shots = new RecordingScreenshots(_folder);
        var trail = new ProofTrail(shots, events, new AreaArrivalGuard(events));

        trail.Proof("Duriel dead");
        events.Publish(new AreaEntered(AreaId.BloodMoor));
        trail.Failure("No way to the Den of Evil.");

        Assert.Null(trail.Folder);
        // (Taken in the background, in the screenshots' own folder: ScreenshotLater.)
        Assert.Single(shots.Calls, c => c.StartsWith("Save . ", StringComparison.Ordinal) && c.EndsWith(" No way to the Den of Evil. True", StringComparison.Ordinal));
    }

    [Fact]
    public void The_trail_prunes_old_runs_and_names_its_pictures_in_order()
    {
        var events = new AutomationEventBus();
        var shots = new RecordingScreenshots(_folder);
        var trail = new ProofTrail(shots, events, new AreaArrivalGuard(events));
        var old = Directory.CreateDirectory(Path.Combine(_folder, "trail", "20000101-000000")).FullName;
        Directory.SetCreationTimeUtc(old, DateTime.UtcNow.AddDays(-3));
        var recent = Directory.CreateDirectory(Path.Combine(_folder, "trail", "recent")).FullName;

        trail.Start(seconds: 3600);
        try
        {
            Assert.False(Directory.Exists(old));
            Assert.True(Directory.Exists(recent));
            Assert.NotNull(trail.Folder);
            Assert.True(Directory.Exists(trail.Folder));
            Assert.Equal(Path.Combine(_folder, "trail"), Path.GetDirectoryName(trail.Folder));

            trail.Proof("Duriel dead");
            events.Publish(new CharacterDied(AreaId.BloodMoor, new Point(1, 2)));
            trail.Failure("Stuck.");
            trail.Proof("", log: false);

            var run = Path.GetRelativePath(_folder, trail.Folder!);
            Assert.Equal("KeepWithinBudget", shots.Calls[0]);
            var saves = shots.Calls.Skip(1).Select(c => c.Split(' ')).ToList();
            Assert.All(saves, c => Assert.Equal(new[] { "Save", run }, c[..2]));
            // The number in order, the time, the area the character was last seen in (none before a beat), the moment (none for the
            // regular picture) and whether its path is logged.
            Assert.Equal(["0001", "0002", "0003", "0004"], saves.Select(c => c[2][..4]));
            Assert.All(saves, c => Assert.Matches(@"^\d{4}-\d{6}-$", c[2]));
            Assert.Equal(["Duriel dead True", "died True", "Stuck. True", " False"], saves.Select(c => string.Join(' ', c[3..])));
        }
        finally
        {
            trail.Stop();
        }
    }
}
