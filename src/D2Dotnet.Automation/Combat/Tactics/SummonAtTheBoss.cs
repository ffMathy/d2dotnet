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
/// strikes at it, not at the character. Of several bosses, those near the character. The game keeps one, so the one left behind comes with the cast. In a pack without a boss
/// it is cast at the nearest of them as soon as none stands by the character. Also one worth an attack's time (<see cref="SummonSpec.InFight"/>), beside the character
/// once it has died.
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
    private DateTimeOffset _last = DateTimeOffset.MinValue, _calledAgain = DateTimeOffset.MinValue;

    /// <summary>The least time between two casts: a cap on the cast itself and the summon's rising, before which it is not read beside the boss.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    // How long the attacks owed between two summons are waited for: with none to be made (a target out of reach) the character is not kept from a summon for good.
    internal static readonly TimeSpan AgainAfter = TimeSpan.FromSeconds(8);

    // A summon with no arm to it is not called again with the character's life below this, when each moment goes to the blow or the way out.
    // (Else as soon as it is gone and the attacks between are made: the game keeps the share of their life as the whole of it changes, so an Oak Sage back is worth some
    // seventy in the hundred of the life there is, more than any potion. Eight seconds from the last call it was, the spirit dead for the last 1.6 s of them among five Venom
    // Lords, the bear and the armour cast in its place, and two blows took half of what was left; run4400 03:46:25, 29 December 2026.)
    private const int Low = 40;

    // The attacks made in a fight between two summons cast in it, while the character has the time to make them.
    // (A bear cast at 49:09, :14, :17 and :23 and the Oak Sage at :04, :13 and :22, each struck down at once by the High Council, and not one attack
    // in the 15.9 s; run4357, 28 December 2026. What the council dies of is the attacks.)
    private const int AttacksBetween = 2;
    private (FightSession Fight, int Attacks)? _summonedIn;

    private bool AttacksAreDue(FightSession fight) =>
        _summonedIn is { } at && ReferenceEquals(at.Fight, fight) && fight.Attacks < at.Attacks + AttacksBetween
        && _time.GetUtcNow() - (_last > _calledAgain ? _last : _calledAgain) < AgainAfter;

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
        if (AttacksAreDue(context.Session))
            return TacticResult.Pass;
        var attacks = context.Session.Attacks;
        var result = await SummonAsync(context, cancellationToken).ConfigureAwait(false);
        if (result.Verdict == TacticVerdict.Handled)
            _summonedIn = (context.Session, attacks);
        return result;
    }

    private async ValueTask<TacticResult> SummonAsync(FightContext context, CancellationToken cancellationToken)
    {
        if (await CallAgainAsync(context, cancellationToken).ConfigureAwait(false))
            return TacticResult.Handled;
        if (!IsBoss(context.Target))
            return await HoldThePackAsync(context, cancellationToken).ConfigureAwait(false) ? TacticResult.Handled : TacticResult.Pass;
        var pressing = Pressing(_reader, context, IsBoss);
        // (One of them held is enough: the summon is not moved to and fro between two.)
        if (pressing.Count > 1 && pressing.Any(b => ShieldStands(context.Player, b.Position, Beside)))
            return TacticResult.Pass;
        var held = pressing[0];
        return context.Player.Position.DistanceTo(held.Position) <= context.Reach
               && await HoldAsync(context.Player, held, context.Grid, held.Id == context.Target.Id ? context.Session.Said : NameWords.Of(held.Class.ToString()), cancellationToken).ConfigureAwait(false)
            ? TacticResult.Handled : TacticResult.Pass;
    }

    /// <summary>
    /// The bosses to hold and to curse, the one that matters most first: with several about, those near the character, who strike them,
    /// not the one shot at from afar; an act's boss itself, whoever else is there; with none near, the one fought.
    /// </summary>
    // (The Ancients: the golem and Iron Maiden went to Korlic, 14 to 20 off, while Talic and Madawc took 2,009 life in 31 s from Osmund
    // from nearby; driven out twice, run4116 22:16:49-22:18:44, 25 December 2026.)
    internal static IReadOnlyList<Monster> Pressing(GameReader reader, FightContext context, Func<Monster, bool> boss)
    {
        var (me, target) = (context.Player.Position, context.Target);
        if (Survival.DefaultSurvivalPolicy.ActBosses.Contains(target.Class))
            return [target];
        var near = reader.ReadMonsters().Where(m => m.IsEnemy && boss(m) && m.Position.DistanceTo(me) <= Near).OrderBy(m => m.Position.DistanceTo(me)).ToList();
        return near.Count > 0 ? near : [target];
    }

    private bool ShieldStands(MainPlayer player, Point at, int range) => _profiles.For(player).ShieldOf(player) is { } shield
        && _reader.ReadMonsters().Any(m => m.IsPet && shield.Units.Contains(m.Class) && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(at) <= range);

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

    // One worth an attack's time that stands nowhere about the character: called at their side.
    private async Task<bool> CallAgainAsync(FightContext context, CancellationToken cancellationToken)
    {
        var player = context.Player;
        if (player.LifePercent is < Low || _time.GetUtcNow() - _calledAgain < Every)
            return false;
        var due = ProfileSummons.Due(_profiles.For(player), player, _reader.ReadMonsters(), enemyNear: true, BuffMoment.BeforeBoss,
            s => _mana.CanCast(player, s) && _cast.CanSelect(player, s));
        if (due.FirstOrDefault(d => d.Spec.InFight).Spec is not { } spec)
            return false;
        _calledAgain = _time.GetUtcNow();
        var name = SkillWords.Of(spec.Skill);
        await _steps.MarkAsync($"calling {name} again", cancellationToken).ConfigureAwait(false);
        if (!await _cast.AtSpotAsync(player, ProfileSummons.SpotBeside(context.Grid, player.Position), spec.Skill, "SummonAtTheBoss.CallAgain", cancellationToken).ConfigureAwait(false))
            return false;
        CombatLog.Line(_logger, $"{name} cast again in the fight ({player.LifePercent}% life).");
        return true;
    }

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
        if (_profiles.For(player).ShieldOf(player) is not { } shield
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
