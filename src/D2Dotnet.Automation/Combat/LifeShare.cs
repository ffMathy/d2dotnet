using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>When a skill that takes a share of the life of everything round them is cast.</summary>
public sealed record LifeShareOptions
{
    /// <summary>How far over the difficulty's floor (33% in Nightmare, 50% in Hell) its life has to be: whether a cast is worth it there is weighed.</summary>
    public int OverFloor { get; init; } = 1;

    /// <summary>Casts in a row that took nothing off anyone, after which it is let be for <see cref="LetBe"/>.</summary>
    public int Fruitless { get; init; } = 2;

    /// <summary>How long it is let be then.</summary>
    public TimeSpan LetBe { get; init; } = TimeSpan.FromSeconds(20);
}

// (2026-12-14: every guide has Static Field do the first half of a boss: maxroll's Meteor Sorceress and gamerguides'
// Diablo. The character had the point since level 12 and never cast it. In Nightmare a cast takes an eighth of Diablo's life left,
// 11,000 of 90,000, where a Fire Ball does 1,500; and what is immune to fire, the Doom Knights and the Grand Vizier of
// Chaos, has no lightning immunity.)

/// <summary>
/// The skill of their profile that takes a share of the life of everything round them (the Sorceress's Static Field), cast
/// where the character stands when what it takes off those in its reach each second is more than their best other attack would, until
/// the difficulty's floor.
/// </summary>
public sealed class LifeShare
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    // How long after a cast the lives it took from are still compared.
    private static readonly TimeSpan Compared = TimeSpan.FromSeconds(3);

    private readonly GameDatabase _data;
    private readonly MonsterQueries _monsters;
    private readonly IActMap _acts;
    private readonly SkillMana _mana;
    private readonly SkillOnTarget _damage;
    private readonly SkillCast _cast;
    private readonly CrowdBlast _blast;
    private readonly ICharacterProfileProvider _profiles;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly IGameClock _clock;
    private readonly LifeShareOptions _options;
    private readonly ILogger _logger;
    private readonly Dictionary<SkillId, ShareOfLife?> _kinds = [];
    private readonly Dictionary<Difficulty, int> _floors = [];
    private (DateTimeOffset At, Dictionary<UnitId, int> Lives, Dictionary<UnitId, (MonsterId Class, double Distance)> Where)? _last;
    private DateTimeOffset _letBeUntil;
    private int _fruitless;

    // The casts in a row that took nothing off one in reach, and until when it is let be: others hurt by the same casts do not make up for it. (A Hell Witch
    // behind a pillar, 6 off, at 60 % life through eight casts that hurt those beside it; run4071 08:05:16-08:05:20, 25 December 2026.)
    private readonly Dictionary<UnitId, (int Casts, int Life, DateTimeOffset Until)> _missed = [];

    /// <summary>A new game: its unit ids are other monsters.</summary>
    public void ForgetGame() => _missed.Clear();

    // At the level it works at, their items' counted. (Of 250 casts with five points and five from items, nine of ten took their share up to 11 off and half
    // of them 13 off, where the points alone say 9: runs 4170 to 4191, 26 December 2026.)
    private int ReachOf(MainPlayer player, SkillId skill, ShareOfLife kind) => kind.ReachAt(SkillLevels.Total(_data, player, skill));

    private bool LetBe(Monster monster) => _missed.TryGetValue(monster.Id, out var missed) && _time.GetUtcNow() < missed.Until;

    private void Reached(IEnumerable<Monster> aimedAt, Dictionary<UnitId, int> before, Dictionary<UnitId, int> after)
    {
        foreach (var id in aimedAt.Select(m => m.Id))
        {
            if (!before.TryGetValue(id, out var was) || !after.TryGetValue(id, out var now) || now < was)
            {
                _missed.Remove(id);
                continue;
            }

            // (Less of it than after the cast before: that one took its share after all, read too soon.)
            var casts = _missed.TryGetValue(id, out var missed) && was >= missed.Life ? missed.Casts + 1 : 1;
            _missed[id] = casts >= _options.Fruitless ? (0, now, _time.GetUtcNow() + _options.LetBe) : (casts, now, DateTimeOffset.MinValue);
        }
    }

    /// <summary>The casts by the profile of <paramref name="profiles"/>.</summary>
    /// <param name="data">The skill's share and reach, the difficulty's floor.</param>
    /// <param name="monsters">The enemies about and what they resist.</param>
    /// <param name="acts">The difficulty played.</param>
    /// <param name="mana">Whether the character has the mana.</param>
    /// <param name="damage">What a cast of it, and of their other attacks, takes off them.</param>
    /// <param name="cast">Whether the skill is on a key.</param>
    /// <param name="blast">The cast at their own spot.</param>
    /// <param name="profiles">Their profile: the skill, or none.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The times of the casts.</param>
    /// <param name="options">When (the defaults when null).</param>
    /// <param name="logger">The log lines.</param>
    public LifeShare(GameDatabase data, MonsterQueries monsters, IActMap acts, SkillMana mana, SkillOnTarget damage, SkillCast cast, CrowdBlast blast, ICharacterProfileProvider profiles,
        IActivityReporter reporter, IGameClock clock, LifeShareOptions? options = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(damage);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(blast);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_data, _monsters, _acts, _mana, _damage, _cast, _blast, _profiles, _reporter, _time, _clock) = (data, monsters, acts, mana, damage, cast, blast, profiles, reporter, clock.Time, clock);
        (_options, _logger) = (options ?? new LifeShareOptions(), logger ?? NullLogger.Instance);
    }

    /// <summary>
    /// How near <paramref name="target"/> the character has to be for a cast to take a share of its life, when one would (the character has the skill on
    /// a key, the mana, and it is above the difficulty's floor and does not resist it); null when none would.
    /// </summary>
    /// <param name="player">Them, as just read.</param>
    /// <param name="target">The one to take it from (a boss nothing else of theirs hurts).</param>
    public int? ReachFor(MainPlayer player, Monster target)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        if (_profiles.For(player).LifeShare is not { } skill || !player.Skills.TryGetValue(skill, out var points) || points.Learned == 0
            || _time.GetUtcNow() < _letBeUntil || !_cast.CanSelect(player, skill) || !_mana.CanCast(player, skill, false) || KindOf(skill) is not { } kind)
            return null;
        var least = FloorOf(_acts.KnownAct?.Difficulty ?? Difficulty.Normal) + _options.OverFloor;
        return target.LifePercent > least && !LetBe(target) && _monsters.Resistance(player, target, ResistanceTo(kind.Element)) < 95 ? ReachOf(player, skill, kind) : null;
    }

    /// <summary>Those about them a cast now is worth it for; empty when none is, or the character cannot cast it.</summary>
    public IReadOnlyList<Monster> Worth(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (_profiles.For(player).LifeShare is not { } skill || !player.Skills.TryGetValue(skill, out var points) || points.Learned == 0
            || _time.GetUtcNow() < _letBeUntil || !_cast.CanSelect(player, skill) || !_mana.CanCast(player, skill, false) || KindOf(skill) is not { } kind)
            return [];
        // (The user's rule: only when what it takes off those it reaches is more than their best other attack would take off
        // them in the same time, both by the one damage estimate that chooses their attacks, SkillOnTarget.)
        var least = FloorOf(_acts.KnownAct?.Difficulty ?? Difficulty.Normal) + _options.OverFloor;
        var reached = _monsters.Enemies(player.Position, ReachOf(player, skill, kind))
            .Where(m => m.LifePercent > least && !LetBe(m) && _monsters.Resistance(player, m, ResistanceTo(kind.Element)) < 95).ToList();
        if (reached.Count == 0)
            return [];
        var target = reached.OrderByDescending(IsBoss).ThenByDescending(m => m.LifePercent).First();
        var share = _damage.PerSecond(player, skill, target, reached);
        // (Of those the game would cast now: one that waits for its next cast is no choice meanwhile.)
        var other = _profiles.For(player).Skills.Attacks.Where(a => a != skill && !_blast.Waits(a))
            .Select(a => (Skill: a, PerSecond: _damage.PerSecond(player, a, target, reached))).DefaultIfEmpty((Skill: skill, PerSecond: 0.0)).MaxBy(a => a.PerSecond);
        _weighed = (share, other.Skill, other.PerSecond);
        return share > other.PerSecond ? reached : [];
    }

    // The last weighing, for the log: what a cast would take each second, and their best other attack.
    private (double Share, SkillId Other, double OtherPerSecond) _weighed;

    /// <summary>Casts it where the character stands when it is worth it (<see cref="Worth"/>): true when it went.</summary>
    public async Task<bool> CastAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (_profiles.For(player).LifeShare is not { } skill)
            return false;
        Learn(player);
        if (Worth(player) is not { Count: > 0 } reached)
            return false;
        // (A blast that is ready first, when it takes more: the share fills the game's wait between two of them.)
        if (await _blast.CastFirstAsync(player, (s, m) => _damage.DamageTo(player, s, m), reached.Sum(m => _damage.DamageTo(player, skill, m)), cancellationToken).ConfigureAwait(false))
            return true;
        var first = reached.OrderByDescending(IsBoss).ThenByDescending(m => m.LifePercent).First();
        var doing = $"{SkillWords.Of(skill)}: taking a share of the life of {(reached.Count == 1 ? "the one beside them" : $"the {reached.Count} round them")}";
        // (Every monster within twice the reach, to learn where the cast truly stops hurting: its reach in skills.txt may not
        // be in the game's subtiles. 15 December 2026: 6 of 41 casts took nothing off the one aimed at.) Their lives are read
        // before the cast: the cast returns once their mana is spent, and the game has taken its share by then (run2782: Doom
        // Knights read 74% -> 59% before the cast's own "before" was read, and 20 of 53 casts were logged as taking nothing).
        var near = _monsters.Enemies(player.Position, (KindOf(skill) is { } of ? ReachOf(player, skill, of) : 0) * 2).Where(m => m.LifePercent > 0).ToList();
        var went = false;
        await Steps.StepAsync(doing, async ct => went = await _blast.CastAsync(player, skill, player.Position,
            $"at the {reached.Count} round them, {first.Class} at {first.LifePercent}% life, {_weighed.Share:0} a second against {_weighed.OtherPerSecond:0} by {_weighed.Other}", ct).ConfigureAwait(false),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (went)
        {
            _last = (_time.GetUtcNow(), near.ToDictionary(m => m.Id, m => m.LifePercent ?? 0),
                near.ToDictionary(m => m.Id, m => (m.Class, Math.Sqrt(Math.Pow(m.Position.X - player.Position.X, 2) + Math.Pow(m.Position.Y - player.Position.Y, 2)))));
            // (Read as soon as it lands, before any other skill of theirs: what is lost then is this cast's alone.)
            var before = _last.Value.Lives;
            Dictionary<UnitId, int> After() => _monsters.Enemies(player.Position, 40).Where(m => before.ContainsKey(m.Id)).ToDictionary(m => m.Id, m => m.LifePercent ?? 0);
            var landed = await _clock.UntilAsync(() => After() is var a && before.Any(b => a.TryGetValue(b.Key, out var l) && l < b.Value), Landing, "LifeShare.Landing", cancellationToken).ConfigureAwait(false);
            var after = After();
            Reached(reached, before, after);
            var where = _last.Value.Where;
            CombatLog.Line(_logger, $"{skill} {(landed ? "landed" : "took nothing")}, by distance at the cast: {string.Join(", ", where.OrderBy(w => w.Value.Distance).Select(w => $"{w.Value.Class} at {w.Value.Distance:F1}: {before[w.Key]}% to {(after.TryGetValue(w.Key, out var l) ? $"{l}%" : "gone")}"))}.");
        }
        else
            Fruitless($"{skill} would not be cast");
        return went;
    }

    // What the last cast took: nothing from anyone, so often in a row, and it is let be (its reach misread, a wall between).
    private void Learn(MainPlayer player)
    {
        if (_last is not { } last)
            return;
        _last = null;
        if (_time.GetUtcNow() - last.At > Compared)
            return;
        var now = _monsters.Enemies(player.Position, 40).Where(m => last.Lives.ContainsKey(m.Id)).ToDictionary(m => m.Id, m => m.LifePercent ?? 0);
        // (One gone is dead, or out of sight: it tells nothing, and counts as hurt.)
        if (last.Lives.Any(l => !now.TryGetValue(l.Key, out var life) || life < l.Value))
            _fruitless = 0;
        else
            Fruitless($"The skill that takes a share of their life took nothing off {last.Lives.Count} in its reach");
    }

    private void Fruitless(string why)
    {
        if (++_fruitless < _options.Fruitless)
            return;
        (_letBeUntil, _fruitless) = (_time.GetUtcNow() + _options.LetBe, 0);
        CombatLog.Line(_logger, $"{why}: let be for {_options.LetBe.TotalSeconds:0} s.");
    }

    // How long a cast is given to show on their life: three of the game's frames, as the cast returns once its mana is spent, the frame the share is taken in. (Half a
    // second stood among the High Council after one that reached nobody: run4223 05:46:55, 27 December 2026.)
    private static readonly TimeSpan Landing = TimeSpan.FromMilliseconds(120);

    internal static bool IsBoss(Monster monster) => monster.Type is MonsterType.Unique or MonsterType.SuperUnique || DefaultSurvivalPolicy.ActBosses.Contains(monster.Class);

    private ShareOfLife? KindOf(SkillId skill) => _kinds.TryGetValue(skill, out var kind) ? kind : _kinds[skill] = ShareOfLife.Of(_data, skill);

    private int FloorOf(Difficulty difficulty) => _floors.TryGetValue(difficulty, out var floor) ? floor : _floors[difficulty] = ShareOfLife.Floor(_data, difficulty);

    internal static StatId ResistanceTo(Element element) => element switch
    {
        Element.Fire => StatId.FireResist,
        Element.Cold => StatId.ColdResist,
        Element.Poison => StatId.PoisonResist,
        Element.Magic => StatId.MagicResist,
        _ => StatId.LightningResist,
    };
}
