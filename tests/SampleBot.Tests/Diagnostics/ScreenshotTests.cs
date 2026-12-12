using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Screen;

namespace D2Dotnet.Automation.Tests.Diagnostics;

/// <summary>
/// The screenshots and the trail of stage 69's step 3 (docs/architecture.md): the game window's picture saved as JPEG
/// with the overlay's layer laid over it (GameScreenshots, was Bot.Save), the folder kept within its budget, the oldest
/// going first and the empty trail folders with them (was Bot.KeepWithinBudget), and the trail (ProofTrail, now over
/// IScreenshots): its run folder, the old trails pruned, its numbered pictures named after the area and the moment,
/// the key moments, arrivals and deaths taken, a failure pictured in the trail or as a plain screenshot.
/// </summary>
public sealed class ScreenshotTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "D2Dotnet-shots", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private sealed class FixedLayer(ScreenshotLayer? layer) : IScreenshotLayer
    {
        public int Reads { get; private set; }

        public ScreenshotLayer? Layer
        {
            get
            {
                Reads++;
                return layer;
            }
        }
    }

    // A black picture, 16 by 16.
    private static Screenshot Black() => new(16, 16, new byte[16 * 16 * 4]);

    // An opaque red layer (premultiplied BGRA), 8 by 8: stretched over the picture.
    private static ScreenshotLayer Red()
    {
        var pixels = new byte[8 * 8 * 4];
        for (var i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = ((byte)0, (byte)0, (byte)255, (byte)255);
        return new ScreenshotLayer(8, 8, pixels);
    }

    private static (int Red, int Green, int Blue) Centre(string path)
    {
        using var bitmap = new System.Drawing.Bitmap(path);
        var colour = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
        return (colour.R, colour.G, colour.B);
    }

    [Fact]
    public void A_screenshot_carries_the_overlay_layer()
    {
        var layer = new FixedLayer(Red());
        var shots = new GameScreenshots(Black, _folder, layer);
        var path = shots.Screenshot("Duriel dead!");
        shots.Flush();

        Assert.NotNull(path);
        Assert.Equal(_folder, Path.GetDirectoryName(path));
        Assert.EndsWith("-Duriel-dead.jpg", path, StringComparison.Ordinal);
        Assert.Equal(1, layer.Reads);
        var (red, green, blue) = Centre(path);
        Assert.True(red > 200 && green < 60 && blue < 60, $"The overlay's red is not over the picture: ({red}, {green}, {blue}).");
    }

    [Fact]
    public void Without_a_layer_the_picture_is_the_game_s_alone()
    {
        var shots = new GameScreenshots(Black, _folder, new FixedLayer(null));
        var path = shots.Save(Path.Combine(_folder, "trail", "run"), "0001-101010-BloodMoor", "", log: false);
        shots.Flush();

        Assert.Equal(Path.Combine(_folder, "trail", "run", "0001-101010-BloodMoor.jpg"), path);
        var (red, green, blue) = Centre(path!);
        Assert.True(red < 40 && green < 40 && blue < 40, $"The picture is not black: ({red}, {green}, {blue}).");
    }

    [Fact]
    public void A_capture_that_fails_saves_nothing()
    {
        var shots = new GameScreenshots(() => throw new InvalidOperationException("no window"), _folder);
        Assert.Null(shots.Screenshot("stopped"));
        shots.Flush();
        Assert.Empty(Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void The_folder_is_kept_within_its_budget_the_oldest_going_first()
    {
        var shots = new GameScreenshots(Black, _folder) { Budget = 2500 };
        var trail = Directory.CreateDirectory(Path.Combine(_folder, "trail", "old-run")).FullName;
        var empty = Directory.CreateDirectory(Path.Combine(_folder, "trail", "empty-run")).FullName;
        var start = DateTime.UtcNow.AddHours(-1);
        var files = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            // The two oldest in a trail, the others beside it.
            var file = Path.Combine(i < 2 ? trail : _folder, $"{i}.jpg");
            File.WriteAllBytes(file, new byte[1000]);
            File.SetLastWriteTimeUtc(file, start.AddMinutes(i));
            files.Add(file);
        }

        shots.KeepWithinBudget();

        Assert.Equal([false, false, false, true, true], files.Select(File.Exists));
        Assert.False(Directory.Exists(empty));
        Assert.False(Directory.Exists(trail)); // emptied by the budget, then deleted as empty
        Assert.Equal(GameScreenshots.DefaultBudget, new GameScreenshots(Black, _folder).Budget);
        Assert.Equal(1L << 30, GameScreenshots.DefaultBudget);
    }

    [Fact]
    public void The_screenshots_folder_is_the_data_folder_s()
    {
        Assert.Equal(Path.Combine("data", "screenshots"), GameScreenshots.FolderIn("data"));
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
        Assert.Equal(["Screenshot No way to the Den of Evil."], shots.Calls);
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
            // The number in order, the time, the area she was last seen in (none before a beat), the moment (none for the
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
