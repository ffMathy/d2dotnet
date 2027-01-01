using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 45 of the architecture's migration (.claude/rules/roles-and-registration.md): the Bone Necromancer's Corpse Explosion. New: no build cast at a
// corpse before. Before each attack, a corpse among living monsters (two or more caught in its blast, or one elite) is
// blown up: Bone Spear or Teeth kills one or two, the blast clears the pack round them (Maxroll's Necromancer leveling
// guide, read 2026-12-11: "Bone Spear kills 1-2 monsters, then Corpse Explosion on their corpses clears the pack"). The
// same lookup gives the immunity's corpse beside a magic immune (ImmunityFallback.AtCorpse). The corpse is targeted as the
// game's hovered unit while the click goes (SkillCast.AtUnit; .claude/rules: units through memory), never by its place on
// the screen. A hook of SkillTableAttack (IAttackTactics, beside the Sorceress's Meteor in an AttackTacticsChain), not a
// decorator, as the plan's table named it: the hook is where a cast before the aim goes (stage 36's departure).
//
// The blast's radius is the skill's description, 2.6 yards at level 1 and a third of a yard more each level; a subtile is
// two thirds of a yard, so 4 subtiles at level 1 and half a subtile more a level. Unproven live (the stage's deferred
// check: the pack round the corpse dies).
// Stage 69 (step 10) of the architecture's migration: the ILegacyFight seam retired; whether the character has a skill's mana is the
// SkillMana's CanCast (Bot.CanCast forwarded to it), the same call.

/// <summary>
/// Blows up a corpse among living monsters before an attack (the profile's <see cref="CharacterProfile.CorpseFollowUp"/>,
/// the Necromancer's Corpse Explosion), and finds the corpse beside a monster their attacks do not hurt.
/// </summary>
public sealed class CorpseExplosionFollowUp : IAttackTactics
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly IActivityReporter? _reporter;
    private readonly ICharacterProfileProvider _profiles;
    private readonly ILogger _logger;

    // The corpses blown up (or tried) in the area the character is in: a corpse is cast at once.
    private readonly HashSet<UnitId> _used = [];
    private AreaId _usedIn;

    /// <summary>Casts the profile's corpse skill through <paramref name="cast"/>.</summary>
    /// <param name="reader">The corpses near them.</param>
    /// <param name="monsters">The living enemies round a corpse.</param>
    /// <param name="mana">Whether the character has a skill's mana.</param>
    /// <param name="cast">The cast at the corpse, held as the hovered unit.</param>
    /// <param name="reporter">The step on the panel (none: not shown).</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Their corpse skill (the built-in profiles when none is given).</param>
    public CorpseExplosionFollowUp(GameReader reader, MonsterQueries monsters, SkillMana mana, SkillCast cast,
        IActivityReporter? reporter = null, ILogger? logger = null, ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        (_reader, _monsters, _mana, _cast, _reporter) = (reader, monsters, mana, cast, reporter);
        _logger = logger ?? NullLogger.Instance;
        _profiles = profiles ?? CharacterProfileProvider.Default;
    }

    /// <summary>A new game: its unit ids are other corpses, none of them blown up.</summary>
    public void ForgetGame()
    {
        _used.Clear();
        KeptFor = null;
    }

    /// <summary>The fewest living monsters <see cref="Pick"/> asks a corpse's blast to catch when not told otherwise (one elite is enough).</summary>
    public const int MinimumCaught = 2;

    /// <summary>
    /// The blast's radius round the corpse at <paramref name="level"/> (subtiles): skills.txt's 2.6 yards and a third of a
    /// yard a level, a subtile being two thirds of a yard.
    /// </summary>
    public static double Radius(int level) => 4 + 0.5 * (Math.Max(1, level) - 1);

    /// <summary>A dead monster's mode (monmode.txt: 12), a corpse lying still; one dying (0) is not cast at yet.</summary>
    public const uint DeadMode = 12;

    /// <summary>
    /// The corpse to cast at: of <paramref name="corpses"/> within <paramref name="castRange"/> of them, lying still and
    /// not in <paramref name="used"/>, the one whose blast (<paramref name="radius"/>) catches the most of
    /// <paramref name="enemies"/> (nearest them on a tie), with at least <paramref name="minimum"/> caught or an elite among
    /// them; with <paramref name="near"/> given, only a corpse whose blast catches that monster. Null when none does.
    /// </summary>
    public static (Monster Corpse, IReadOnlyList<Monster> Caught)? Pick(IEnumerable<Monster> corpses, IReadOnlyList<Monster> enemies, Point character,
        double radius, int castRange, IReadOnlySet<UnitId> used, int minimum = MinimumCaught, Monster? near = null)
    {
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(enemies);
        ArgumentNullException.ThrowIfNull(used);
        (Monster Corpse, IReadOnlyList<Monster> Caught)? best = null;
        foreach (var corpse in corpses)
        {
            if (corpse.Mode != DeadMode || used.Contains(corpse.Id) || corpse.IsPet || corpse.IsMercenary
                || corpse.Position.DistanceTo(character) > castRange)
                continue;
            var caught = enemies.Where(m => m.Position.DistanceTo(corpse.Position) <= radius).ToList();
            if (near is not null ? caught.All(m => m.Id != near.Id) : caught.Count < minimum && !caught.Any(m => m.IsElite))
                continue;
            if (best is not { } b || caught.Count > b.Caught.Count
                || caught.Count == b.Caught.Count && corpse.Position.DistanceTo(character) < b.Corpse.Position.DistanceTo(character))
                best = (corpse, caught);
        }

        return best;
    }

    // How far off a monster is looked for that was raised from a corpse taken before: as far as the game shows any.
    internal const int Raised = 60;

    // No corpse farther than this from one that raises the dead is denied it. (A cap: the tables do not say which of the AI's parameters is how far it looks for the dead; 31 is the mummies'
    // largest that can be a distance, the shamans' 30, and Achmel raised from 17. Black Souls 47 and 53 from a Horadrim Ancient were blown up; run4621 19:44:54, 1 January 2027.)
    internal const int RaisedFrom = 31;

    // In a fight one is enough: the blast is most of the dead one's life, more than a shot takes.
    private const int WorthACast = 1;

    /// <summary>What a blast and a shot take off a monster, so that the strongest blast goes first and none that takes less than a shot is cast; null: the corpse with the most about it.</summary>
    // (Twenty maggot young blown up in fourteen seconds among Urdars, who resist 75 % of the fire and 55 % of the force: some 500 of an Urdar's 9,300 life each, where a Bone Spear takes 2,000 and a
    // dead Maw Fiend's blast 4,300. Driven home at 45 %; run4593 13:26:02-13:26:20, 31 December 2026.)
    public SkillOnTarget? Damage { get; init; }

    // The corpse whose blast takes the most off those about it, when that is more than the character's best shot takes off one of them (null: none, or not known).
    private (Monster Corpse, IReadOnlyList<Monster> Caught)? Strongest(MainPlayer player, SkillId skill, IReadOnlyList<Monster> corpses, IReadOnlyList<Monster> enemies, double radius, int range,
        out bool known)
    {
        known = false;
        if (Damage is not { } damage)
            return null;
        (Monster Corpse, IReadOnlyList<Monster> Caught, double Takes)? best = null;
        foreach (var corpse in corpses)
        {
            if (Pick([corpse], enemies, player.Position, radius, range, _used, WorthACast) is not { } pick)
                continue;
            var blasts = pick.Caught.Select(m => damage.BlastOf(player, skill, corpse, m)).ToList();
            if (blasts.Any(b => b is null))
                return null;
            var takes = blasts.Sum(b => b!.Value);
            if (best is not { } b || takes > b.Takes)
                best = (corpse, pick.Caught, takes);
        }

        known = true;
        return best is { } most && most.Takes > most.Caught.Max(m => ShotAt(damage, player, m)) ? (most.Corpse, most.Caught) : null;
    }

    // What the best of the character's attacks takes off the monster, never more than it has left.
    private double ShotAt(SkillOnTarget damage, MainPlayer player, Monster monster) =>
        Math.Min(damage.LifeLeft(player, monster) ?? double.MaxValue,
            _profiles.For(player).AsPlayed(player).Skills.Played(s => player.Skills.TryGetValue(s, out var points) ? points.Learned : 0)
                .Where(s => damage.CooldownOf(s) == TimeSpan.Zero && _mana.CanCast(player, s, false)).Select(s => damage.DamageTo(player, s, monster)).DefaultIfEmpty(0).Max());

    /// <summary>The curse laid first on what a blast catches that nothing else of theirs hurts; null: none is laid.</summary>
    public WeakenTheImmune? Curse { get; init; }

    // The one the dead are kept for, whom nothing but their blasts hurts: only those beside it are blown up (null: whoever stands about them).
    internal UnitId? KeptFor { get; set; }

    /// <inheritdoc/>
    /// <remarks>Every skill of the table is allowed: the corpse skill is not one of their attacks.</remarks>
    public bool Allows(SkillId skill, Monster? target) => true;

    /// <inheritdoc/>
    /// <remarks>A corpse among living monsters blown up, when the character has the skill, its mana and its key.</remarks>
    public async Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (Usable(player) is not { } skill)
            return false;
        var kept = KeptFor is { } one ? _monsters.Enemies(player.Position, 60).FirstOrDefault(m => m.Id == one) : null;
        if (KeptFor is not null && kept is null || PickFor(player, skill, kept) is not { } pick)
            return false;
        // (Nothing but the blasts hurts those, so each is to count: the half that is plain force takes far more off one that is cursed. Baal's second wave in Hell, its mummies immune to
        // magic, the mercenary dead and too dear to bring back, and the game given up with two of them left; run4616 18:01:26, 1 January 2027.)
        if (Curse is { } curse && await curse.CastAsync(player, pick.Caught.Where(m => _monsters.IsImmune(player, m)), cancellationToken).ConfigureAwait(false))
            return true;
        if (!await CastAtAsync(player, skill, pick.Corpse, $"a {SkillWords.Of(skill)} among the monsters", cancellationToken).ConfigureAwait(false))
            return false;
        CombatLog.Line(_logger, $"{SkillWords.Of(skill)} on a dead {pick.Corpse.Class}: {string.Join(", ", pick.Caught.Select(m => m.Class))} round it.");
        return true;
    }

    private async Task<bool> CastAtAsync(MainPlayer player, SkillId skill, Monster corpse, string step, CancellationToken cancellationToken)
    {
        _used.Add(corpse.Id);
        var cast = false;
        await Steps.StepAsync(step, async ct => cast = await _cast.AtUnitAsync(player, corpse, skill, "CorpseExplosionFollowUp", ct).ConfigureAwait(false),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return cast;
    }

    /// <summary>
    /// Blows up a corpse that one the character cannot hurt would raise again, though nothing stands in its blast: for when nothing else is left to fight. False when there is none.
    /// </summary>
    // (Achmel, the last of Baal's second wave, raised the same mage every 5 s from 17 off, out of the blast's reach, and it was shot each time, until the user saw the character stuck;
    // run4618 19:22:30-19:25, 1 January 2027.)
    internal async Task<bool> DenyTheRaisersAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (KeptFor is not null || Usable(player) is not { } skill
            || _monsters.Enemies(player.Position, Raised).Where(m => _monsters.RaisesTheDead(m) && _monsters.IsImmune(player, m)).MinBy(m => m.Position.DistanceTo(player.Position)) is not { } raiser)
            return false;
        // (Not while one is alive that the character can kill: the dead are then kept for a blast among the raisers. One of Baal's first wave, 8 from a mummy, was spent on nobody as the second
        // came out; run4624 20:43:15, 1 January 2027.)
        if (_monsters.Enemies(player.Position, Raised).Any(m => m.Class != MonsterId.BaalThrone && !MonsterQueries.InTheWall(m) && !_monsters.IsImmune(player, m)))
            return false;
        SeenAgain(player);
        var range = _profiles.For(player).Style.CastRange;
        if (_reader.ReadCorpses().Where(c => c.Mode == DeadMode && !_used.Contains(c.Id) && !c.IsPet && !c.IsMercenary && c.Position.DistanceTo(player.Position) <= range
                    && c.Position.DistanceTo(raiser.Position) <= RaisedFrom)
                .MinBy(c => c.Position.DistanceTo(raiser.Position)) is not { } corpse
            || !await CastAtAsync(player, skill, corpse, "blowing up the dead before they are raised again", cancellationToken).ConfigureAwait(false))
            return false;
        CombatLog.Line(_logger, $"{SkillWords.Of(skill)} on a dead {corpse.Class}, so that the {raiser.Class} {corpse.Position.DistanceTo(raiser.Position):F0} from it, which none of their skills hurts, does not raise it again.");
        return true;
    }

    /// <summary>
    /// A corpse beside <paramref name="target"/> (its blast catching it) for their corpse skill, taken: not offered again;
    /// null when the character cannot cast it now or no corpse is near enough. (The immunity's <see cref="ImmunityFallback.AtCorpse"/>.)
    /// </summary>
    public Monster? TakeCorpseNear(MainPlayer player, Monster target)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        var skill = _profiles.For(player).Immunity.AtCorpse ?? _profiles.For(player).CorpseFollowUp;
        if (skill is not { } atCorpse || !HasPoints(player, atCorpse) || PickFor(player, atCorpse, target) is not { } pick)
            return null;
        _used.Add(pick.Corpse.Id);
        return pick.Corpse;
    }

    /// <summary>Where the dead lie that the character could still blow up near them (none for a build without the skill).</summary>
    /// <param name="player">The character.</param>
    public IReadOnlyList<Point> Ready(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (_profiles.For(player).CorpseFollowUp is not { } skill || !HasPoints(player, skill))
            return [];
        var used = player.Area == _usedIn ? _used : [];
        return [.. _reader.ReadCorpses().Where(c => c.Mode == DeadMode && !used.Contains(c.Id) && !c.IsPet && !c.IsMercenary).Select(c => c.Position)];
    }

    /// <summary>Whether a corpse lies ready that <see cref="BeforeAttackAsync"/> would blow up now.</summary>
    /// <param name="player">The character.</param>
    public bool HasOne(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (Usable(player) is not { } skill)
            return false;
        var kept = KeptFor is { } one ? _monsters.Enemies(player.Position, 60).FirstOrDefault(m => m.Id == one) : null;
        return (KeptFor is null || kept is not null) && PickFor(player, skill, kept) is not null;
    }

    /// <summary>
    /// The monster whose corpse would take the most off those about it, of those <paramref name="kills"/> says the next shot kills; null when the character cannot blow it up now, none has
    /// others within a blast of it, or none of the blasts takes more than a shot.
    /// </summary>
    internal Monster? NextCorpse(MainPlayer player, Func<Monster, bool> kills)
    {
        if (Damage is null || Usable(player) is not { } skill)
            return null;
        var radius = Radius(player.Skills.TryGetValue(skill, out var points) ? points.Level : 1);
        var range = _profiles.For(player).Style.CastRange;
        var about = _monsters.Enemies(player.Position, range + (int)Math.Ceiling(radius)).Where(m => !MonsterQueries.InTheWall(m)).ToList();
        (Monster Next, double Takes)? best = null;
        foreach (var next in about.Where(kills))
        {
            var caught = about.Where(m => m.Id != next.Id && m.Position.DistanceTo(next.Position) <= radius).ToList();
            if (caught.Count == 0)
                continue;
            var takes = caught.Sum(m => Damage.BlastOf(player, skill, next, m) ?? 0);
            if (takes > caught.Max(m => ShotAt(Damage, player, m)) && takes > (best?.Takes ?? 0))
                best = (next, takes);
        }

        return best?.Next;
    }

    private SkillId? Usable(MainPlayer player) =>
        _profiles.For(player).CorpseFollowUp is { } skill && HasPoints(player, skill) && _mana.CanCast(player, skill, false) && _cast.CanSelect(player, skill)
            ? skill
            : null;

    // The corpses taken are the area's, less those seen alive again.
    private void SeenAgain(MainPlayer player)
    {
        if (player.Area != _usedIn)
        {
            _used.Clear();
            _usedIn = player.Area;
        }

        // (One seen alive again was raised, and lies there whole when it dies anew. Achmel's mummies raised the same two mages of Baal's second wave before the blast at each took, and ten more
        // deaths of theirs, among the mummies, were left lying; run4617 18:20:29-18:21:56, 1 January 2027.)
        if (_used.Count > 0)
            _used.ExceptWith(_monsters.Enemies(player.Position, Raised).Select(m => m.Id));
    }

    private (Monster Corpse, IReadOnlyList<Monster> Caught)? PickFor(MainPlayer player, SkillId skill, Monster? near)
    {
        SeenAgain(player);
        var corpses = _reader.ReadCorpses();
        if (corpses.Count == 0)
            return null;
        var level = player.Skills.TryGetValue(skill, out var points) ? points.Level : 1;
        var range = _profiles.For(player).Style.CastRange;
        var radius = Radius(level);
        // (Not the souls in the walls, nor one that neither its fire nor its force harms.)
        var enemies = _monsters.Enemies(player.Position, range + (int)Math.Ceiling(radius))
            .Where(m => !MonsterQueries.InTheWall(m) && BlastBossFight.Share(m.GetStat(StatId.FireResist) ?? 0, m.GetStat(StatId.DamageReduced) ?? 0) > 0).ToList();
        if (enemies.Count == 0)
            return null;
        var known = false;
        var pick = near is null ? Strongest(player, skill, corpses, enemies, radius, range, out known) : null;
        if (!known)
            pick = Pick(corpses, enemies, player.Position, radius, range, _used, WorthACast, near);
        return pick;
    }

    private static bool HasPoints(MainPlayer player, SkillId skill) => player.Skills.TryGetValue(skill, out var points) && points.Learned > 0;
}

/// <summary>
/// Several classes' own rules round the skill table's attack, as one (stage 45 of the architecture's migration: the Sorceress's
/// Meteor and the Necromancer's Corpse Explosion side by side, each doing nothing for a build without its skill): a skill
/// is allowed when every one allows it, and the first that casts before the aim does.
/// </summary>
public sealed class AttackTacticsChain : IAttackTactics, IAttackPreference
{
    private readonly IReadOnlyList<IAttackTactics> _tactics;

    /// <summary>The rules, asked in order.</summary>
    public AttackTacticsChain(params IReadOnlyList<IAttackTactics> tactics)
    {
        ArgumentNullException.ThrowIfNull(tactics);
        _tactics = tactics;
    }

    /// <summary>The rules, in order.</summary>
    public IReadOnlyList<IAttackTactics> Tactics => _tactics;

    /// <inheritdoc/>
    public bool Allows(SkillId skill, Monster? target) => _tactics.All(t => t.Allows(skill, target));

    /// <inheritdoc/>
    public SkillId? Prefers(MainPlayer player, Monster target) => _tactics.OfType<IAttackPreference>().Select(t => t.Prefers(player, target)).FirstOrDefault(s => s is not null);

    /// <inheritdoc/>
    /// <remarks>(Stage 62: awaited in turn, the first that casts ending it, as Any did.)</remarks>
    public async Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        foreach (var tactic in _tactics)
        {
            if (await tactic.BeforeAttackAsync(player, cancellationToken).ConfigureAwait(false))
                return true;
        }

        return false;
    }
}
