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

    // Held in turn: Space first, which skips the films into Harrogath and does nothing in a plain load, then the left mouse button.
    // (The films that close Act 1 and Act 2 took no Space, Enter, Escape or Shift, 210 to 275 s in every run, "Hold any button to skip"
    // standing there. The left button held seemed to end the one into Lut Gholein, run3902 08:58:46, but 22 such holds of 1.5 s, and 23 of
    // Space, did nothing to it in run3949 20:18:52-20:22:20, 23 December 2026: the words stood there from the first press, no ring
    // filling. From the third on they are held longer, to see whether that is what it wants.)

    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;

    /// <summary>Cinematics skipped with <paramref name="input"/>'s keys.</summary>
    /// <param name="reader">Where the character is, the menus, the game or the character selection.</param>
    /// <param name="input">Space, the left mouse button and Escape.</param>
    /// <param name="clock">The waits.</param>
    public Cinematics(GameReader reader, IGameInput input, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _input, _clock) = (reader, input, clock);
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    // How long Space or the button is held to skip: the game's ring under "Hold any button to skip" fills in about a second (seen on the
    // trail); a little over it. A cap the game cannot tell ahead.
    private static readonly TimeSpan HoldToSkip = TimeSpan.FromMilliseconds(1500);

    // Between two holds. (It was 3 s, and the ways into a new act took 10 s, as they do with this: no film played there, the pictures show the
    // game's loading screen all along, which no key shortens; run4125 00:18:29-00:18:43, 26 December 2026.)
    private static readonly TimeSpan BetweenHolds = TimeSpan.FromMilliseconds(500);

    // How long once four holds of that did nothing. (A cap too: what such a film asks for is not known.)
    private static readonly TimeSpan HoldLonger = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Waits to be in <paramref name="area"/>, skipping an act's closing cinematic on the way (Space and the left mouse
    /// button held in turn, half a second apart, while no menu is open: Space only closes panels in the game, Escape would open its menu). The Hell Gate's played
    /// four minutes while the bot tried to walk on.
    /// </summary>
    /// <remarks>Steps with awaited checkpoints (.claude/rules/flow-and-interrupts.md): one at each look, with words when it skips.</remarks>
    public async Task<bool> WaitThroughCinematicAsync(AreaId area, int seconds = 300, Func<bool>? done = null, CancellationToken cancellationToken = default)
    {
        await Steps.MarkAsync(new Checkpoint($"waiting to be in {area}") { Kind = StepKind.Wait }, cancellationToken).ConfigureAwait(false);
        var deadline = Now().AddSeconds(seconds);
        var nextSkip = Now().AddSeconds(2);
        var began = Now();
        var (holds, last, lastAt) = (0, "", began);
        while (Now() < deadline)
        {
            // (There only once the game's loading flag is down: a cinematic that plays after the area has changed keeps it
            // up all along, Meshif's sail to Kurast left their 3 minutes under it with the area already the Docks and no
            // Space pressed, the wait for the area holding on while the flag stayed up, 19 December 2026.)
            var menus = _reader.ReadMenus();
            if (_reader.ReadMainPlayer()?.Area == area && !menus.LoadingScreen || done?.Invoke() == true)
            {
                if (holds > 0)
                {
                    LogOver(Logger, area, (Now() - began).TotalSeconds, holds, last, (Now() - lastAt).TotalSeconds);
                    // (What was held as the film went over into the town the game may take for held on: the character stood in Harrogath with
                    // every move key ignored, 50 s and until a new game; run3883 23:33:40, 22 December 2026, and run3972 01:17:58, 24 December.)
                    (_input as IButtonHold)?.LetGoOfHeld();
                }

                return true;
            }

            // (Space under the loading flag too: in a load it does nothing, in such a cinematic it is the only way on.)
            if (Now() >= nextSkip && !menus.NpcInteract)
            {
                await Steps.MarkAsync("skipping the cinematic", cancellationToken).ConfigureAwait(false);
                // (Held: the act's cinematics in this version skip only for a held key, "Hold any button to skip"; a press every
                // 3 s let the Act 5 one play five minutes, Harrogath, 19 December 2026.)
                var button = holds % 2 == 1;
                var length = holds < 4 ? HoldToSkip : HoldLonger;
                if (button && _input is IButtonHold buttons)
                    buttons.HoldLeft(length);
                else if (button)
                    _input.LeftClick();
                else if (_input is IKeyHold keys)
                    keys.HoldKey(Space, length);
                else
                    _input.PressKey(Space);
                (holds, last, lastAt) = (holds + 1, button ? "the left mouse button" : "Space", Now());
                nextSkip = Now() + BetweenHolds;
            }

            // (Looked at once a frame of the game: it was every 200 ms, as much later on arrival.)
            await _clock.DelayAsync(GameFrames.One, "WaitThroughCinematic", cancellationToken: cancellationToken).ConfigureAwait(false);
            await Steps.MarkAsync(new Checkpoint(""), cancellationToken).ConfigureAwait(false);
        }

        return _reader.ReadMainPlayer()?.Area == area && !_reader.ReadMenus().LoadingScreen;
    }

    /// <summary>
    /// The cinematics that play with the area already the next town (through Tyrael's portal east): skipped the same way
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

    [LoggerMessage(Level = LogLevel.Information, Message = "The film before {Area} was over after {Seconds:F0} s: {Holds} holds in it, {Key} the last, let go {Ago:F1} s before.")]
    private static partial void LogOver(ILogger logger, AreaId area, double seconds, int holds, string key, double ago);

    // The checkpoints' scope: the runner's (the one of dependency injection).
}
