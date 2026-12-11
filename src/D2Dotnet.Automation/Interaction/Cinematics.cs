using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Interaction;

// Stage 33 of docs/architecture.md: the cinematics skipped, moved verbatim with their comments from the SampleBot:
// Bot.WaitThroughCinematic (Bot.Travel.cs), the Space presses after Tyrael's portal east (TravelEastQuest.Run, Quests.cs)
// and the end cinematic's Esc (TheEnd.Enter, QuestsAct5.cs). The times are the clock's TimeProvider (the system's in the
// bot, so the same as DateTime.UtcNow).

/// <summary>The game's cinematics (an act's close, the end), skipped while she waits to be where they lead.</summary>
public sealed class Cinematics
{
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
    public bool WaitThroughCinematic(AreaId area, int seconds = 300, Func<bool>? done = null)
    {
        var deadline = Now().AddSeconds(seconds);
        var nextSkip = Now().AddSeconds(2);
        while (Now() < deadline)
        {
            if (_reader.ReadMainPlayer()?.Area == area || done?.Invoke() == true)
                return true;
            if (Now() >= nextSkip && !_reader.ReadMenus().NpcInteract && !_reader.ReadMenus().LoadingScreen)
            {
                _input.PressKey(Space);
                nextSkip = Now().AddSeconds(3);
            }

            _clock.Sleep(TimeSpan.FromMilliseconds(200), "WaitThroughCinematic");
        }

        return _reader.ReadMainPlayer()?.Area == area;
    }

    /// <summary>
    /// The cinematics that play with the area already the next town (through Tyrael's portal east): Space every 2 s for
    /// 14 s skips them (in the game Space only closes panels).
    /// </summary>
    public void SkipArrival()
    {
        // The cinematics play with the area already the next town: Space every 2 s for 14 s skips them (in the
        // game Space only closes panels).
        for (var i = 0; i < 7; i++)
        {
            _clock.Sleep(TimeSpan.FromMilliseconds(2000), "TravelEastQuest.Run");
            if (!_reader.ReadMenus().LoadingScreen)
                _input.PressKey(Space);
        }
    }

    /// <summary>
    /// The end cinematic after Baal's red portal: Esc skips it (only out of the game: in it, Esc opens the menu), until
    /// she is at the character selection or in Harrogath, or <paramref name="limit"/> passes.
    /// </summary>
    public void SkipEnd(TimeSpan limit)
    {
        // The end cinematic: Esc skips it (only out of the game: in it, Esc opens the menu). The portal leads to
        // Harrogath (measured: in town 4 s after the click), or to the character selection.
        var deadline = Now().Add(limit);
        while (Now() < deadline && !_reader.IsInCharacterSelection()
               && !(_reader.IsInGame() && _reader.ReadMainPlayer() is { Area: AreaId.Harrogath }))
        {
            _clock.Sleep(TimeSpan.FromMilliseconds(3000), "TheEnd.Enter");
            if (!_reader.IsInGame())
                _input.PressKey(VirtualKeys.Escape);
        }
    }
}
