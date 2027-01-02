using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// Life filled up from the belt before the character walks on, where monsters that blow up as they die have just taken life off them: a blast
/// comes with the death and cannot be stepped out of, so what carries the character through the next ones is the life they come with. So too before
/// the bodies that an enemy near may blow up (<see cref="BodiesAbout"/>).
/// </summary>
// (Six undead Stygian Dolls in the Durance of Hate took 200 life each of 971: three left 23 %, and the character walked on past a chest at 66 %
// into the next two 9 s later at 80 %, out of the game at 20 %; run4135 02:09:02-02:09:19. The try before it ended in their death the same way,
// 02:05:18, 26 December 2026.)
public sealed class BlastRestInterjection : IInterjection
{
    /// <summary>The life (percent) the character walks on with.</summary>
    public const int LifeToGoOn = 90;

    // How long after a blast its like are still expected on the way.
    private static readonly TimeSpan Lately = TimeSpan.FromSeconds(60);

    // Life that has not risen for so long: no potion is at work, so the next one is drunk, or there is none and the character goes on.
    private static readonly TimeSpan Still = TimeSpan.FromMilliseconds(600);

    // The cap on a rest, three potions' work: what ends it is their life, a monster or an empty belt.
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(25);

    private readonly Func<DateTime> _lastBlast;
    private readonly Func<MainPlayer, bool> _drink;
    private readonly HeartbeatPlayer _player;
    private readonly MonsterQueries _monsters;
    private readonly IWalkState _walk;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;
    private StepScope? _steps;

    // The blast after which a rest found nothing more to drink: not tried again for the same one.
    private DateTime _nothingLeftFor = DateTime.MinValue;

    /// <summary>Rests after the blast <paramref name="lastBlast"/> tells of, with the potions <paramref name="drink"/> drinks.</summary>
    /// <param name="lastBlast">When a blast last took life off the character.</param>
    /// <param name="drink">Drinks a healing potion; false when none is to spare.</param>
    /// <param name="player">The character.</param>
    /// <param name="monsters">The monsters near them.</param>
    /// <param name="walk">The retreat (no rest while retreating).</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="logger">The log lines.</param>
    public BlastRestInterjection(Func<DateTime> lastBlast, Func<MainPlayer, bool> drink, HeartbeatPlayer player, MonsterQueries monsters, IWalkState walk,
        IGameClock clock, ILogger<BlastRestInterjection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(lastBlast);
        ArgumentNullException.ThrowIfNull(drink);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(clock);
        (_lastBlast, _drink, _player, _monsters, _walk, _clock) = (lastBlast, drink, player, monsters, walk, clock);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The step scope its checkpoints are told in; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    /// <summary>No monster within this many subtiles while the character rests.</summary>
    public int Quiet { get; init; } = 25;

    /// <summary>Whether bodies lie about that an enemy may blow up, a good share of their life each (Nihlathak); null: never.</summary>
    // (Past the bodies of Nihlathak's guards at 78 % life, two of them blown up at once: 17 %, and the game left with the hall all but empty; run4672 12:03:14, 2 January 2027.)
    public Func<MainPlayer, bool>? BodiesAbout { get; init; }

    // Nearer than that one is a fight: those who stand and shoot do not keep the character from healing up first.
    private const int QuietAmongBodies = 14;

    // Nothing more to drink before the bodies: the character goes on, and it is not tried again for so long.
    private DateTime _dryUntil = DateTime.MinValue;

    private bool Bodies(MainPlayer player) => Now >= _dryUntil && BodiesAbout?.Invoke(player) == true;

    /// <summary>After the oncoming threats and the buffs, before the loot and the chests: those wait, and lead on to the next monsters.</summary>
    public int Priority => 160;

    private DateTime Now => _clock.Time.GetUtcNow().UtcDateTime;

    /// <inheritdoc/>
    public bool Wants(InterjectionContext context)
    {
        var blast = _lastBlast();
        if (_walk.Retreating)
            return false;
        var player = _player.Player();
        if (!Short(player) || player.Area.IsTown())
            return false;
        return Now - blast <= Lately && blast != _nothingLeftFor && Alone(player, Quiet) || Alone(player, QuietAmongBodies) && Bodies(player);
    }

    /// <inheritdoc/>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        await Steps.MarkAsync("healing up, as more that blow up may come", cancellationToken).ConfigureAwait(false);
        var (me, started) = (_player.Player(), Now);
        var quiet = Bodies(me) ? QuietAmongBodies : Quiet;
        var (area, before, life, rose, dry) = (me.Area, me.LifePercent, LifeOf(me), started, false);
        if (!_drink(me))
            dry = true;
        while (Short(me) && me.Area == area && Alone(me, quiet) && Now - started < Longest)
        {
            if (Now - rose >= Still)
            {
                if (dry || !_drink(me))
                {
                    (_nothingLeftFor, _dryUntil) = (_lastBlast(), Now + Lately);
                    break;
                }

                rose = Now;
            }

            // (A look at their life every other frame of the game: the loop ends on that, a monster or the belt.)
            await _clock.DelayAsync(GameFrames.One * 2, "BlastRest", cancellationToken).ConfigureAwait(false);
            me = _player.Player();
            if (LifeOf(me) > life)
                rose = Now;
            life = LifeOf(me);
        }

        CombatLog.Line(_logger, $"Healed up {(quiet == Quiet ? "after a blast" : "before the bodies that may be blown up")}: life {before}% to {me.LifePercent}% in {(Now - started).TotalSeconds:0.0} s{(Short(me) ? Alone(me, quiet) ? ", nothing more to drink" : ", a monster came" : "")}.");
    }

    private static bool Short(MainPlayer player) => player.LifePercent is > 0 and < LifeToGoOn;

    private static int LifeOf(MainPlayer player) => player.GetStat(StatId.Life) ?? 0;

    private bool Alone(MainPlayer player, int quiet) => !_monsters.Enemies(player.Position, quiet).Any();
}
