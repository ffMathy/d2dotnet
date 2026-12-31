using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Screen;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Diagnostics;

/// <summary>
/// The screenshots of stage 69's step 3 (.claude/rules/design.md): the game window's picture saved as JPEG with the
/// overlay's layer laid over it (GameScreenshots, was Bot.Save), the folder kept within its budget, the oldest going
/// first and the empty trail folders with them (was Bot.KeepWithinBudget). The trail's are <c>ProofTrailTests</c>'.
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
        Assert.Equal(1, layer.Reads); // (the overlay as it is at the capture, not when the file is written)
        shots.Flush();

        Assert.NotNull(path);
        Assert.Equal(_folder, Path.GetDirectoryName(path));
        Assert.EndsWith("-Duriel-dead.jpg", path, StringComparison.Ordinal);
        Assert.Equal(1, layer.Reads);
        var (red, green, blue) = Centre(path);
        Assert.True(red > 200 && green < 60 && blue < 60, $"The overlay's red is not over the picture: ({red}, {green}, {blue}).");
    }

    [Fact]
    public void Pictures_that_cannot_be_saved_as_fast_as_they_are_taken_are_left_out_the_plain_ones_first()
    {
        using var go = new ManualResetEventSlim();
        var shots = new GameScreenshots(() =>
        {
            go.Wait(TimeSpan.FromSeconds(10));
            return Black();
        }, _folder);
        int Taken(int tries, bool key) => Enumerable.Range(0, tries).Count(i => shots.Save(_folder, $"{key}{i}", "", log: key) is not null);

        Assert.Equal(GameScreenshots.MostWaiting, Taken(50, key: false));
        Assert.Equal(GameScreenshots.MostWaitingKey - GameScreenshots.MostWaiting, Taken(50, key: true));
        go.Set();
        shots.Flush();
        Assert.Equal(GameScreenshots.MostWaitingKey, Directory.GetFiles(_folder).Length);
        // (Room again once they are saved.)
        Assert.NotNull(shots.Save(_folder, "after", "", log: false));
        shots.Flush();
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

    // (--screenshot and --quest-log return right after the picture: the provider's end waits for the file.)
    [Fact]
    public void A_picture_of_the_trail_does_not_hold_the_caller_up()
    {
        using var window = new ManualResetEventSlim();
        var shots = new GameScreenshots(() => { window.Wait(); return Black(); }, _folder);
        var path = shots.Save(_folder, "0001", "fighting Hephasto", log: false); // (the window has drawn nothing yet)
        Assert.False(File.Exists(path));
        window.Set();
        shots.Flush();
        Assert.True(File.Exists(path));
    }

    // ("At the Malus" showed the loading screen of three seconds later: run4564 02:55:10, 31 December 2026.)
    [Fact]
    public void Moments_that_wait_for_a_picture_together_share_the_next_one()
    {
        using var window = new ManualResetEventSlim();
        using var begun = new ManualResetEventSlim();
        var taken = 0;
        var shots = new GameScreenshots(() =>
        {
            Interlocked.Increment(ref taken);
            begun.Set();
            window.Wait(TimeSpan.FromSeconds(10));
            return Black();
        }, _folder);
        shots.Save(_folder, "0001", "fighting a DevilkinShaman", log: true);
        Assert.True(begun.Wait(TimeSpan.FromSeconds(10)));
        for (var i = 2; i < 7; i++)
            shots.Save(_folder, $"{i:D4}", "at the Malus", log: true);
        window.Set();
        shots.Flush();
        Assert.Equal((2, 6), (taken, Directory.GetFiles(_folder).Length));
    }

    [Fact]
    public async Task The_provider_s_end_waits_for_the_pictures()
    {
        string? path;
        await using (var provider = new ServiceCollection().AddSingleton(_ => new GameScreenshots(Black, _folder)).BuildServiceProvider())
        {
            var shots = provider.GetRequiredService<GameScreenshots>();
            for (var i = 0; i < 20; i++)
                shots.Screenshot($"before {i}");
            path = shots.Screenshot("requested");
        }

        Assert.True(File.Exists(path));
        Assert.Equal(21, Directory.GetFiles(_folder, "*.jpg").Length);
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
}
