using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using D2Dotnet.Screen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Windows;

// Moved verbatim from the SampleBot's SkillBinder (SkillBinder.cs) at stage 69 (step 5) of the architecture's migration, with its
// comments: Open, FindIcons and MakeLeftAttack. What they asked of the bot is given to it: the window, the input, the
// reader, them (Player), the panels closed, the clock. Its lines go through ILogger in the same words. Departure: the 2 s
// deadlines read the clock's time (the system's in the bot, as DateTime.UtcNow was). The icons are found in pictures of
// the window (GameScreen.Capture), which is why this is the Windows side's; the clicks go through IGameInput.AimAt (the
// hook tells the game), never the real pointer.

/// <summary>
/// The skill selections the way a player opens them: a click on the right or left skill button opens the selection; the
/// icons' places depend on the skills the character has, so they are found in a picture of the open selection (what
/// changed from before it opened, in icon sized squares).
/// </summary>
public sealed partial class SkillSelection : ISkillSelection
{
    // The right skill button on the HUD, as a share of the client's height from the centre's x and from the top:
    // measured at 2189x1387 (its centre at 1185, 1335).
    private const double RightButtonX = 0.0652, RightButtonY = 0.9625;

    // A skill icon in the selection: 98 of 2160 reference pixels (the HD layouts), so about 0.045 of the height.
    private const double IconShare = 98.0 / 2160;

    private readonly GameWindow _window;
    private readonly IGameInput _input;
    private readonly GameReader _reader;
    private readonly Func<MainPlayer> _player;
    private readonly PanelCloser _panels;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    /// <summary>The skill selections of <paramref name="window"/>, clicked through <paramref name="input"/>.</summary>
    /// <param name="window">The game's window: its client area and its pictures.</param>
    /// <param name="input">The aim and the clicks.</param>
    /// <param name="reader">Whether the selection is open.</param>
    /// <param name="player">Them, read anew (their left skill).</param>
    /// <param name="panels">Closes the open panels.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="logger">Where its lines go.</param>
    public SkillSelection(GameWindow window, IGameInput input, GameReader reader, Func<MainPlayer> player, PanelCloser panels, IGameClock clock,
        ILogger<SkillSelection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(clock);
        (_window, _input, _reader, _player, _panels, _clock) = (window, input, reader, player, panels, clock);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    // (Stage 20 of the architecture's migration: BindAsync is the library's SkillHotkeys.EnsureBoundAsync; its forwarder went at
    // stage 69.)

    /// <summary>
    /// Opens the right skill's selection: a click on its button; the game says so through the SkillSelect panel flag. True
    /// when it is open.
    /// </summary>
    public bool OpenRight()
    {
        var (x, y, width, height) = _window.ClientArea();
        _input.AimAt((x + width / 2 + (int)(RightButtonX * height), y + (int)(RightButtonY * height)));
        _input.LeftClick();
        var deadline = Now().AddSeconds(2);
        while (Now() < deadline && !_reader.ReadMenus().SkillSelect)
            _clock.Sleep(GameFrames.One, "SkillBinder.Open");
        // (Kept: the icons are found in a picture, which needs them drawn, and no flag says when they are; the flag
        // above is up before that. 300 ms is what the pictures were first seen whole after.)
        if (_reader.ReadMenus().SkillSelect)
            _clock.Sleep(TimeSpan.FromMilliseconds(300), "SkillBinder.Open");
        return _reader.ReadMenus().SkillSelect;
    }

    /// <summary>
    /// The screen centres of the icons that appeared between the two pictures: blocks of the right half above the HUD
    /// that changed, grouped into icon-sized squares.
    /// </summary>
    /// <param name="before">The window before the selection opened.</param>
    /// <param name="after">The window with it open.</param>
    /// <param name="client">The window's client area on the screen.</param>
    /// <param name="leftHalf">The left half (the left skill's selection) rather than the right.</param>
    public static IReadOnlyList<(int X, int Y)> FindIcons(Screenshot before, Screenshot after, (int X, int Y, int Width, int Height) client, bool leftHalf = false)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var icon = IconShare * after.Height;
        var block = Math.Max(2, (int)(icon / 6));
        int columns = after.Width / block, rows = after.Height / block;
        var changed = new bool[columns, rows];
        for (var bx = leftHalf ? 0 : columns / 2; bx < (leftHalf ? columns / 2 : columns); bx++)
        {
            for (var by = 0; by < rows * 92 / 100; by++)
            {
                var difference = 0;
                for (var i = 0; i < block; i += 2)
                {
                    for (var j = 0; j < block; j += 2)
                    {
                        var (r1, g1, b1) = before[bx * block + i, by * block + j];
                        var (r2, g2, b2) = after[bx * block + i, by * block + j];
                        difference += Math.Abs(r1 - r2) + Math.Abs(g1 - g2) + Math.Abs(b1 - b2);
                    }
                }

                changed[bx, by] = difference > 30 * (block / 2) * (block / 2);
            }
        }

        // Connected groups of changed blocks that are about one icon wide and high (titles are wider, flat bars lower).
        var seen = new bool[columns, rows];
        var centres = new List<(int X, int Y)>();
        for (var bx = 0; bx < columns; bx++)
        {
            for (var by = 0; by < rows; by++)
            {
                if (!changed[bx, by] || seen[bx, by])
                    continue;
                var stack = new Stack<(int, int)>([(bx, by)]);
                seen[bx, by] = true;
                int minX = bx, maxX = bx, minY = by, maxY = by;
                while (stack.Count > 0)
                {
                    var (cx, cy) = stack.Pop();
                    (minX, maxX, minY, maxY) = (Math.Min(minX, cx), Math.Max(maxX, cx), Math.Min(minY, cy), Math.Max(maxY, cy));
                    foreach (var (nx, ny) in new[] { (cx + 1, cy), (cx - 1, cy), (cx, cy + 1), (cx, cy - 1) })
                    {
                        if (nx >= 0 && ny >= 0 && nx < columns && ny < rows && changed[nx, ny] && !seen[nx, ny])
                        {
                            seen[nx, ny] = true;
                            stack.Push((nx, ny));
                        }
                    }
                }

                // A row of icons touching each other is one group: cut it into icon-sized cells.
                double width = (maxX - minX + 1) * block, height = (maxY - minY + 1) * block;
                if (height < icon * 0.6 || width < icon * 0.6)
                    continue;
                var across = Math.Max(1, (int)Math.Round(width / (icon + 4)));
                var down = Math.Max(1, (int)Math.Round(height / (icon + 4)));
                for (var i = 0; i < across; i++)
                {
                    for (var j = 0; j < down; j++)
                    {
                        var px = minX * block + (i + 0.5) * width / across;
                        var py = minY * block + (j + 0.5) * height / down;
                        centres.Add((client.X + (int)(px * client.Width / after.Width), client.Y + (int)(py * client.Height / after.Height)));
                    }
                }
            }
        }

        return centres;
    }

    /// <summary>
    /// Makes the plain attack the left skill when it is not (it was Throw, and in town a click on their corpse threw instead
    /// of picking it up: "Not in town", and the bot stopped): the left skill's selection opened, its icons found in a
    /// picture of it, and each clicked in turn until the left skill reads Attack. True when it does.
    /// </summary>
    public bool MakeLeftAttack()
    {
        if (_player().LeftSkill is SkillId.AttackSkill)
            return true;
        var was = _player().LeftSkill;
        var client = _window.ClientArea();
        var button = (client.X + client.Width / 2 - (int)(RightButtonX * client.Height), client.Y + (int)(RightButtonY * client.Height));
        bool OpenLeft()
        {
            _input.AimAt(button);
            _input.LeftClick();
            var deadline = Now().AddSeconds(2);
            while (Now() < deadline && !_reader.ReadMenus().SkillSelect)
                _clock.Sleep(GameFrames.One, "SkillBinder.OpenLeft");
            // (Kept: the icons are found in a picture, which needs them drawn, and no flag says when they are; the flag
            // above is up before that. 300 ms is what the pictures were first seen whole after.)
            if (_reader.ReadMenus().SkillSelect)
                _clock.Sleep(TimeSpan.FromMilliseconds(300), "SkillBinder.OpenLeft");
            return _reader.ReadMenus().SkillSelect;
        }

        _panels.ClosePanels();
        var before = GameScreen.Capture(_window.Handle);
        if (!OpenLeft())
        {
            Log(_logger, $"The left skill is {was}: its selection did not open.");
            return false;
        }

        var icons = FindIcons(before, GameScreen.Capture(_window.Handle), client, leftHalf: true)
            .OrderBy(i => Math.Abs(i.X - button.Item1) + Math.Abs(i.Y - button.Item2)).ToList();
        Log(_logger, $"The left skill is {was}: {icons.Count} icons in its selection, tried in turn for Attack.");
        for (var i = 0; i < icons.Count && i < 24; i++)
        {
            if (i > 0 && !_reader.ReadMenus().SkillSelect && !OpenLeft())
                break;
            var held = _player().LeftSkill;
            _input.AimAt(icons[i]);
            _input.LeftClick();
            // (Until the left skill changed; 400 ms caps an icon that is not a skill.)
            for (var start = Now(); _player().LeftSkill == held && Now() - start < TimeSpan.FromMilliseconds(400);)
                _clock.Sleep(GameFrames.One, "SkillBinder.MakeLeftAttack");
            if (_player().LeftSkill is SkillId.AttackSkill)
            {
                _panels.ClosePanels();
                Log(_logger, $"The left skill is Attack again (the icon at {icons[i]}).");
                return true;
            }
        }

        _panels.ClosePanels();
        Log(_logger, $"Could not make Attack the left skill: it is {_player().LeftSkill}.");
        return false;
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
