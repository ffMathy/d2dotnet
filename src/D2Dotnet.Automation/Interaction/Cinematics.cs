using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Interaction;

// Stage 33 of docs/architecture.md: the cinematics skipped, moved verbatim with their comments from the SampleBot:
// Bot.WaitThroughCinematic (Bot.Travel.cs), the Space presses after Tyrael's portal east (TravelEastQuest.Run, Quests.cs)
// and the end cinematic's Esc (TheEnd.Enter, QuestsAct5.cs). The times are the clock's TimeProvider (the system's in the
// bot, so the same as DateTime.UtcNow).

/// <summary>The game's cinematics (an act's close, the end), skipped while she waits to be where they lead.</summary>
public sealed class Cinematics : ICinematics
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (docs/architecture/supervisor.md 7.4). Left unset, one of
    /// its own.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private const int Space = 0x20;

    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;

    /// <summary>Cinematics skipped with <paramref name="input"/>'s keys.</summary>
    /// <param name="reader">Where she is, the menus, the game or the character selection.</param>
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

    /// <summary>
    /// Waits to be in <paramref name="area"/>, skipping an act's closing cinematic on the way (Space every 3 seconds
    /// while no menu is open: Space only closes panels in the game, Escape would open its menu). The Hell Gate's played
    /// four minutes while the bot tried to walk on.
    /// </summary>
    public async Task<bool> WaitThroughCinematicAsync(AreaId area, int seconds = 300, Func<bool>? done = null, CancellationToken cancellationToken = default)
    {
        var arrived = new StrongBox<bool>();
        await Runner.RunAsync(WaitThroughCinematic(area, arrived, seconds, done), cancellationToken: cancellationToken).ConfigureAwait(false);
        return arrived.Value;
    }

    // (Run to its end: nobody reads the marks of these waits but those who run them as routines.)

    /// <summary>
    /// <see cref="WaitThroughCinematicAsync"/> as a routine: a mark at each look (once a frame of the game), with words
    /// when the cinematic is skipped; <paramref name="arrived"/> is true at its end when she is in <paramref name="area"/>.
    /// </summary>
    /// <param name="area">Where the cinematic leads.</param>
    /// <param name="arrived">Set when she is there (or <paramref name="done"/> came).</param>
    /// <param name="seconds">How long at most.</param>
    /// <param name="done">Another end than the area.</param>
    public Routine WaitThroughCinematic(AreaId area, StrongBox<bool> arrived, int seconds = 300, Func<bool>? done = null)
    {
        ArgumentNullException.ThrowIfNull(arrived);
        return cancellationToken => WaitThroughCinematicCore(area, arrived, seconds, done, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> WaitThroughCinematicCore(AreaId area, StrongBox<bool> arrived, int seconds, Func<bool>? done,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new RoutineMark($"waiting to be in {area}");
        var deadline = Now().AddSeconds(seconds);
        var nextSkip = Now().AddSeconds(2);
        while (Now() < deadline)
        {
            if (_reader.ReadMainPlayer()?.Area == area || done?.Invoke() == true)
            {
                arrived.Value = true;
                yield break;
            }

            if (Now() >= nextSkip && !_reader.ReadMenus().NpcInteract && !_reader.ReadMenus().LoadingScreen)
            {
                yield return new RoutineMark("skipping the cinematic");
                _input.PressKey(Space);
                nextSkip = Now().AddSeconds(3);
            }

            // (Looked at once a frame of the game: it was every 200 ms, as much later on arrival.)
            await _clock.DelayAsync(GameFrames.One, "WaitThroughCinematic", cancellationToken: cancellationToken).ConfigureAwait(false);
            yield return new RoutineMark("");
        }

        arrived.Value = _reader.ReadMainPlayer()?.Area == area;
    }

    /// <summary>
    /// The cinematics that play with the area already the next town (through Tyrael's portal east): Space every 2 s for
    /// 14 s skips them (in the game Space only closes panels).
    /// </summary>
    public Task SkipArrivalAsync(CancellationToken cancellationToken = default) =>
        Runner.RunAsync(SkipArrival(), cancellationToken: cancellationToken);

    /// <summary><see cref="SkipArrivalAsync"/> as a routine: a mark at each of its Space presses.</summary>
    public Routine SkipArrival() => SkipArrivalCore;

    private async IAsyncEnumerable<RoutineMark> SkipArrivalCore([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // The cinematics play with the area already the next town: Space every 2 s for 14 s skips them (in the
        // game Space only closes panels).
        // (Kept: nothing the reader has was found to tell a cinematic playing from her standing in town; the 14 s are the
        // longest of them. A thing to find in memory, then wait for.)
        for (var i = 0; i < 7; i++)
        {
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(2000), "TravelEastQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
            yield return new RoutineMark("skipping the cinematic");
            if (!_reader.ReadMenus().LoadingScreen)
                _input.PressKey(Space);
        }
    }

    /// <summary>
    /// The end cinematic after Baal's red portal: Esc skips it (only out of the game: in it, Esc opens the menu), until
    /// she is at the character selection or in Harrogath, or <paramref name="limit"/> passes.
    /// </summary>
    public Task SkipEndAsync(TimeSpan limit, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(SkipEnd(limit), cancellationToken: cancellationToken);

    /// <summary><see cref="SkipEndAsync"/> as a routine: a mark before each look and each Esc.</summary>
    /// <param name="limit">How long at most.</param>
    public Routine SkipEnd(TimeSpan limit) => cancellationToken => SkipEndCore(limit, cancellationToken);

    private async IAsyncEnumerable<RoutineMark> SkipEndCore(TimeSpan limit, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new RoutineMark("skipping the end cinematic");
        // The end cinematic: Esc skips it (only out of the game: in it, Esc opens the menu). The portal leads to
        // Harrogath (measured: in town 4 s after the click), or to the character selection.
        bool Over() => _reader.IsInCharacterSelection() || (_reader.IsInGame() && _reader.ReadMainPlayer() is { Area: AreaId.Harrogath });
        var deadline = Now().Add(limit);
        while (Now() < deadline && !Over())
        {
            // (Until it is over, an Esc every 3 s meanwhile: before, the 3 s were waited out even when it ended at once.)
            if (await _clock.UntilAsync(Over, TimeSpan.FromSeconds(3), "TheEnd.Enter", cancellationToken).ConfigureAwait(false))
                break;
            yield return new RoutineMark("");
            if (!_reader.IsInGame())
                _input.PressKey(VirtualKeys.Escape);
        }
    }
}
