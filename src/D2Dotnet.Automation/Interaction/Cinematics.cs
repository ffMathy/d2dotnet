using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Interaction;

// Stage 33 of the architecture's migration: the cinematics skipped, moved verbatim with their comments from the SampleBot:
// Bot.WaitThroughCinematic (Bot.Travel.cs), the Space presses after Tyrael's portal east (TravelEastQuest.Run, Quests.cs)
// and the end cinematic's Esc (TheEnd.Enter, QuestsAct5.cs). The times are the clock's TimeProvider (the system's in the
// bot, so the same as DateTime.UtcNow).

/// <summary>The game's cinematics (an act's close, the end), skipped while the character waits to be where they lead.</summary>
public sealed partial class Cinematics : ICinematics
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    /// <summary>Where a cinematic's end is told, with the keys held in it.</summary>
    public ILogger Logger { get; init; } = NullLogger.Instance;

    private const int Space = 0x20;

    // The keys held, one after the other, once Space has been held this often for nothing. (Space alone: the films into
    // Harrogath skip for it, 13 to 32 s in every run; those that close Act 1 and Act 2 never did, 210 and 275 s in all of
    // run3675, run3699, run3735, run3814, run3817 and run3853, "Hold any button to skip" standing there from the first press
    // on; Enter and Escape did not either, 273 s, run3863 18:08:48. Shift is told to the game however it asks (the input hook),
    // the others by messages alone. Which button they take is not known: each is tried, and the line at the end tells which was held last.)
    private const int SpacesFirst = 3;
    private static readonly IReadOnlyList<int> OtherKeys = [VirtualKeys.Shift, VirtualKeys.Return, VirtualKeys.Escape, Space];

    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;

    /// <summary>Cinematics skipped with <paramref name="input"/>'s keys.</summary>
    /// <param name="reader">Where the character is, the menus, the game or the character selection.</param>
    /// <param name="input">Space and Escape.</param>
    /// <param name="clock">The waits.</param>
    public Cinematics(GameReader reader, IGameInput input, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _input, _clock) = (reader, input, clock);
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    // How long Space is held to skip: the game's ring under "Hold any button to skip" fills in about a second (seen on the
    // trail); a little over it. A cap the game cannot tell ahead.
    private static readonly TimeSpan HoldToSkip = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// Waits to be in <paramref name="area"/>, skipping an act's closing cinematic on the way (Space every 3 seconds
    /// while no menu is open: Space only closes panels in the game, Escape would open its menu). The Hell Gate's played
    /// four minutes while the bot tried to walk on.
    /// </summary>
    /// <remarks>Steps with awaited checkpoints (.claude/rules/flow-and-interrupts.md): one at each look, with words when it skips.</remarks>
    public async Task<bool> WaitThroughCinematicAsync(AreaId area, int seconds = 300, Func<bool>? done = null, CancellationToken cancellationToken = default)
    {
        await Steps.MarkAsync(new Checkpoint($"waiting to be in {area}") { Kind = StepKind.Wait }, cancellationToken).ConfigureAwait(false);
        var deadline = Now().AddSeconds(seconds);
        var nextSkip = Now().AddSeconds(2);
        var began = Now();
        var (holds, lastKey, lastAt) = (0, 0, began);
        while (Now() < deadline)
        {
            // (There only once the game's loading flag is down: a cinematic that plays after the area has changed keeps it
            // up all along, Meshif's sail to Kurast left their 3 minutes under it with the area already the Docks and no
            // Space pressed, the wait for the area holding on while the flag stayed up, 19 December 2026.)
            var menus = _reader.ReadMenus();
            if (_reader.ReadMainPlayer()?.Area == area && !menus.LoadingScreen || done?.Invoke() == true)
            {
                if (holds > 0)
                    LogOver(Logger, area, (Now() - began).TotalSeconds, holds, NameOf(lastKey), (Now() - lastAt).TotalSeconds);
                return true;
            }

            // (Space under the loading flag too: in a load it does nothing, in such a cinematic it is the only way on.)
            if (Now() >= nextSkip && !menus.NpcInteract)
            {
                await Steps.MarkAsync("skipping the cinematic", cancellationToken).ConfigureAwait(false);
                // (Held: the act's cinematics in this version skip only for a held key, "Hold any button to skip"; a press every
                // 3 s let the Act 5 one play five minutes, Harrogath, 19 December 2026.)
                // (Escape only under the loading flag, up all through such a film: in the game it would open the menu.)
                var key = holds < SpacesFirst ? Space : OtherKeys[(holds - SpacesFirst) % OtherKeys.Count];
                if (key == VirtualKeys.Escape && !menus.LoadingScreen)
                    key = Space;
                if (_input is IKeyHold hold)
                    hold.HoldKey(key, HoldToSkip);
                else
                    _input.PressKey(key);
                (holds, lastKey, lastAt) = (holds + 1, key, Now());
                nextSkip = Now().AddSeconds(3);
            }

            // (Looked at once a frame of the game: it was every 200 ms, as much later on arrival.)
            await _clock.DelayAsync(GameFrames.One, "WaitThroughCinematic", cancellationToken: cancellationToken).ConfigureAwait(false);
            await Steps.MarkAsync(new Checkpoint(""), cancellationToken).ConfigureAwait(false);
        }

        return _reader.ReadMainPlayer()?.Area == area && !_reader.ReadMenus().LoadingScreen;
    }

    /// <summary>
    /// The cinematics that play with the area already the next town (through Tyrael's portal east): skipped with Space
    /// until the game's loading flag, up all through them, goes down.
    /// </summary>
    public async Task SkipArrivalAsync(CancellationToken cancellationToken = default)
    {
        if (_reader.ReadMainPlayer()?.Area is { } here and not AreaId.None)
            await WaitThroughCinematicAsync(here, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The end cinematic after Baal's red portal: Esc skips it (only out of the game: in it, Esc opens the menu), until
    /// the character is at the character selection or in Harrogath, or <paramref name="limit"/> passes.
    /// </summary>
    public async Task SkipEndAsync(TimeSpan limit, CancellationToken cancellationToken = default)
    {
        await Steps.MarkAsync("skipping the end cinematic", cancellationToken).ConfigureAwait(false);
        // The end cinematic: Esc skips it (only out of the game: in it, Esc opens the menu). The portal leads to
        // Harrogath (measured: in town 4 s after the click), or to the character selection.
        bool Over() => _reader.IsInCharacterSelection() || (_reader.IsInGame() && _reader.ReadMainPlayer() is { Area: AreaId.Harrogath });
        var deadline = Now().Add(limit);
        while (Now() < deadline && !Over())
        {
            // (Until it is over, an Esc every 3 s meanwhile: before, the 3 s were waited out even when it ended at once.)
            if (await _clock.UntilAsync(Over, TimeSpan.FromSeconds(3), "TheEnd.Enter", cancellationToken).ConfigureAwait(false))
                break;
            await Steps.MarkAsync(new Checkpoint(""), cancellationToken).ConfigureAwait(false);
            if (!_reader.IsInGame())
                _input.PressKey(VirtualKeys.Escape);
        }
    }

    private static string NameOf(int key) => key switch { Space => "Space", VirtualKeys.Return => "Enter", VirtualKeys.Escape => "Escape", VirtualKeys.Shift => "Shift", _ => $"0x{key:X}" };

    [LoggerMessage(Level = LogLevel.Information, Message = "The film before {Area} was over after {Seconds:F0} s: {Holds} keys held in it, {Key} the last, let go {Ago:F1} s before.")]
    private static partial void LogOver(ILogger logger, AreaId area, double seconds, int holds, string key, double ago);

    // The checkpoints' scope: the runner's (the one of dependency injection).
}
