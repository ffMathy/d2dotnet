using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A summon that shields (<see cref="SummonSpec.Shields"/>) cast right beside the boss fought whenever none of it stands there: the boss
/// strikes at it, not at the character. The game keeps one, so the one left behind comes with the cast. In a pack without a boss
/// it is cast at the nearest of them as soon as none stands by the character.
/// </summary>
// (Osmund's Clay Golem stood with Andariel's guards, alive and out of sight, while Andariel came for the character: 84 % of their life to
// 51 % in 5 s, four casts thrown and driven to town; run3902 08:48:49-08:48:57, 23 December 2026. The guide: "Summon Clay Golems close to
// dangerous enemies to act as a meat shield", and against act bosses one next to them again and again;
// maxroll.gg/d2/guides/necromancer-leveling, read 23 December 2026. skills.txt: petmax 1, no delay.)
// (The pack: the golem fell in the Great Marsh and none was cast for 28 s, the target a minion each time, eleven round them, 94 % to 36 % of
// their life in 2 s; run3916 12:52:38-12:53:06, 23 December 2026.)
public sealed class SummonAtTheBoss : IFightTactic
{
    private readonly GameReader _reader;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly ICharacterProfileProvider _profiles;
    private readonly TimeProvider _time;
    private readonly StepScope _steps;
    private readonly ILogger _logger;
    private DateTimeOffset _last = DateTimeOffset.MinValue;

    /// <summary>The least time between two casts: a cap on the cast itself and the summon's rising, before which it is not read beside the boss.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    /// <summary>How near the boss (subtiles) a summon holds it.</summary>
    public const int Beside = 6;

    /// <summary>How many monsters within <see cref="Near"/> of the character make a pack to hold.</summary>
    internal const int Pack = 3;

    /// <summary>How near the character (subtiles) a pack's monsters count, and a summon draws them.</summary>
    internal const int Near = 10;

    /// <summary>Casts the summon through <paramref name="cast"/>.</summary>
    /// <param name="reader">The summons standing.</param>
    /// <param name="mana">Whether the mana is there.</param>
    /// <param name="cast">The cast.</param>
    /// <param name="profiles">Which summons shield.</param>
    /// <param name="clock">The time of the last cast.</param>
    /// <param name="steps">The step told.</param>
    /// <param name="logger">The log lines.</param>
    public SummonAtTheBoss(GameReader reader, SkillMana mana, SkillCast cast, ICharacterProfileProvider profiles, IGameClock clock, StepScope steps, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(steps);
        (_reader, _mana, _cast, _profiles, _time, _steps) = (reader, mana, cast, profiles, clock.Time, steps);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    // (Before the walk away from a boss: with the summon in its face the walk is one the boss does not follow.)
    public int Order => 580;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!IsBoss(context.Target))
            return await HoldThePackAsync(context, cancellationToken).ConfigureAwait(false) ? TacticResult.Handled : TacticResult.Pass;
        return context.Player.Position.DistanceTo(context.Target.Position) <= context.Reach
               && await HoldAsync(context.Player, context.Target, context.Grid, context.Session.Said, cancellationToken).ConfigureAwait(false)
            ? TacticResult.Handled : TacticResult.Pass;
    }

    /// <summary>
    /// Casts the summon beside <paramref name="boss"/> when none stands there; false when none is cast. Also the first thing done on
    /// coming out of a portal beside a boss, and before one is opened there.
    /// </summary>
    /// <param name="player">The character.</param>
    /// <param name="boss">The boss to hold.</param>
    /// <param name="grid">The level's grid where the character stands.</param>
    /// <param name="said">The boss, as a player says it.</param>
    /// <param name="cancellationToken">Ends the cast early.</param>
    public async Task<bool> HoldAsync(MainPlayer player, Monster boss, Maps.MapGrid grid, string said, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(boss);
        ArgumentNullException.ThrowIfNull(grid);
        return IsBoss(boss) && await CastBesideAsync(player, boss, grid, said, boss.Position, Beside, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsBoss(Monster monster) => monster.Type is MonsterType.Unique or MonsterType.SuperUnique;

    private async Task<bool> HoldThePackAsync(FightContext context, CancellationToken cancellationToken)
    {
        var me = context.Player.Position;
        var near = _reader.ReadMonsters().Where(m => m.IsEnemy && m.Position.DistanceTo(me) <= Near).OrderBy(m => m.Position.DistanceTo(me)).ToList();
        return near.Count >= Pack
            && await CastBesideAsync(context.Player, near[0], context.Grid, NameWords.Of(near[0].Class.ToString()), me, Near, cancellationToken).ConfigureAwait(false);
    }

    // Beside the foe, unless a summon stands within (range) of (held).
    private async Task<bool> CastBesideAsync(MainPlayer player, Monster foe, Maps.MapGrid grid, string said, Point held, int range, CancellationToken cancellationToken)
    {
        if (_profiles.For(player).Summons.FirstOrDefault(s => s.Shields && player.Level >= s.From)?.AsLearned(player) is not { } shield
            || _time.GetUtcNow() - _last < Every
            || !_mana.CanCast(player, shield.Skill) || !_cast.CanSelect(player, shield.Skill)
            || _reader.ReadMonsters().Any(m => m.IsPet && shield.Units.Contains(m.Class) && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(held) <= range)
            || !grid.IsLineClear(player.Position, foe.Position))
            return false;
        _last = _time.GetUtcNow();
        var name = SkillWords.Of(shield.Skill);
        await _steps.MarkAsync($"casting {name} beside {said}", cancellationToken).ConfigureAwait(false);
        if (!await _cast.AtSpotAsync(player, SpotBeside(grid, player.Position, foe.Position), shield.Skill, "SummonAtTheBoss", cancellationToken).ConfigureAwait(false))
            return false;
        CombatLog.Line(_logger, $"{name} cast beside {foe.Class}, to hold {(IsBoss(foe) ? "it" : "the pack")}.");
        return true;
    }

    // Two subtiles from the boss on the character's side, between the two; where no ground is, at its feet.
    private static Point SpotBeside(Maps.MapGrid grid, Point me, Point boss)
    {
        var between = new Point(boss.X + 2 * Math.Sign(me.X - boss.X), boss.Y + 2 * Math.Sign(me.Y - boss.Y));
        return grid.IsWalkable(between) ? between : boss;
    }
}
