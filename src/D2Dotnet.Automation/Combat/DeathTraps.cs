using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// The trap that blows up the dead (the profile's <see cref="ImmunityFallback.AtCorpse"/>, where that is a trap: the Assassin's Death Sentry), laid by a corpse with living monsters
/// round it: beside their other traps in a fight, and by the monsters those do not hurt.
/// </summary>
// (Maxroll's Lightning Sentry Assassin, read 29 December 2026: five Lightning Sentries at one spot, then, "as soon as the first 1-2 enemies are dead", one or two Death Sentries;
// each blast is 40 to 80 % of the dead one's life, half of it fire and half physical, and does not grow with points. Icy Veins has four of the one to one of the other.)
// (Not one laid in eight runs of Kessra's in Hell, 9 points in it: the fight's answer to an immune asks for a fight with it, and those are left to the mercenary. Three Scarabs, immune to
// lightning, at the Maggot Lair's door for four minutes; run4422 11:29:20-11:33:22, 29 December 2026.)
public sealed class DeathTraps
{
    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;
    private readonly IPlayerGrid _grid;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly TimeProvider _time;
    private readonly ICharacterProfileProvider _profiles;
    private readonly StepScope _steps;
    private readonly ILogger _logger;

    // The dead a trap was laid by: it shoots five times, and a corpse blown up lies there still. In the level the character is in.
    private readonly HashSet<UnitId> _used = [];
    private AreaId _usedIn;

    // Where the last was thrown and when: counted as standing until it lands.
    private (DateTimeOffset At, Point Spot)? _thrown;
    private static readonly TimeSpan Landing = TimeSpan.FromSeconds(1);

    // The most that stand round the character at once: each takes one of the game's five traps from those that shoot on their own.
    private const int Most = 2;

    // How many of the dead one blows up before it is spent (skills.txt: Death Sentry shoots five times).
    private const int Shots = 5;

    /// <summary>Lays them through <paramref name="cast"/>.</summary>
    /// <param name="reader">The dead, and the traps standing.</param>
    /// <param name="monsters">The living round a corpse.</param>
    /// <param name="grid">The walls a trap does not see through.</param>
    /// <param name="mana">Whether the character has the skill's mana.</param>
    /// <param name="cast">The cast at the spot.</param>
    /// <param name="time">The time a trap thrown has had to land.</param>
    /// <param name="profiles">Their trap and how far they throw it.</param>
    /// <param name="steps">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    public DeathTraps(GameReader reader, MonsterQueries monsters, IPlayerGrid grid, SkillMana mana, SkillCast cast, TimeProvider time, ICharacterProfileProvider profiles,
        StepScope steps, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(steps);
        (_reader, _monsters, _grid, _mana, _cast, _time, _profiles, _steps) = (reader, monsters, grid, mana, cast, time, profiles, steps);
        _logger = logger ?? NullLogger.Instance;
    }

    // Those round the dead as the last was laid, and their life then: what the blasts took is told once they have gone off.
    private (DateTimeOffset At, IReadOnlyDictionary<UnitId, int> Lives)? _blast;
    private static readonly TimeSpan BlastsOver = TimeSpan.FromSeconds(3);

    // A monster's mode while its death is played.
    private const uint Falling = 0;

    // When it was last told why none is laid.
    private DateTimeOffset _toldNone;

    private void TellTheBlast(MainPlayer player)
    {
        if (_blast is not { } blast || _time.GetUtcNow() - blast.At < BlastsOver)
            return;
        _blast = null;
        var now = _monsters.Enemies(player.Position, 80).ToDictionary(m => m.Id, m => m.LifePercent ?? 100);
        var dead = _reader.ReadCorpses().Select(c => c.Id).ToHashSet();
        CombatLog.Line(_logger, $"The blasts of the dead: {string.Join(", ", blast.Lives.Select(l => $"{l.Value}% to {(dead.Contains(l.Key) ? "dead" : now.TryGetValue(l.Key, out var left) ? $"{left}%" : "out of sight")}"))} "
            + $"in {(_time.GetUtcNow() - blast.At).TotalSeconds:F1} s.");
    }

    // The one the dead are kept for, whom nothing but their blasts hurts: none is laid by dead that lie away from it (null: whoever stands about them).
    internal UnitId? KeptFor { get; set; }

    /// <summary>A new game: its unit ids are other dead.</summary>
    public void ForgetGame()
    {
        _blast = null;
        _used.Clear();
        _thrown = null;
        KeptFor = null;
    }

    /// <summary>
    /// The radius of the blast of a corpse at <paramref name="level"/> (subtiles): skills.txt's "mon death sentry", half of 10 and 1 more a level.
    /// </summary>
    /// <param name="level">The trap's level, gear included.</param>
    public static double Radius(int level) => 5 + 0.5 * (Math.Max(1, level) - 1);

    /// <summary>Lays one by the dead with the most of the living round them; false when there are none, one stands by them already, or the character has no such trap or not its mana.</summary>
    /// <param name="player">The character.</param>
    /// <param name="cancellationToken">Ends the cast early.</param>
    public ValueTask<bool> LayAsync(MainPlayer player, CancellationToken cancellationToken = default) => LayAsync(player, null, cancellationToken);

    // One by the dead that lie beside this one, whoever else stands about others.
    internal ValueTask<bool> LayBesideAsync(MainPlayer player, UnitId beside, CancellationToken cancellationToken) => LayAsync(player, beside, cancellationToken);

    // Where the dead lie that no trap was laid by yet.
    internal IReadOnlyList<Point> Unused(MainPlayer player)
    {
        InThisLevel(player);
        return [.. Dead().Select(c => c.Position)];
    }

    // (One still falling too: the trap flies, stands for five blasts and takes them as they lie. The spell that blows up a corpse needs it lying first.)
    private IEnumerable<Monster> Dead() =>
        _reader.ReadCorpses().Where(c => c.Mode is Falling or CorpseExplosionFollowUp.DeadMode && !c.IsPet && !c.IsMercenary && !_used.Contains(c.Id));

    private void InThisLevel(MainPlayer player)
    {
        if (player.Area != _usedIn)
        {
            ForgetGame();
            _usedIn = player.Area;
        }

        // (One raised since is a new corpse when it dies again, as for the spell.)
        if (_used.Count > 0)
            _used.ExceptWith(_monsters.Enemies(player.Position, CorpseExplosionFollowUp.Raised).Select(m => m.Id));
    }

    private async ValueTask<bool> LayAsync(MainPlayer player, UnitId? beside, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(player);
        beside ??= KeptFor;
        var profile = _profiles.For(player);
        if (profile.Immunity.AtCorpse is not { } trap || !TrapPlacement.IsTrap(trap) || !player.Skills.TryGetValue(trap, out var points) || points.Learned <= 0)
            return false;
        InThisLevel(player);
        TellTheBlast(player);
        var dead = Dead().ToList();
        if (dead.Count == 0 || !_mana.CanCast(player, trap, false) || !_cast.CanSelect(player, trap))
            return false;
        var now = _time.GetUtcNow();
        var (range, reach, radius) = (profile.Style.CastRange, TrapPlacement.Reach(_reader.Database, trap), Radius(_mana.LevelOf(player, trap)));
        var standing = _reader.ReadTraps().Where(t => t.Class == TrapPlacement.Units[trap]).Select(t => t.Position).ToList();
        if (_thrown is { } thrown && now - thrown.At < Landing)
            standing.Add(thrown.Spot);
        if (standing.Count(t => t.DistanceTo(player.Position) <= range + reach) >= Most)
            return false;
        var living = _monsters.Enemies(player.Position, range + (int)Math.Ceiling(reach + radius)).Where(m => beside is not { } one || m.Id == one).ToList();
        if (Spot(player.Position, [.. dead.Select(c => c.Position)], [.. living.Select(m => m.Position)], standing, _grid.GridHere(), range, reach, radius) is not { } pick)
        {
            if (now - _toldNone >= BlastsOver && !standing.Any(t => t.DistanceTo(player.Position) <= range + reach) && dead.Any(c => living.Any(m => m.Position.DistanceTo(c.Position) <= radius)))
            {
                _toldNone = now;
                CombatLog.Line(_logger, $"No {SkillWords.Of(trap)} by the dead: {dead.Count} lie {string.Join(", ", dead.Take(4).Select(c => $"{c.Position.DistanceTo(player.Position):F0} off with {living.Count(m => m.Position.DistanceTo(c.Position) <= radius)} round them"))}; "
                    + $"thrown {range} far, it sees {reach}, {standing.Count} standing.");
            }

            return false;
        }

        await _steps.MarkAsync($"laying a {SkillWords.Of(trap)} by the dead, {pick.Caught} monster{(pick.Caught == 1 ? "" : "s")} round them", cancellationToken).ConfigureAwait(false);
        if (!await _cast.AtSpotAsync(player, pick.At, trap, "DeathTraps", cancellationToken: cancellationToken).ConfigureAwait(false))
            return false;
        _thrown = (now, pick.At);
        _blast ??= (now, living.Where(m => dead.Any(c => c.Position.DistanceTo(pick.At) <= reach && c.Position.DistanceTo(m.Position) <= radius)).Take(12)
            .ToDictionary(m => m.Id, m => m.LifePercent ?? 100));
        // (Five of them, those beside the living first: the rest lie there for the next.)
        _used.UnionWith(dead.Where(c => c.Position.DistanceTo(pick.At) <= reach).OrderBy(c => living.Any(m => m.Position.DistanceTo(c.Position) <= radius) ? 0 : 1)
            .ThenBy(c => c.Position.DistanceTo(pick.At)).Take(Shots).Select(c => c.Id));
        CombatLog.Line(_logger, $"A {SkillWords.Of(trap)} laid by the dead: {pick.Caught} monsters within {radius:F0} of the one blown up first, {dead.Count} dead about.");
        return true;
    }

    /// <summary>Where one goes: by the corpse with the most of <paramref name="living"/> within its blast, of those none of <paramref name="standing"/> sees; null when there is none.</summary>
    /// <param name="character">Where the character stands.</param>
    /// <param name="dead">Where the dead lie.</param>
    /// <param name="living">Where the living monsters stand.</param>
    /// <param name="standing">Where such traps stand already.</param>
    /// <param name="grid">The level's grid.</param>
    /// <param name="range">How far the character throws one.</param>
    /// <param name="reach">How far one sees.</param>
    /// <param name="radius">The blast's radius.</param>
    internal static (Point At, int Caught)? Spot(Point character, IReadOnlyList<Point> dead, IReadOnlyList<Point> living, IReadOnlyList<Point> standing, MapGrid grid, int range,
        int reach, double radius)
    {
        foreach (var (corpse, caught) in dead.Select(c => (c, Caught: living.Count(m => m.DistanceTo(c) <= radius))).Where(c => c.Caught > 0)
                     .OrderByDescending(c => c.Caught).ThenBy(c => c.c.DistanceTo(character)))
        {
            if (!standing.Any(t => t.DistanceTo(corpse) <= reach && grid.IsLineClear(t, corpse)) && TrapPlacement.Spot(character, corpse, grid, range, reach) is { } at)
                return (at, caught);
        }

        return null;
    }
}
