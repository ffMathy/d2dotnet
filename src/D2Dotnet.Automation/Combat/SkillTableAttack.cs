using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the SampleBot's ClassCombat (Combat.cs), moved verbatim with its comments, the
// Sorceress table unchanged. The Bot parameter became constructor dependencies: the monster reads (MonsterQueries), their read
// (ILegacyCombat), the casts' mana and the survival check in a burst (ILegacyFight), the aim, the hover held and the
// skill key's failure (the new seam ILegacyAttack); the select is the SkillCaster's as before, the clicks the IGameInput's.
// (The three seams are retired since stage 69: see its steps below.)
// The Meteor's rules (MeteorFits, at their own feet, at the mercenary's pack, at a spot: ICombat.MeteorAt) are the
// SorceressMeteorTactics, a hook of the choice and of the attack (IAttackTactics), sharing this attack's motion tracker.
// The bot's Bot.Log is the logger; the times are the clock's (the system's in the bot, so the same as DateTime.UtcNow).
// Stage 40: the table per class is the profile's (Profiles.FireSorceress.Skills, the same list), asked of the
// ICharacterProfileProvider by their class; a class with no table (an empty one now) attacks as before.
// Stage 62: AttackAsync, the select, the hook before the aim, the swing, the burst's clicks and the survival check in a
// burst awaited, a token passed down; nothing else changed.
// Stage 69 (step 6): the ILegacyAttack seam retired; what it forwarded to is given instead: the aim and the height above a
// monster's feet (IScreenAim: Bot.Aim and the GameWindowAim's AimHeightFor), the hover held for a burst (IUnitTargeter's
// Hold: the MemoryUnitTargeter's override, nothing held without the hook), the mana costs (SkillMana) and the skill key
// that selected nothing (SkillKeyBinder.KeyFailedAsync); the same calls in the same order.
// Stage 69 (step 9): the ILegacyCombat seam retired: their read is the HeartbeatPlayer's; the attack is the monster reads'
// IHurtCheck (its CanHurt, which the seam's CanHurt forwarded to).
// Stage 69 (step 10): the ILegacyFight seam retired: the casts' mana is the SkillMana's CanCast (Bot.CanCast forwarded to
// it) and the survival check in a burst the IFieldUpkeep's (Bot.Upkeep's, taken late: its trips to town fight their way
// there, and the fight attacks through this); the same calls in the same order.

/// <summary>
/// Attacks with the best skill the character has and can pay for, from a table per class (strongest first): the skill
/// must be the selected right skill already, or be bound to a skill key, which selects it. Without one it uses the
/// right skill when it can pay for it, else the left skill (walking up to melee).
/// </summary>
/// <remarks>
/// Pressing a skill key in D2R puts the skill on the right mouse button. Skills are cast standing still (shift), so a
/// miss does not walk the character into the pack.
/// </remarks>
public sealed class SkillTableAttack : IAttackStrategy, IAttackByTarget, IHurtCheck, IHurtShare
{
    // The attack skills of each class, strongest first: the profile's (stage 40; the other classes' tables come when
    // they are played).
    private readonly ICharacterProfileProvider _profiles;

    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;
    private readonly HeartbeatPlayer _player;
    private readonly Lazy<IFieldUpkeep> _upkeep;
    private readonly IScreenAim _aim;
    private readonly IUnitTargeter _targeter;
    private readonly SkillMana _mana;
    private readonly SkillKeyBinder _keys;
    private readonly ISkillCaster _caster;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly TimeProvider _time;
    private readonly FlinchWatch _flinches;
    private readonly ILogger _logger;

    private SkillId? _selected;

    // (Stage 43 of the architecture's migration: a melee build's swing, MeleeSwing, for a profile whose style is Melee; null for
    // the bot of before.)
    private readonly MeleeSwing? _melee;

    // (Stage 47 of the architecture's migration: the Amazon's bows and javelins. A skill their weapon cannot cast, an arrow with
    // javelins in their hands, is not usable; null for the bot of before.)
    private readonly WeaponSkills? _weapons;

    private bool WeaponCasts(SkillId skill) => _weapons?.CanCast(skill) ?? true;

    // The time of each part of the last choice (see Choose).
    private string _chooseLaps = "";

    /// <summary>An attack from the class's skill table.</summary>
    /// <param name="reader">The target's life in a burst.</param>
    /// <param name="monsters">The monsters near them, their resistances and experience.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="upkeep">The survival check in a burst (taken late).</param>
    /// <param name="aim">The aim, and the height above a monster's feet.</param>
    /// <param name="targeter">Holds the target as the game's hovered unit for a burst.</param>
    /// <param name="mana">The skills' mana costs.</param>
    /// <param name="keys">Binds the keys again when one did not select its skill.</param>
    /// <param name="caster">The skill selected by its key.</param>
    /// <param name="input">The clicks.</param>
    /// <param name="clock">The waits between clicks, and the burst's times.</param>
    /// <param name="flinches">Their flinches, noted in a burst.</param>
    /// <param name="motion">Where the monsters were seen lately (shared with <paramref name="tactics"/>).</param>
    /// <param name="tactics">The class's own rules round the table (the Sorceress's Meteor), or none.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">The attack table of their class (the built-in profiles when null).</param>
    /// <param name="melee">The swing of a melee build (stage 43; none: every build swings as a caster's staff does).</param>
    /// <param name="weapons">
    /// Which skills the weapon the character wears casts (stage 47: a bow's arrows, a javelin's throws); none: every skill of the
    /// table, as before.
    /// </param>
    public SkillTableAttack(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, Lazy<IFieldUpkeep> upkeep, IScreenAim aim,
        IUnitTargeter targeter, SkillMana mana, SkillKeyBinder keys, ISkillCaster caster, IGameInput input, IGameClock clock, FlinchWatch flinches, MonsterMotionTracker motion, IAttackTactics? tactics = null,
        ILogger? logger = null, ICharacterProfileProvider? profiles = null, MeleeSwing? melee = null, WeaponSkills? weapons = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        Casts = new SkillCooldowns(clock.Time, () => reader!.Database.SkillTraits);
        _melee = melee;
        _weapons = weapons;
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(targeter);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(flinches);
        ArgumentNullException.ThrowIfNull(motion);
        (_reader, _monsters, _player, _upkeep, _aim, _targeter, _mana, _keys, _caster, _input, _clock, _time, _flinches, Motion, Tactics) =
            (reader, monsters, player, upkeep, aim, targeter, mana, keys, caster, input, clock, clock.Time, flinches, motion, tactics);
        _logger = logger ?? NullLogger.Instance;
        _profiles = profiles ?? CharacterProfileProvider.Default;
    }

    /// <summary>
    /// Where each monster was seen lately (the last two seconds), for telling which stand still. (Stage 34 of
    /// .claude/rules/design.md: ClassCombat's _seen, Observe and StandsStill are the library's MonsterMotionTracker.)
    /// </summary>
    public MonsterMotionTracker Motion { get; }

    /// <summary>What the points in a skill are worth, for a build whose table compares them (<see cref="SkillTable.HitsPerCast"/>); none: by the order alone.</summary>
    public Lazy<SkillDamage>? Damage { get; init; }

    /// <summary>The class's own rules round the table, or null.</summary>
    public IAttackTactics? Tactics { get; }

    /// <inheritdoc/>
    public IReadOnlyList<SkillId> RequiredSkills => [];

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    // The target last told of waiting by their traps, and when (one call's diagnostics: unit ids of one game, at most 3 s old).
    private (UnitId Target, DateTime At)? _waitTold;

    // The target last swung at, the attacks at it since it was last hurt, and when (diagnostics too: unit ids of one game, at most 3 s old).
    private (UnitId Target, int Attacks, DateTime At)? _missed;

    private void Log(string line) => CombatLog.Line(_logger, line);

    private void Observe(IEnumerable<Monster> monsters) => Motion.Observe(monsters);

    /// <summary>
    /// The attack skills of the class's built-in profile, strongest first (none for a class without a table). (Stage
    /// 40: the static callers, the bind list and the gear's weights given no provider, read the built-in profiles.)
    /// </summary>
    public static IReadOnlyList<SkillId> AttackSkillsOf(CharacterClass characterClass) =>
        CharacterProfileProvider.Default.For(characterClass).Skills.Attacks;

    // Their class's table, from the profile (empty: no table).
    private IReadOnlyList<SkillId> TableOf(MainPlayer player) => _profiles.For(player).Skills.Attacks;

    // The attacks for this target: the table's, or the ones kept in reserve when none of the table's hurts it and one of those does.
    // (The Grand Vizier of Chaos and six Storm Casters, immune to a Druid's fire, left to a mercenary who died in 8 s, run3871
    // 20:29:20-20:30:19, 22 December 2026.)
    private IReadOnlyList<SkillId> TableAt(MainPlayer player, Monster? target)
    {
        var skills = _profiles.For(player).Skills;
        return target is not null && skills.Reserve.Count > 0 && !AnyHurts(player, target, skills.Attacks)
            && skills.InReserve(s => player.Skills.TryGetValue(s, out var points) ? points.Learned : 0).ToList() is { Count: > 0 } reserve && AnyHurts(player, target, reserve)
            ? reserve : skills.Attacks;
    }

    private bool AnyHurts(MainPlayer player, Monster target, IEnumerable<SkillId> skills) =>
        skills.Any(s => player.Skills.TryGetValue(s, out var points) && points.Learned > 0 && WeaponCasts(s)
            && (!TryResistance(s, out var element) || _monsters.Resistance(player, target, element) < 95));

    // Skills that land where they are aimed, go through monsters or jump between them.
    private static readonly FrozenSet<SkillId> PassOver =
    new HashSet<SkillId>([
        SkillId.FrozenOrb, SkillId.Blizzard, SkillId.Meteor, SkillId.ChainLightning, SkillId.Lightning,
        // (Stage 44: the Hammerdin's hammers spiral through everything round them.)
        SkillId.BlessedHammer,
        // (Stage 45: the Bone Necromancer's Bone Spear goes through every monster on its line.)
        SkillId.BoneSpear,
        // (Stage 48: the Wind Druid's Firestorm and Molten Boulder roll on through what they hit, Fissure erupts where it is
        // cast, Tornado goes on through monsters: missiles.txt's, which SkillTraitsTests hold.)
        SkillId.Firestorm, SkillId.MoltenBoulder, SkillId.Fissure, SkillId.Tornado,
        // (The Druid's Arctic Blast streams through everything before them.)
        SkillId.ArcticBlast,
        // (Stage 49: the trap Assassin's Fire Blast flies to where it is aimed and bursts there: missiles.txt's, which
        // SkillTraitsTests hold.)
        SkillId.FireBlast,
        // (Stage 50: the Abyss Warlock's Miasma Chains leap from monster to monster, Abyss pulls in and bursts where it is
        // cast: missiles.txt's, which SkillTraitsTests hold. Miasma Bolt stops at the first it hits.)
        SkillId.MiasmaChains, SkillId.Abyss,
    ]).ToFrozenSet();

    // The element of each attack skill, by the resistance that stops it.
    private static readonly FrozenDictionary<SkillId, StatId> Elements = new Dictionary<SkillId, StatId>()
    {
        [SkillId.FireBolt] = StatId.FireResist, [SkillId.FireBall] = StatId.FireResist, [SkillId.Meteor] = StatId.FireResist,
        [SkillId.IceBolt] = StatId.ColdResist, [SkillId.IceBlast] = StatId.ColdResist, [SkillId.GlacialSpike] = StatId.ColdResist,
        [SkillId.Blizzard] = StatId.ColdResist, [SkillId.FrozenOrb] = StatId.ColdResist,
        [SkillId.ChargedBolt] = StatId.LightningResist, [SkillId.Lightning] = StatId.LightningResist, [SkillId.ChainLightning] = StatId.LightningResist,
        // (Stage 44: the Hammerdin's hammers are magic damage, which magic immunes stop.)
        [SkillId.BlessedHammer] = StatId.MagicResist,
        // (Stage 45: the Bone Necromancer's Teeth and Bone Spear are magic damage too.)
        [SkillId.Teeth] = StatId.MagicResist, [SkillId.BoneSpear] = StatId.MagicResist,
        // (Stage 47: the Javazon's arrows and javelins, as skills.txt's EType has them.)
        [SkillId.FireArrow] = StatId.FireResist, [SkillId.ExplodingArrow] = StatId.FireResist,
        [SkillId.PoisonJavelin] = StatId.PoisonResist, [SkillId.LightningFury] = StatId.LightningResist,
        [SkillId.ChargedStrike] = StatId.LightningResist,
        // (Stage 48: the Wind Druid's leveling skills are fire, as skills.txt's EType has them; Molten Boulder's physical
        // part is not counted.)
        [SkillId.Firestorm] = StatId.FireResist, [SkillId.MoltenBoulder] = StatId.FireResist, [SkillId.Fissure] = StatId.FireResist,
        [SkillId.ArcticBlast] = StatId.ColdResist,
        // (Stage 49: the trap Assassin's Fire Blast and Wake of Fire are fire, their sentries lightning, as skills.txt's EType
        // has them; the traps are judged by CanHurt and the immunity, never chosen by Choose.)
        [SkillId.FireBlast] = StatId.FireResist, [SkillId.WakeOfFire] = StatId.FireResist,
        [SkillId.LightningSentry] = StatId.LightningResist, [SkillId.ChargedBoltSentry] = StatId.LightningResist,
        // (Stage 50: the Abyss Warlock's Miasma Bolt, Miasma Chains and Abyss are magic, as skills.txt's EType has them.)
        [SkillId.MiasmaBolt] = StatId.MagicResist, [SkillId.MiasmaChains] = StatId.MagicResist, [SkillId.Abyss] = StatId.MagicResist,
    }.ToFrozenDictionary();

    // (Stage 46 of the architecture's migration: the War Cry Barbarian's.) Skills whose damage is physical, which physical immunes
    // stop (their damage resistance). Apart from Elements, which holds what skills.txt's EType says (SkillTraitsTests):
    // a physical skill has none there.
    // (Stage 48: the Wind Druid's Tornado, whose damage is physical.)
    private static readonly FrozenSet<SkillId> Physical = new HashSet<SkillId>([SkillId.Bash, SkillId.WarCry, SkillId.Tornado]).ToFrozenSet();

    // The resistance that stops the skill: its element's, the damage resistance for a physical one; none for the others.
    private static bool TryResistance(SkillId skill, out StatId resistance)
    {
        if (Elements.TryGetValue(skill, out resistance))
            return true;
        resistance = StatId.DamageReduced;
        return Physical.Contains(skill);
    }

    // Skills that hit everything round where they land.
    private static readonly FrozenSet<SkillId> AreaSkills =
    new HashSet<SkillId>([
        SkillId.FireBall, SkillId.Meteor, SkillId.Blizzard, SkillId.FrozenOrb, SkillId.ChainLightning,
        // (Stage 47: the Javazon's Exploding Arrow bursts where it hits, Lightning Fury splits into bolts at every monster
        // it hits, Poison Javelin trails a cloud: missiles.txt's sub-missiles, which SkillTraitsTests hold.)
        SkillId.ExplodingArrow, SkillId.LightningFury, SkillId.PoisonJavelin,
        // (Stage 48: the Wind Druid's Firestorm leaves flames along its way, Molten Boulder a trail of fire, Fissure
        // erupts all round where it is cast: missiles.txt's sub-missiles, which SkillTraitsTests hold.)
        SkillId.Firestorm, SkillId.MoltenBoulder, SkillId.Fissure,
        // (Stage 49: the trap Assassin's Fire Blast bursts where it hits: missiles.txt's explosion, which SkillTraitsTests hold.)
        SkillId.FireBlast,
        // (Stage 50: the Abyss Warlock's Miasma Bolt leaves a cloud where it hits, Miasma Chains a cloud at each monster,
        // Abyss bursts round where it is cast: missiles.txt's sub-missiles, which SkillTraitsTests hold.)
        SkillId.MiasmaBolt, SkillId.MiasmaChains, SkillId.Abyss,
    ]).ToFrozenSet();

    // (Stage 50 of the architecture's migration: the Abyss Warlock's Abyss.) A skill the game will not cast again for a while after a
    // cast (its cooldown, read from skills.txt: SkillTrait.Cooldown) is cast once, not in a burst (the clicks after the first
    // do nothing until it is over), and left out of the choice until it is, so the next burst is of a skill the character can cast.

    // When each skill with a cooldown was last cast (by the tactics that cast one of their own too, when shared with them).
    /// <summary>When each skill the game makes them wait for was cast last; given, shared with the tactics that cast one of their own.</summary>
    public SkillCooldowns Casts { get; init; }

    /// <summary>The aim ahead of targets on the move; none: every cast goes at the target itself.</summary>
    public ShotLead? Lead { get; init; }

    /// <summary>Their shots on their way: no more are sent at a target than it needs (null: a burst goes on until it is dead).</summary>
    public ShotsInFlight? Shots { get; init; }

    /// <summary>Where each attack is aimed is told through it (the overlay's lines to their targets); none: not told.</summary>
    public AttackAims? Aims { get; init; }


    /// <summary>Whether direct casts finish a target (null: what falls from above is cast at one nearly dead too).</summary>
    public NearlyDead? Finisher { get; init; }

    // A skill the game makes them wait for after a cast: those that fall from above among them.
    private bool Delayed(SkillId skill) => _reader.Database.SkillTraits.Find(skill) is { Cooldown.Ticks: > 0 };

    // True while the skill's cooldown since its last cast is not over.
    private bool Cooling(SkillId skill) => Casts.Cooling(skill);

    /// <summary>The resistance that stops <paramref name="skill"/>; null for one with none.</summary>
    public static StatId? ResistanceOf(SkillId skill) => TryResistance(skill, out var resistance) || Physical.Contains(skill) ? resistance : null;

    // (Stage 46.) Skills that hit everything round them, not round where they land (War Cry): for a pack as AreaSkills are,
    // apart from them as skills.txt gives them no area missile (SkillTraitsTests).
    private static readonly FrozenSet<SkillId> AroundCharacter = new HashSet<SkillId>([SkillId.WarCry]).ToFrozenSet();

    /// <inheritdoc/>
    public StatId? ResistanceAgainst(MainPlayer player) =>
        Choose(player) is { } skill && TryResistance(skill, out var element) ? element : null;

    /// <inheritdoc/>
    // (A trap needs no free line from the character: it shoots from where it stands. Kessra walked round one of the dead after another for "a clear shot" at Blood Raven;
    // run4414 09:22:52-09:22:56, 29 December 2026.)
    public bool StopsAtFirstHit(MainPlayer player, Monster target) => Choose(player, target) is { } skill ? !PassOver.Contains(skill) : TrapNow(player) is null;

    /// <inheritdoc/>
    public bool StopsAtFirstHit(MainPlayer player) => Choose(player) is { } skill ? !PassOver.Contains(skill) : TrapNow(player) is null;

    /// <inheritdoc/>
    public async Task AttackAsync(MainPlayer player, Monster target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        // (Where a slow start's time goes: the choice, the aim, and the collector's pauses meanwhile.)
        var pausedBefore = GC.GetTotalPauseDuration();
        var skill = Choose(player, target);
        var choosing = watch.ElapsedMilliseconds;
        // (How long one has stood still, with what is cast at it: the share of Meteors among them is read from these lines.)
        if (Motion.StillFor(target) is var still && still > SorceressMeteorTactics.LongStill && TableOf(player).Contains(SkillId.Meteor) && player.Skills.ContainsKey(SkillId.Meteor))
            Log($"{skill?.ToString() ?? "The staff"} at {target.Class} {target.Id.Value}, standing still for {still.TotalSeconds:F0} s"
                + (skill == SkillId.Meteor ? "." : $" (no Meteor: {(Cooling(SkillId.Meteor) ? "cooling down" : !_mana.CanCast(player, SkillId.Meteor, false) ? "not the mana" : "not usable on it, or one Meteor would be more than it needs")})."));
        // At the height that puts this kind of monster under the cursor, so the cast goes at it; with the input hook in,
        // the cast goes at the target held as the hovered unit (below) wherever the cursor is, and the height is not
        // looked for on the screen (four hover probes for each new kind of monster: a second standing before the
        // first cast at a Devilkin, a Dark Stalker, a Ghost).
        // (Which of the two: the IScreenAim's AimHeightFor; stage 36: the seam's.)
        var height = _aim.AimHeightFor(target);
        if (watch.ElapsedMilliseconds > 150)
            Log($"Slow attack start: {watch.ElapsedMilliseconds} ms choosing and aiming at {target.Class} ({choosing} ms choosing, "
                + $"{(GC.GetTotalPauseDuration() - pausedBefore).TotalMilliseconds:0} ms of it the collector's pauses; the choice's parts: {_chooseLaps}).");
        // (A Meteor at their own feet, on their mercenary's spot, or where a pack will be when it falls: the CrowdBlast's.)
        if (Tactics is { } before)
        {
            await before.BeforeAttackAsync(player, cancellationToken).ConfigureAwait(false);
            // (That cast may have been the very skill: the game casts no other yet, so the next best meanwhile.)
            if (skill is { } same && Cooling(same))
                skill = Choose(_player.Player(), target);
        }

        // A trapper with no skill besides their traps lays one by the target, as the trap tactic does, wherever this attack is
        // asked from (one pressing them, one at arm's length): a swing is no attack of theirs. (Kessra, the Trap Assassin with
        // 26 attack rating, swung 12 times at a Tainted beside them for nothing and 9 at an Arach, run3822 23:13:46-23:14:11,
        // 21 December 2026.)
        if (skill is null && Traps is { } traps && TrapNow(player) is { } trap)
        {
            var trapper = _profiles.For(player);
            var ground = Grid?.GridHere();
            var spot = (ground is null ? null : TrapPlacement.Spot(player.Position, target.Position, ground, trapper.Style.CastRange, TrapPlacement.Reach(_reader.Database, trap))) ?? target.Position;
            _selected = trap;
            if (TrapPlacement.Missing(trap, target.Position, TrapPlacement.Seeing(_reader.ReadTraps(), target.Position, ground), trapper.Style.Traps, TrapPlacement.Reach(_reader.Database, trap)) > 0)
            {
                Aims?.Aimed(trap, spot, blow: false);
                if (await traps.AtSpotAsync(player, spot, trap, "SkillTableAttack", cancellationToken).ConfigureAwait(false))
                    return;
            }
            else
            {
                // (Why the character waits, once a target every 3 s: where their traps stand from it and how far it is from them. A Grotesque
                // waited on for 12 s with five of theirs standing was not hurt, run3830 01:47:49-01:48:01, 22 December 2026.)
                if (_waitTold is not { } told || told.Target != target.Id || Now() - told.At > TimeSpan.FromSeconds(3))
                {
                    _waitTold = (target.Id, Now());
                    var standing = _reader.ReadTraps();
                    Log($"{target.Class} {target.Id}: waiting by {standing.Count} of their traps, {player.Position.DistanceTo(target.Position):F0} from them, "
                        + $"its life {target.LifePercent}%; they stand at {string.Join(", ", standing.Select(t => $"{t.Class} {t.Position.DistanceTo(target.Position):F0}"))} from it.");
                }

                await _clock.DelayAsync(LayTraps.Wait, "SkillTableAttack", cancellationToken: cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        // (Stage 43: a melee build swings, the target held, walking into reach; a caster's staff stays the click below.)
        // (Stage 44: with no skill to swing, their aura held on the right button meanwhile, Might or Holy Fire.)
        // (A caster with no skill the character can pay for swings the same way, the target held: their staff's or dagger's click aimed by
        // the screen alone was not taken, run3607 19 December 2026, a Warlock out of mana clicking 33 times in 12 s at a Fallen
        // that was never hit.)
        // (Not a cast of a hand-to-hand build: a War Cry is a spell, no swing. Clicked every 120 ms with rounds that ended on the clock, Brakka stood
        // 100 to 250 ms between one and the next, 12 in 11.2 s at Radament where a cast takes half a second; run4147 05:15:56, 26 December 2026.)
        var spell = _profiles.For(player).Style.Kind == CombatKind.Melee && skill is { } cry && _reader.Database.SkillTraits.Find(cry) is { IsCast: true };
        if (_melee is not null && !spell && _profiles.For(player) is var profile && (profile.Style.Kind == CombatKind.Melee || skill is null || profile.Skills.Strikes.Contains(skill.Value)))
        {
            _selected = skill;
            Aims?.Aimed(skill ?? SkillId.None, target.Position, blow: true);
            await _melee.SwingAsync(player, target, skill, profile.AuraFor(player), cancellationToken).ConfigureAwait(false);
            // (Only a round whose misses were unlikely, under one in twenty by their chance to hit and the attacks the game made:
            // two bolts at a 50% chance miss a quarter of the time, and that is no defect.)
            // (Counted over the rounds at one target: eleven rounds took nothing off a Carver, and none alone was unlikely enough to be told,
            // run3943 19:23:18-19:23:31, 23 December 2026.)
            var hurt = _reader.ReadMonsters().FirstOrDefault(m => m.Id == target.Id) is not { } after || after.LifePercent < target.LifePercent;
            var missed = hurt ? 0 : _melee.Attacks
                + (_missed is { } earlier && earlier.Target == target.Id && Now() - earlier.At < TimeSpan.FromSeconds(3) ? earlier.Attacks : 0);
            _missed = (target.Id, missed, Now());
            if (!hurt && _melee.Swings >= 5
                && (_melee.Attacks == 0 || Hits is not { } chances || Math.Pow(1 - chances.ChanceToHit(player, target), missed) < 0.05))
                Log($"Swung at {target.Class} {target.Id.Value} for nothing: {missed} attacks since it was last hurt; the last round {_melee.LastRound}"
                    + (Hits is { } hits ? $", their chance to hit it {hits.ChanceToHit(player, target):P0} (attack rating {hits.AttackRating(player):F0}, dexterity {player.GetStat(StatId.Dexterity) ?? 0}, its defence {hits.PowerOf(player, target)?.Defense.ToString() ?? "unknown"})" : "") + ".");
            return;
        }

        if (skill is null)
        {
            Aims?.Aimed(SkillId.None, target.Position, blow: true);
            _aim.Aim(player.Position, target.Position, height);
        }
        else if (skill is { } chosen)
        {
            // (One on the left button is cast with the aura up on the right one: Blessed Hammer has Concentration's damage only so.)
            var onLeft = await _caster.SelectLeftAsync(chosen, SkillSelectTiming.InFight, "ClassCombat.Select", cancellationToken).ConfigureAwait(false);
            if (!onLeft)
                await SelectAsync(_caster, _keys, player, chosen, cancellationToken).ConfigureAwait(false);
            else if (_profiles.For(player).AuraFor(player) is { } aura)
                await SelectAsync(_caster, _keys, player, aura, cancellationToken).ConfigureAwait(false);
            _selected = chosen;
            // A burst of casts, a click every 90 ms (40 ms plus the click's 50 ms settle; a click during a cast is ignored,
            // so the next cast starts at most 90 ms after the last one ends, not 190 as at 140 ms: a cast takes
            // about half a second), each aimed where the target is now, until it dies or for at most 0.9 s; the fight's
            // checks (other monsters, the line, potions) between bursts.
            var deadline = Now().AddMilliseconds(900);
            var aim = target;
            // The target held as the game's hovered unit for the burst: each cast goes at it by its id, wherever its
            // selection box is (the pixel aimed at missed tall Oblivion Knights). The aim stays on it too, for a game
            // that drops the hover.
            // (Unless it walks across their view: then the cast goes at the ground where it and the missile meet, and the
            // target is not held, or the game would turn the cast back to where it stands.)
            // (A storm for one running up to them falls in front of the character, where it will be.)
            // (And what takes a while to come down on one that walks goes where it will stand by then.)
            var inFront = SkillCooldowns.FallOf(chosen) is { Ticks: > 0 } fall ? FallsAhead(player, target, fall)
                : _reader.Database.SkillTraits.Find(chosen)?.AtItsSpot is { Ticks: > 0 } rains ? StormBefore(player, target, rains) : null;
            var lead = inFront is { } spot ? new ShotLead.Aim(spot, 0, TimeSpan.Zero, TimeSpan.Zero) : Lead?.For(player, target, chosen);
            var onGround = lead is null ? OnOpenGround(player, target, chosen) : null;
            lead ??= onGround;
            IDisposable? held = null;
            void AimAt(MainPlayer from)
            {
                if (lead is null)
                    held ??= Hold(_targeter, target);
                else
                {
                    held?.Dispose();
                    held = null;
                }

                _aim.Aim(from.Position, lead?.At ?? aim.Position, lead is null ? height : 0);
                Aims?.Aimed(chosen, lead?.At ?? aim.Position);
            }

            using var release = new Released(() => held?.Dispose());
            AimAt(player);
            // A stream (Arctic Blast) goes on while the button is held: held for the burst, the aim following the target.
            // (And any spell on the right button that need not cool down: held, each cast follows the last with no click to wait for. Brakka's War Cry went
            // from one in 0.93 s to two and three; run4147 and run4148, 26 December 2026.)
            var streaming = !onLeft && _reader.Database.SkillTraits.Find(chosen) is { } trait && (trait.Held || (trait.IsCast && Casts.CooldownOf(chosen) <= TimeSpan.Zero))
                ? _input as IButtonHold : null;
            using var button = streaming?.HoldRight();
            // Nothing at arm's length when the burst starts: it stops once something steps up (Andariel closing in),
            // for the fight to step back from it.
            // (One who fights hand to hand has them there by choice.)
            var clearAtStart = !spell && !_monsters.Enemies(player.Position, 3).Any();
            // (For one who fights from afar, from when it is as good as there: the burst ends with the cast then under way, and the fight steps back. Held to 3 off, a
            // Doom Knight of Lord De Seis's guard ran up over the whole of one, run4048 01:10:07, 25 December 2026.)
            bool RunUpTo(MainPlayer at) => _monsters.Enemies(at.Position, 30).Any(m => Kite.RunsUp(_monsters, at, m));
            var noneRunsUp = ForCombatKinds.RangedKinds.Contains(_profiles.For(player).Style.Kind) && !RunUpTo(player);
            // (Nor over a pack that gathers, nor a unique's hard blow about to land, whether it was on its way as the burst began or not: that cast, then the
            // fight's step out. A second of casts at one beside them while seven came round, the hop out broken into by their blows, 100 % to 50 %, and dead a second
            // later; Hephasto the Armorer ran up over 1.5 s of casts, 79 % to 10 %; run4242 10:02:22 and 10:01:22, 27 December 2026.)
            bool PackAt(MainPlayer at) => _monsters.Enemies(at.Position, OutOfThePack.Close).Count() >= OutOfThePack.PackByBoss;
            var fromAfar = ForCombatKinds.RangedKinds.Contains(_profiles.For(player).Style.Kind);
            var noPackYet = fromAfar && !PackAt(player);
            var breathed = DiabloBeamDodge.Breathes(target);
            var manaBefore = player.GetStat(StatId.Mana) ?? 0;
            var sign = new CastSign(player, _mana.ManaCostOf(player, chosen), Casts.CooldownOf(chosen) > TimeSpan.Zero, CastSign.NewMissileOf(Casts.TraitOf(chosen), _reader.ReadMissiles));
            var refused = new List<string>(); // (their mode at each click that cast nothing)
            var asked = false; // (whether another was looked for instead, once)
            var untaken = 0; // (the clicks in a row that began nothing, the character standing and nothing cooling)
            var (stood, began) = (false, false); // (whether the character stood, and a cast of this burst's own began after it)
            Shots?.Aimed(_player.Player(), chosen, aim, lead?.At ?? aim.Position, starts: true);
            // What a burst at a boss came to: the casts the mana says went, and what the character was doing at each look.
            // (Diablo lost 190 life, one Bone Spear, a second of attacking where a cast takes 0.6 s; run3928 16:08-16:09, 23 December 2026.)
            // (And one that took nothing off any other: two Bone Archers of the Jail in Hell stood through eight bursts of Tornado each, eleven and twelve seconds
            // under the pack's arrows, and nothing told whether they missed or were shrugged off; run4379 21:20:26-21:20:49, 28 December 2026.)
            var looked = new BurstLook(manaBefore);
            using var told = new Released(() =>
            {
                var after = _reader.ReadMonsters().FirstOrDefault(m => m.Id == target.Id);
                Shots?.WentBy(player.Position, target, after, Casts.TraitOf(chosen) is { Wanders: true } ? looked.Nearest : null);
                if (target.Type is MonsterType.Unique || after is not null && after.LifePercent >= target.LifePercent)
                    Log($"{chosen} at {target.Class}: {looked.Casts} casts in {(Now() - deadline).TotalMilliseconds + 900:F0} ms, {(lead is null ? "at it" : onGround is null ? "led" : $"at the open ground before it, {lead.At.DistanceTo(aim.Position):F0} off it")}, {aim.Position.DistanceTo(player.Position):F0} away, gone {after?.Position.DistanceTo(aim.Position) ?? 0:F0} from there since, its life "
                        + $"{target.LifePercent}% -> {after?.LifePercent ?? 0}%; {looked}.");
            });
            while (true)
            {
                Shots?.Aimed(player, chosen, aim, lead?.At ?? aim.Position);
                if (streaming is not null)
                    streaming.FollowHeld();
                else if (onLeft)
                    _input.ShiftLeftClick();
                else
                    _input.RightClickStandingStill();
                if (lead is not null && inFront is null && onGround is null)
                    Lead?.Shot(aim, chosen, lead);
                await _clock.DelayAsync(CastClick, "ClassCombat.Attack", cancellationToken).ConfigureAwait(false);
                Lead?.Look();
                // (Stage 50: a skill with a cooldown (Abyss) is cast once: the burst ends, and the next chooses another
                // until it is over; the cast's animation is under way meanwhile, the next burst's first clicks wait it out.)
                var me = _player.Player();
                looked.Add(me);
                if (Casts.CooldownOf(chosen) > TimeSpan.Zero)
                {
                    // (Clicked on until their mana says it went: one click alone, during the cast before, was lost.)
                    if (!sign.Went(me))
                    {
                        began |= stood && !me.IsIdle;
                        stood |= me.IsIdle;
                        refused.Add($"{me.Mode}{(me.States.Contains(StateId.Cooldown) ? "/cooling" : "")}");
                        untaken = !began && me.Mode == Standing && !me.States.Contains(StateId.Cooldown) ? untaken + 1 : 0;
                        var never = untaken >= SkillCooldowns.UntakenClicks;
                        // (Standing, two clicks not taken, and the game showing them waiting: another of theirs meanwhile, when one is ready.)
                        if (!asked && refused.Count >= 2 && me.Mode == Standing && me.States.Contains(StateId.Cooldown))
                        {
                            asked = true;
                            Casts.Refused(chosen, TimeSpan.FromSeconds(me.CastingFrames / 25.0));
                            if (Choose(me, target) is { } other && other != chosen)
                                return;
                        }

                        // (A cast that has begun is seen to its end: the mana goes in its middle. The burst's first half passes in the cast before, and all 64
                        // Abysses "not cast" that had begun were left with 4 to 6 looks at theirs, some 0.4 s; the game showed one cooling right after,
                        // run4164 11:55:28, 26 December 2026.)
                        if (!never && (Now() < deadline || (began && !me.IsIdle && Now() < deadline.AddSeconds(me.CastingFrames / 25.0))))
                            continue;
                        // (Never cast: no blast is on its way and nothing cools. Noted as cast, it was left for a fire that never came:
                        // 10 of the 15 that "lived through what was to kill it" had all their life, a Crush Biest at run3884 00:05:14.)
                        Log($"{chosen} at {target.Class} {target.Id.Value} was not cast in {refused.Count} clicks: modes {string.Join(",", refused)}, right skill {me.RightSkill}, states [{string.Join(", ", me.States)}], "
                            + $"mana {sign.MostMana}, {target.Position.DistanceTo(me.Position):F0} away, life {me.LifePercent}%, moved {me.Position.DistanceTo(player.Position):F0}, from {me.Position} to {target.Position}"
                            + $"{(Grid?.GridHere() is { } here ? $", the ground between {(here.IsLineClear(me.Position, target.Position) ? "walkable" : "not walkable")}, there {(here.IsWalkable(target.Position) ? "walkable" : "not")}" : "")}, {FreeGround(target.Position)}.");
                        // (Another skill at this spot, or this one from elsewhere.)
                        if (began || never)
                            Casts.RefusedFrom(chosen, me.Position, target.Position);
                        return;
                    }

                    Casts.Cast(chosen, lead?.At ?? aim.Position);
                    // (What the game refuses such a spell for is not known: every refused spot had blocked ground within three steps, 17 of 17 at
                    // run4161 and run4162, 26 December 2026. The spots it takes tell whether that is the reason.)
                    Log($"{chosen} went at {target.Class} {target.Id.Value}, {target.Position.DistanceTo(me.Position):F0} away, at {lead?.At ?? aim.Position}{(inFront is null ? "" : SkillCooldowns.FallOf(chosen) > TimeSpan.Zero ? ", where it will be when it falls" : ", in front of the character: it runs up to them")}, {FreeGround(lead?.At ?? aim.Position)}.");
                    return;
                }

                _flinches.Note(me);
                // Past the deadline: back to the fight's checks only while a cast is under way (they then overlap it),
                // at most 600 ms later. (Ended on the deadline with them already standing, the checks before the next
                // burst left them idle about 250 ms, some 2,000 times a night.)
                if (Now() >= deadline && (!me.IsIdle || Now() >= deadline.AddMilliseconds(600)))
                    return;
                await _upkeep.Value.DrinkIfNeededAsync(me, cancellationToken).ConfigureAwait(false);
                // (The character stands still to cast: somewhere else now, the character was stepped out of fire, and the burst ends.)
                if (_player.Player().Position.DistanceTo(me.Position) >= 3)
                    return;
                if (_reader.ReadMonsters().FirstOrDefault(m => m.Id == aim.Id) is not { } now || now.LifePercent == 0)
                    return;
                if (clearAtStart && _monsters.Enemies(me.Position, 3).Any())
                    return;
                // (Diablo begins to breathe lightning: out of its line at once (DiabloBeamDodge), not after the second of casts.)
                if (fromAfar && !breathed && DiabloBeamDodge.Breathes(now))
                    return;
                breathed = DiabloBeamDodge.Breathes(now);
                if (fromAfar && !me.IsIdle && sign.Went(me)
                    && (noneRunsUp && RunUpTo(me) || noPackYet && PackAt(me) || _monsters.HardUniqueWithin(me, me.CastingFrames / 25.0)))
                    return;
                // (Looked at with each click: the shots that kill it are on their way, and the next would be wasted.)
                Shots?.Look(me);
                if (Shots?.Enough(me, now) == true)
                    return;
                aim = now;
                // (And one that bursts where it lands: ten Fire Blasts in a row took nothing off a Storm Caster standing 11 off by the parapet of the Chaos Sanctuary's bridge,
                // 85 % to 60 % and up again, and seventeen of nineteen hurt the one beside it; run4495 05:45:20-05:45:51, 30 December 2026.)
                if (Casts.TraitOf(chosen) is { } thrown && (thrown.Wanders || thrown.Area))
                    looked.Near(me.Position, now, _reader.ReadMissiles().Where(m => m.Name is { } made && thrown.Missiles.Contains(made, StringComparer.OrdinalIgnoreCase)));
                Observe([now]);
                Motion.Read([now]); // (one that stopped meanwhile is not led any more)
                lead = Lead?.For(me, now, chosen);
                onGround = lead is null ? OnOpenGround(me, now, chosen) : null;
                lead ??= onGround;
                AimAt(me);
            }
        }

        _input.LeftClick();
        // (Until the blow has begun and is over, their mode back to standing; 250 ms, the fixed wait it was, caps it all: a
        // click that walks them up to it first, or one the game did not take.)
        var clicked = _clock.Time.GetTimestamp();
        await _clock.UntilAsync(() => !_player.Player().IsIdle, GameFrames.ClickTaken, "ClassCombat.Attack", cancellationToken).ConfigureAwait(false);
        if (TimeSpan.FromMilliseconds(250) - _clock.Time.GetElapsedTime(clicked) is var left && left > TimeSpan.Zero)
            await _clock.UntilAsync(() => _player.Player().IsIdle, left, "ClassCombat.Attack", cancellationToken).ConfigureAwait(false);
    }

    // The right skill made the one given, by its key: pressed until it is (polled every 15 ms, at most 150 ms). (Stage 20
    // of the architecture's migration: the select is the library's SkillCaster, SkillSelectTiming.InFight.)
    internal static async Task SelectAsync(ISkillCaster caster, SkillKeyBinder keys, MainPlayer player, SkillId chosen, CancellationToken cancellationToken)
    {
        // The key selected something else: the game's hotkeys changed under the bot (a new game loads the saved ones).
        if (await caster.SelectRightAsync(player, chosen, SkillSelectTiming.InFight, "ClassCombat.Select", cancellationToken).ConfigureAwait(false) is RightSkillSelection.NotSelected)
            await keys.KeyFailedAsync(chosen, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // The target held as the game's hovered unit until disposed (stage 69: was the seam's HoldHover, the bot's
    // HoveredUnitOverride.Holding(Monster, id); the targeter's Hold is that with the hook, and holds nothing without it).
    internal static IDisposable Hold(IUnitTargeter targeter, Monster target) =>
        targeter.Hold(new UnitRef(UnitType.Monster, target.Id, target.Position));

    // A burst's casts, each a fall of the mana, and the character's modes one after another with the looks each lasted.
    private sealed class BurstLook(int mana)
    {
        private readonly List<(object Mode, int Looks)> _modes = [];
        private int _mana = mana;

        public int Casts { get; private set; }

        // How near each missile that wanders came to the target, by the looks: one that never touches it does nothing.
        // (Eight Tornados in a row took nothing off an Urdar 5 off, nine nothing off a Ghoul Lord 4 off; run4397 03:08:42, run4396 02:54:42, 29 December 2026.)
        private readonly Dictionary<UnitId, double> _nearest = [];

        // The way the two of them that began nearest went, from the caster: whether they fly by, are thrown back or never leave.
        // (Twenty-three bursts at a Hell Whip 4 off, the line clear and none of some sixty Tornados nearer to it than where it began; run4405 05:26:27-05:26:51,
        // 29 December 2026.)
        private readonly Dictionary<UnitId, List<Point>> _ways = [];
        private Point _towards;

        // How near the nearest of them came; null when none was seen.
        public double? Nearest => _nearest.Count > 0 ? _nearest.Values.Min() : null;

        public void Near(Point caster, Monster target, IEnumerable<Missile> missiles)
        {
            _towards = new Point(target.Position.X - caster.X, target.Position.Y - caster.Y);
            foreach (var missile in missiles)
            {
                if (!_ways.TryGetValue(missile.Id, out var way))
                    _ways[missile.Id] = way = [];
                way.Add(new Point(missile.Position.X - caster.X, missile.Position.Y - caster.Y));
                _nearest[missile.Id] = Math.Min(_nearest.GetValueOrDefault(missile.Id, double.MaxValue), missile.Position.DistanceTo(target.Position));
            }
        }

        public void Add(MainPlayer player)
        {
            var now = player.GetStat(StatId.Mana) ?? 0;
            if (now < _mana)
                Casts++;
            _mana = now;
            if (_modes.Count > 0 && _modes[^1].Mode.Equals(player.Mode))
                _modes[^1] = (_modes[^1].Mode, _modes[^1].Looks + 1);
            else
                _modes.Add((player.Mode, 1));
        }

        public override string ToString() => "modes " + string.Join(", ", _modes.Select(m => $"{m.Mode} x{m.Looks}"))
            + (_nearest.Count > 0 ? $"; the missiles came within {string.Join("/", _nearest.Values.Select(d => d.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)))} of it" : "")
            + (_ways.Count > 0 ? $"; it stood {_towards.X},{_towards.Y} from them, they flew {string.Join(" | ", _ways.Values.OrderBy(w => w[0].DistanceTo(new Point(0, 0))).Take(2).Select(w => string.Join(" ", w.Take(10).Select(p => $"{p.X},{p.Y}"))))}" : "");
    }

    private sealed class Released(Action release) : IDisposable
    {
        public void Dispose() => release();
    }

    // How often a burst clicks to cast: once a frame of the game (a click during a cast is ignored, none is wasted).
    private static readonly TimeSpan CastClick = GameFrames.One;

    /// <summary>
    /// The attack skill to use now: of the class's skills that can be cast and selected (the right skill already, or
    /// on a key), those the target does not resist almost fully; the strongest (the table's order) with at least 4
    /// points (or as many as the best has). Null for the left skill.
    /// </summary>
    /// <remarks>
    /// Then, of their skills of the same family, the one that does best against this target (<see cref="Economy"/>); and when
    /// that one does not reach the target from where the character stands but another does, that one (<see cref="FromHere"/>).
    /// </remarks>
    public SkillId? Choose(MainPlayer player, Monster? target = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var chosen = ByTable(player, target, out var usable);
        if (target is not null && StrikeAt(player, target, otherwise: chosen) is { } strike)
            return strike;
        var best = chosen is { } skill && target is not null && Economy is { } economy && usable.Contains(skill) ? economy.Best(player, skill, target, usable) : chosen;
        return best is { } pick && target is not null ? FromHere(player, target, pick, usable) : best;
    }

    // The hand-to-hand skill of a build that fights from afar, at a monster within reach of it: at one with no pack round it, or when nothing else
    // can be cast.
    // (Sereth, with twice the points in Charged Strike, threw only Lightning Fury, a javelin each, until none was left; run4172-4173, 26 December 2026.)
    private SkillId? StrikeAt(MainPlayer player, Monster target, SkillId? otherwise)
    {
        var profile = _profiles.For(player);
        if (profile.Skills.Strikes is not { Count: > 0 } strikes || !InReach(player, target, Math.Max(1, profile.Style.AttackRange) + (LifeShare.IsBoss(target) ? UponThem : 0))
            || otherwise is not null && _monsters.Enemies(target.Position, 6).Count(m => !_monsters.IsImmune(player, m)) >= 3)
            return null;
        foreach (var skill in strikes)
            if (player.Skills.TryGetValue(skill, out var points) && points.Learned > 0 && WeaponCasts(skill) && _mana.CanCast(player, skill, false)
                && (player.RightSkill == skill || _caster.KeyFor(skill) is not null) && !Casts.WasRefused(skill) && SkillHurts(player, skill, target))
                return skill;
        return null;
    }

    // How much farther off than a swing's reach a boss is struck: one that far off is upon the character already, the strike's click walks the last step, and a boss's
    // body keeps its middle, which is what is measured, out of the reach.
    // (Duriel, three subtiles wide, stood 3.6 to 4.5 off and was thrown Lightning Fury for 88 s, 99 % to 31 % of its life, one in a hundred a second and two trips for
    // mana, where Charged Strike took 45 in a hundred of Andariel's in 11 s; run4178 15:29:49-15:32:09, 26 December 2026.)
    private const int UponThem = 3;

    private bool InReach(MainPlayer player, Monster target, int reach) => Grid?.GridHere() is { } ground
        ? MeleePositioning.InReach(player.Position, target.Position, reach, ground) : player.Position.DistanceTo(target.Position) <= reach;

    // A skill that reaches the target from where the character stands, rather than a walk closer to cast the best one: the walk is time
    // the character does not shoot, and a monster that comes at them meets them on the way. The best one when it reaches, when none
    // other does, or when the target is beyond their build's range anyway (a walk is needed whatever the character casts). Of those that
    // reach, the first in the order of worth, if it does at least half of what the best does to this one.
    // (Hephasto in Hell, 18 December 2026, runs 3549-3550: hopped 20 away from them, the character walked back to 13 for a Frozen Orb,
    // whose orb flies 14, with Fire Ball reaching 20 in their hands; they met them on the way, and the character left the game at 46%,
    // losing 370 a second, five times over.)
    private SkillId FromHere(MainPlayer player, Monster target, SkillId best, IReadOnlyList<SkillId> usable)
    {
        var cap = _profiles.For(player).Style.CastRange;
        var away = player.Position.DistanceTo(target.Position);
        var traits = _reader.Database.SkillTraits;
        int Reach(SkillId skill) => CastReach.Of(traits.Find(skill), cap);
        if (away > cap || Reach(best) >= away)
            return best;
        foreach (var other in usable)
            if (other != best && Reach(other) >= away && WorthBeside(player, target, other, best))
                return other;
        return best;
    }

    // Whether <paramref name="other"/> does at least half of what <paramref name="best"/> does to the target (by the damage,
    // the hits a cast and the target's resistance; with no measure of damage, any that is not resisted is taken).
    private bool WorthBeside(MainPlayer player, Monster target, SkillId other, SkillId best)
    {
        if (Damage?.Value is not { } damage || _profiles.For(player).Skills.HitsPerCast is not { Count: > 0 } hits)
            return true;
        double Worth(SkillId skill) => AttackWorth.Of(damage, player, skill, hits.GetValueOrDefault(skill, 1),
            TryResistance(skill, out var by) ? _monsters.Resistance(player, target, by) : 0);
        return Worth(other) * 2 >= Worth(best);
    }

    /// <summary>
    /// Their strongest skill that hits all round where it lands (their table's order), with points in it, that the character can cast now:
    /// to lay ahead where monsters will come out. Null when the character has none.
    /// </summary>
    public SkillId? AreaSkillToLay(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return TableOf(player).FirstOrDefault(s => AreaSkills.Contains(s) && player.Skills.TryGetValue(s, out var points) && points.Learned > 0
            && _mana.CanCast(player, s, false) && (player.RightSkill == s || _caster.KeyFor(s) is not null) && WeaponCasts(s)) is var skill && skill != default ? skill : null;
    }

    /// <summary>Weighs their skills of one family against the target's life, resistance and defence; none: the table's choice stands.</summary>
    public SkillEconomy? Economy { get; init; }

    /// <summary>Their chance to hit a monster, told beside a round of blows that took nothing off it; null: not told.</summary>
    public SkillOnTarget? Hits { get; init; }

    /// <summary>The cast of a trap at a spot, for a trapper with nothing else to cast (null: the character swings, as any other).</summary>
    public SkillCast? Traps { get; init; }

    /// <summary>The level the character is on, where their traps go by the target (null: at the target itself).</summary>
    public IPlayerGrid? Grid { get; init; }

    // How far from the target what lands on the ground may come down for its burst to reach it (a Fire Blast's radius: skills.txt's Param1, missiles.txt's sHitPar1).
    private const int BurstReaches = 5;

    /// <summary>
    /// Where to throw what goes off only on open ground (<see cref="Data.SkillTrait.LandsOnGround"/>) at a target standing on ground that cannot be walked on: the open ground nearest
    /// to it, of two as near the one nearer to the character; null: at the target itself, or none within the burst's reach.
    /// </summary>
    // (A Storm Caster on the ledge beside the Chaos Sanctuary's hall: sixteen Fire Blasts in 12 s, all of them flown to it and eleven come to nothing, 47 % to 58 % of its life as it
    // healed, and given up; run4496 06:20:05-06:20:16, 30 December 2026. On every side of it, not only before it: three steps beside the floor, 20 thrown for nothing; run4502
    // 08:18:30-08:18:42. Of twelve no Fire Blast hurt that night, ten hovered off the floor, and of 82 hurt, 78 were on it.)
    internal static Point? OpenGroundBefore(MapGrid grid, Point from, Point target)
    {
        if (grid.IsWalkable(target))
            return null;
        Point? nearest = null;
        for (var dx = -BurstReaches; dx <= BurstReaches; dx++)
        {
            for (var dy = -BurstReaches; dy <= BurstReaches; dy++)
            {
                var at = new Point(target.X + dx, target.Y + dy);
                if (at.DistanceTo(target) <= BurstReaches && grid.IsWalkable(at)
                    && (nearest is not { } best || (at.DistanceTo(target), at.DistanceTo(from)).CompareTo((best.DistanceTo(target), best.DistanceTo(from))) < 0))
                    nearest = at;
            }
        }

        return nearest;
    }

    // Whether the skill goes off only on open ground and none is near enough to the target for its burst to reach it.
    // (Four fights of 12 to 15 s with one eight steps out over the lava, 100 % of its life at each one's end; run4502 08:19:13-08:20:25, 30 December 2026.)
    // (Never of one that stands nowhere, weighed before it is met: MonsterQueries.IsImmuneAnywhere.)
    private bool ComesToNothing(MainPlayer player, Monster target, SkillId skill) =>
        target.Position != default && _reader.Database.SkillTraits.Find(skill) is { LandsOnGround: true } && Grid?.GridHere() is { } grid && !grid.IsWalkable(target.Position)
        && OpenGroundBefore(grid, player.Position, target.Position) is null;

    private ShotLead.Aim? OnOpenGround(MainPlayer player, Monster target, SkillId skill) =>
        _reader.Database.SkillTraits.Find(skill) is { LandsOnGround: true } && Grid?.GridHere() is { } grid && OpenGroundBefore(grid, player.Position, target.Position) is { } at
            ? new ShotLead.Aim(at, 0, TimeSpan.Zero, TimeSpan.Zero) : null;

    // Whether the skill's missile runs along the ground and something on its way there cannot be walked on.
    private bool StopsShort(MainPlayer player, Monster target, SkillId skill) =>
        Grid is { } level && _reader.Database.SkillTraits.Find(skill) is { AlongTheGround: true }
        && !level.GridHere().IsLineClear(player.Position, target.Position, CastReach.GroundBlocks);

    /// <summary>Whether something on the ground between <paramref name="from"/> and the target stops an attack of the character's that runs along it, which would hurt the target.</summary>
    /// <param name="player">The character.</param>
    /// <param name="target">What the character casts at.</param>
    /// <param name="from">Where the character would stand.</param>
    public bool GroundStops(MainPlayer player, Monster target, Point from) =>
        Grid is { } level && !level.GridHere().IsLineClear(from, target.Position, CastReach.GroundBlocks)
        && TableAt(player, target) is { } table && table.Any(s => player.Skills.TryGetValue(s, out var points) && points.Learned > 0
            && _reader.Database.SkillTraits.Find(s) is { AlongTheGround: true } && SkillHurts(player, s, target));

    // How far in front of the character a storm falls for one that runs up to them, and how much farther off it is by then out of a storm cast at it.
    private const int StormInFront = 4;
    private const int OutOfTheStorm = 4;

    // How far from its middle a storm still kills.
    private const int StormReach = 5;

    /// <summary>
    /// Where a storm that rains on for a while goes for one on its way to the character: in front of them, where it will stand; null for one
    /// that stays, that is not there by the time half of it has rained, that is so near that it is under it either way, or that has the mercenary before it.
    /// </summary>
    // (Each hop from Duriel was followed by a Blizzard at them, 16 off; they were beside the character a second later. Eight Blizzards took 1 % of their life in
    // 30 s; run4204 01:34:25-01:34:55, 27 December 2026.)
    internal Point? StormBefore(MainPlayer player, Monster target, TimeSpan rains)
    {
        var off = target.Position.DistanceTo(player.Position);
        // (One that blows up as it dies has to die out of its burst's reach, wherever in the storm: two Undead Soul Killers died 2 and 4 off in a storm 4 in
        // front of the character, 411 and 277 of 882 life in half a second, and the character with them; run4207 02:25:29, 27 December 2026.)
        var inFront = _monsters.ExplodesOnDeath(target) ? (int)Math.Ceiling(MonsterStrength.BlastReach) + 1 + StormReach : StormInFront;
        if (off <= inFront + OutOfTheStorm || !MonsterQueries.OnTheMove(target) || off - _monsters.Comes(target, rains.TotalSeconds / 2) > inFront
            || _reader.ReadMonsters().Any(m => m.IsMercenary && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(target.Position) < off - inFront))
            return null;
        var spot = new Point(player.Position.X + (int)Math.Round((target.Position.X - player.Position.X) * inFront / off),
            player.Position.Y + (int)Math.Round((target.Position.Y - player.Position.Y) * inFront / off));
        return Grid?.GridHere() is { } grid && !(grid.IsWalkable(spot) && grid.IsLineClear(player.Position, spot)) ? player.Position : spot;
    }

    /// <summary>Where one on the move will stand when what falls on it comes down (a Meteor, 2.4 s); null for one that stands, or whose way is not known.</summary>
    internal Point? FallsAhead(MainPlayer player, Monster target, TimeSpan fall)
    {
        if (Motion.VelocityOf(target) is not { } velocity || velocity == (0, 0))
            return null;
        // (It leaves their hands half way through the cast.)
        var ahead = fall + TimeSpan.FromSeconds(player.CastingFrames / 2.0 / 25);
        var fronts = _reader.ReadMonsters().Where(m => m.IsMercenary && m.GetStat(StatId.Life) > 0).Select(m => m.Position).Prepend(player.Position).ToList();
        // (A forecast that ends in a wall or behind one is no place for it.)
        return new BlastForecast(Motion).PositionIn(target, ahead, fronts) is { } there
            && (Grid?.GridHere() is not { } grid || (grid.IsWalkable(there) && grid.IsLineClear(player.Position, there))) ? there : null;
    }

    // How much free ground lies round a spot, for the log.
    private string FreeGround(Point at)
    {
        if (Grid?.GridHere() is not { } ground)
            return "the ground unread";
        const int Most = 8;
        for (var steps = 0; steps <= Most; steps++)
        {
            for (var x = -steps; x <= steps; x++)
            {
                for (var y = -steps; y <= steps; y++)
                {
                    if (!ground.IsWalkable(new Point(at.X + x, at.Y + y)))
                        return $"blocked ground {steps} from it";
                }
            }
        }

        return $"free ground {Most} round it";
    }

    // The mode of a character who stands and does nothing (outside a town).
    private const int Standing = 1;

    // The table's choice, and the skills the character could cast at the target now.
    private SkillId? ByTable(MainPlayer player, Monster? target, out IReadOnlyList<SkillId> castable)
    {
        castable = [];
        // (The time of each part, for a slow attack start's line: none showed in run2254's 105 kills, so which part it is
        // when one comes is read here, not guessed.)
        var laps = System.Diagnostics.Stopwatch.StartNew();
        _chooseLaps = "";
        void Lap(string part) => _chooseLaps += $"{part} {laps.ElapsedMilliseconds} ms, ";
        if (TableAt(player, target) is { Count: > 0 } table)
        {
            var usable = table
                .Select((skill, order) => (Skill: skill, Order: order))
                .Where(s => _mana.CanCast(player, s.Skill, false) && (player.RightSkill == s.Skill || _caster.KeyFor(s.Skill) is not null))
                // (Stage 47: cast with the weapon in their hands: no arrow from a javelin, none from a bow without a quiver.)
                .Where(s => WeaponCasts(s.Skill))
                // (Stage 49: a trap is laid at a spot by LayTraps, never cast in a burst at the target: a burst would lay one
                // after another past the game's cap. No build before had a trap in its table.)
                .Where(s => !TrapPlacement.IsTrap(s.Skill))
                .Where(s => target is null || !TryResistance(s.Skill, out var element) || _monsters.Resistance(player, target, element) < 95)
                .ToList();
            // One that runs along the ground is no choice at a target with ground between that cannot be walked on, while the character
            // has another. (Before the cooldowns: with that other one cooling, it is waited for.)
            // (27 Firestorms and Fissures at a Storm Caster hovering behind a ledge 5 away, the fires ending at the ledge, two
            // mana potions and 17.5 s for 9% of its life, run3870 19:52:08-26, 22 December 2026.)
            if (target is not null && usable.Exists(s => !StopsShort(player, target, s.Skill) && !ComesToNothing(player, target, s.Skill)))
                usable.RemoveAll(s => StopsShort(player, target, s.Skill) || ComesToNothing(player, target, s.Skill));
            // Hammers that end at the wall beside them before they come round to the one at arm's length, or pass it by, are no attack on it
            // (the steps onto their way come before any attack: MoveIntoReach): the weapon is swung instead. (Between a chasm, the dead and
            // the mercenary, 13 hammers past a Corpulent 3 south, run3963 23:28:34-46. Pinned with a hut at their back by three Zakarumites, 32 hammers in 45 s and not one hurt, run3962
            // 23:08:37-23:09:09, 23 December 2026.)
            // (Not while they come to another round them: pinned by twelve, nine blows at an Urdar took 18 % of its life in 12 s, and none of the
            // others was hurt meanwhile; run3964 23:56:18-31.)
            // (Nor in a crowd in the open, where a hammer that passes this one flies on through the rest: the sceptre swung four times at a champion
            // Oblivion Knight with nine about, 8 % of its life for 40 % of theirs; run4142 03:33:13-18, 26 December 2026.)
            if (target is not null && Grid is { } ground && usable.Exists(s => s.Skill == SkillId.BlessedHammer)
                && HammerPositioning.MissOneBeside(player.Position, target.Position, ground.GridHere())
                && !_monsters.Enemies(player.Position, HammerPositioning.HitRange).Any(m => HammerPositioning.Passes(player.Position, m.Position, ground.GridHere()))
                && !(HammerPositioning.IsOpen(player.Position, ground.GridHere())
                    && _monsters.Enemies(player.Position, HammerPositioning.CrowdWithin).Count(m => !_monsters.IsImmune(player, m)) >= HammerPositioning.CrowdAbout))
                usable.RemoveAll(s => s.Skill == SkillId.BlessedHammer);
            // (Stage 50: a skill whose cooldown since its last cast is not over (Abyss) waits: another is cast meanwhile.)
            // (With no other that hurts this one it is the one clicked on until it goes: a Frozen Orb at a fire immune, whom the character
            // would walk up to with their staff for the second it cools down.)
            // (Another is cast meanwhile only where its cast ends before the cooling one is back: else it holds the better one
            // up. Their cast from their faster cast rate, the cooldown from the skill's table.)
            var oneCast = TimeSpan.FromSeconds(player.CastingFrames / 25.0);
            // (Each by its own time: one nearly back is no reason to click on another with two seconds to go. And one the game refused a moment
            // ago is left for the others, whatever the table says.)
            bool Refused(SkillId skill) => Casts.WasRefused(skill) || (target is not null && Casts.WasRefusedFrom(skill, player.Position, target.Position));
            if (usable.Exists(s => !Cooling(s.Skill) && !Refused(s.Skill)))
                usable.RemoveAll(s => Casts.CoolsFor(s.Skill) > oneCast || Refused(s.Skill));
            // (A build of two elements: the order is what each does to this one, so every rule below picks by it.)
            var measured = false;
            if (target is not null && _profiles.For(player).Skills.HitsPerCast is { Count: > 0 } hits && Damage?.Value is { } damage)
            {
                measured = true;
                usable = [.. usable.OrderByDescending(s => AttackWorth.Of(damage, player, s.Skill, hits.GetValueOrDefault(s.Skill, 1), TryResistance(s.Skill, out var by) ? _monsters.Resistance(player, target, by) : 0))
                    .Select((s, order) => (s.Skill, order))];
            }

            // One alone that direct casts finish within two seconds gets those: what falls from above comes down after it. (Duriel at 0 % of their
            // life: a Meteor, 2.4 s in the air, instead of the one Fire Ball left to do; the character was at 24 % before it fell and left
            // the game, run4019 19:33:47-49, 24 December 2026.)
            if (target is not null && Finisher is { } finisher && usable.Exists(s => !Delayed(s.Skill)) && usable.Exists(s => Delayed(s.Skill))
                && !_monsters.Enemies(target.Position, 6).Any(m => m.Id != target.Id) && finisher.ByDirectCasts(player, target))
                usable.RemoveAll(s => Delayed(s.Skill));

            // One that a storm did next to nothing to where it stands, beside a wall, is shot at instead. (Eight Blizzards on a Bone Mage one step from a wall,
            // 42 mana each, for 7 % of its life in 18 s, its three archers shooting meanwhile; run4195 00:00:47-00:01:05, 27 December 2026.)
            if (target is not null && Shots?.MissesThere(target) == true && usable.Exists(s => !Delayed(s.Skill)))
                usable.RemoveAll(s => Delayed(s.Skill));

            Lap("usable");
            // What the class's own rules want at this one before all else (a Meteor at one standing still), when it can be cast, and does something
            // beside the best: a Blizzard Sorceress's first point in Meteor is no reason to leave their cold at 20.
            if (target is not null && (Tactics as IAttackPreference)?.Prefers(player, target) is { } preferred && usable.Any(s => s.Skill == preferred)
                && WorthBeside(player, target, preferred, usable[0].Skill))
                return preferred;
            // (Stage 36: the Meteor only at a pack standing still is the SorceressMeteorTactics' Allows.)
            // (But at one that stands there, when nothing else of theirs hurts it, what the rules keep for a pack is cast at it alone: a Blizzard Sorceress
            // swung the staff at a Gargoyle Trap, immune to cold, 26 times in 28 s for 18 % of its life; run4194 23:29:04-32, 26 December 2026.)
            // (Nor only at one that stands: it goes where a walking one will be. The Zombies of Hell's Den of Evil, immune to cold, were left alone 83 times in seven
            // minutes, one of them at 1 % of its life, and the cave was left with twelve of them alive; run4209 02:36:12-02:42:43, 27 December 2026.)
            if (Tactics is { } tactics && (target is null || usable.Exists(s => tactics.Allows(s.Skill, target))))
                usable.RemoveAll(s => !tactics.Allows(s.Skill, target));
            castable = [.. usable.Select(s => s.Skill)];
            Lap("Meteor");
            // The strongest skill (the table's order) once it has a few points: 4, or as many as the best has.
            int Points(SkillId skill) => player.Skills.TryGetValue(skill, out var points) ? points.Learned : 0;
            // A pack round the target (three or more within 5): a skill that hits them all (Fire Ball's blast), with any
            // points in it; one at a time is too slow against a crowd.
            // (Also four or more within 10 of them: a crowd closing in from several sides was fought with Fire Bolt, one at
            // a time, because they were weak.)
            if (target is not null && (_monsters.Enemies(target.Position, 6).Count() >= 3 || _monsters.Enemies(player.Position, 10).Count() >= 4)
                && usable.Where(s => (AreaSkills.Contains(s.Skill) || AroundCharacter.Contains(s.Skill)) && Points(s.Skill) > 0 && WorthBeside(player, target, s.Skill, usable[0].Skill)).OrderBy(s => s.Order).Select(s => (SkillId?)s.Skill).FirstOrDefault() is { } area)
                return area;
            Lap("pack");
            // A weak target (a normal monster or a minion more than 5 levels under them, little experience): the cheapest
            // skill with points that hurts it (Fire Bolt rather than Fire Ball): mana saved for what is a danger.
            // (Not one it resists more than half of: run 2628, a Burning Dead in Nightmare, 75% fire resistance, 13 s of
            // Fire Bolts with 181 mana to spare for 15% of its life, its pack at them meanwhile.)
            if (target is { Type: MonsterType.Normal or MonsterType.Minion } && !_monsters.GivesExperience(player, target)
                // (Nor one that raises the others: 17.5 s and 10 attacks, Fire Bolts among them, for half an Unraveler's life.)
                && !_monsters.IsSummoner(target)
                && usable.Where(s => Points(s.Skill) > 0 && HurtsWeakOnes(TryResistance(s.Skill, out var element) ? _monsters.Resistance(player, target, element) : 0)).OrderBy(s => _mana.ManaCostOf(player, s.Skill)).Select(s => (SkillId?)s.Skill).FirstOrDefault() is { } cheap)
                return cheap;
            var most = usable.Select(s => Points(s.Skill)).DefaultIfEmpty(0).Max();
            // (With what each does to this one measured, the points are in the measure: the first is the strongest, few as they may be.)
            var ready = usable.Where(s => Points(s.Skill) >= (measured ? Math.Min(1, most) : Math.Min(4, most)) || _profiles.For(player).Skills.FromOnePoint.Contains(s.Skill)).OrderBy(s => s.Order).ToList();
            if (ready.Count > 0)
                return ready[0].Skill;
            if (target is not null && table.Any(s => player.Skills.ContainsKey(s) && WeaponCasts(s)))
                return null; // every attack skill the character has is resisted: the left skill
        }

        // No table for the class, or nothing of it usable: the right skill when it is an attack that can be paid for.
        // (An attack by the skill's own row: a new Necromancer's right button holds their wand's Raise Skeleton, cast at Zombies and Fallen
        // for a minute and a half, not one hurt, run3890 06:55:33-06:57:16, 23 December 2026; without one, the wand is swung.)
        // (Nor one the hands hold no weapon for: Lightning Fury "cast" with none for 30 s, run4175 14:23:37, 26 December 2026.)
        return player.RightSkill is not (SkillId.AttackSkill or SkillId.None) && WeaponCasts(player.RightSkill)
            && _reader.Database.SkillTraits.Find(player.RightSkill) is not { Attacks: false } && _mana.CanCast(player, player.RightSkill, false)
            ? player.RightSkill
            : null;
    }

    /// <summary>Whether the cheapest skill does for a weak monster with this resistance (percent) to it, or the strongest is wanted.</summary>
    public static bool HurtsWeakOnes(int resistance) => resistance <= 50;

    /// <inheritdoc/>
    // (A trapper's trap is an attack as well. Kessra, whose table past the respec has only traps, left every monster of Nightmare's first
    // levels with two others about as one "no skill of theirs hurts", 18 in two minutes at full mana, and killed them with the same traps
    // once they stood alone; run4094 13:40:01-13:41:52, 25 December 2026.)
    public bool Melees(MainPlayer player, Monster target) =>
        Choose(player, target) is null && !(TrapNow(player) is { } trap && SkillHurts(player, trap, target));

    // The trap a trapper can lay now, or null.
    private SkillId? TrapNow(MainPlayer player) =>
        Traps is { } traps && _profiles.For(player) is { Style.Kind: CombatKind.Trapper } trapper
            ? TrapPlacement.SkillFrom(trapper.Skills.Attacks, s => player.Skills.TryGetValue(s, out var p) && p.Learned > 0
                && _mana.CanCast(player, s, false) && traps.CanSelect(player, s))
            : null;

    /// <summary>True when one of the class's attack skills can hurt the monster (it does not resist it almost fully).</summary>
    public bool CanHurt(MainPlayer player, Monster target)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        if (TableAt(player, target) is not { Count: > 0 } table)
            return true;
        // (Stage 47: the skills their weapon casts. None of them at all, at level 1 before their first point or with a weapon
        // for none: the character swings or throws with the left skill, which this table does not judge; before, every monster was
        // "immune to every attack" to a new build at level 1.)
        var character = table.Where(s => player.Skills.ContainsKey(s) && WeaponCasts(s)).ToList();
        return character.Count == 0 || character.Any(s => SkillHurts(player, s, target) && (target.Type is MonsterType.SuperUnique || Survival.DefaultSurvivalPolicy.ActBosses.Contains(target.Class) || !IsSideline(player, s, character)));
    }

    // A skill does less than this share of what the build's best does, before any resistance, is no attack to fight with.
    private const double Sideline = 0.1;

    // (Three points in Meteor beside a Blizzard of 20 made the Huntresses, immune to cold, monsters to fight: 100 s among thirty of them, until the mana and
    // the mercenary were gone; run4195 23:47:42-23:49:33, 26 December 2026. Not said of a boss, who stands in the fire: the same Meteors took a cold enchanted
    // Radament from 89 % to their death in 45 s, 23:51:51-23:52:36. A pack's own leader is no such boss: two hops into the line of five Bone Archers for a
    // shot at theirs, cold enchanted, and 92 % of a life gone in 10 s; run4194 23:35:03-13.)
    private bool IsSideline(MainPlayer player, SkillId skill, IReadOnlyList<SkillId> all)
    {
        // (A build whose skills are not measured against each other has one element: all of its attacks count.)
        if (Damage?.Value is not { } damage || _profiles.For(player).Skills.HitsPerCast is not { Count: > 0 } hits)
            return false;
        double Worth(SkillId of) => AttackWorth.Of(damage, player, of, hits.GetValueOrDefault(of, 1), 0);
        return Worth(skill) < Sideline * all.Max(Worth);
    }

    /// <summary>Whether <paramref name="skill"/> hurts <paramref name="monster"/>: it is not immune to what the skill deals, nor where that comes to nothing.</summary>
    /// <param name="player">Them, with what their gear and curses take off a resistance.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="monster">The monster, with its resistances.</param>
    public bool SkillHurts(MainPlayer player, SkillId skill, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        return (!TryResistance(skill, out var element) || _monsters.Resistance(player, monster, element) < 95) && !ComesToNothing(player, monster, skill);
    }

    /// <inheritdoc/>
    public int Resisted(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        // (The attacks the character plays with, as Choose has them: at least 4 points, or as many as the best. A point on the way to
        // another skill is no attack.)
        var character = TableAt(player, monster).Where(s => player.Skills.TryGetValue(s, out var points) && points.Learned > 0 && WeaponCasts(s)).ToList();
        var most = character.Select(s => (int)player.Skills[s].Level).DefaultIfEmpty(0).Max();
        var skills = _profiles.For(player).Skills;
        return character.Where(s => skills.Ready(s, player.Skills[s].Level, most)).Select(s => TryResistance(s, out var element) ? _monsters.Resistance(player, monster, element) : 0).DefaultIfEmpty(0).Min();
    }

    /// <summary>
    /// The one list of skills the bot binds to hotkeys (stage 20 of the architecture's migration, replacing the three of
    /// Bot.BindSkillKeys, the quests' town visit and D2_BIND): the class's attack skills, Teleport (the one way of moving
    /// that needs a skill today) and the Tome of Town Portal. A skill the character does not have is skipped when bound.
    /// </summary>
    /// <remarks>Teleport here is the default movement's (Teleport and the walk); the bot asks with its own mobilities' skills.</remarks>
    public static IReadOnlyList<SkillId> SkillsToBind(CharacterClass characterClass) =>
        SkillsToBind(characterClass, [SkillId.Teleport]);

    /// <summary>
    /// The one list of skills to bind (stage 41 of the architecture's migration): the class's attack skills, the skills their ways
    /// of moving cast (<paramref name="mobilitySkills"/>, the movement's RequiredSkills: Teleport only when a mobility
    /// needs it, none when the character only walks) and the Tome of Town Portal.
    /// </summary>
    public static IReadOnlyList<SkillId> SkillsToBind(CharacterClass characterClass, IEnumerable<SkillId> mobilitySkills) =>
        SkillsToBind(CharacterProfileProvider.Default.For(characterClass), mobilitySkills);

    /// <summary>
    /// The one list of skills to bind for <paramref name="profile"/> (stage 43 of the architecture's migration): what the build
    /// casts (<see cref="CharacterProfile.SkillsToBind"/>: the attack skills, then the buffs and the summons), the skills
    /// their ways of moving cast and the Tome of Town Portal. For a build without buffs or summons, the attack skills as
    /// before.
    /// </summary>
    public static IReadOnlyList<SkillId> SkillsToBind(CharacterProfile profile, IEnumerable<SkillId> mobilitySkills)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return SkillHotkeys.BindList(profile.SkillsToBind(), mobilitySkills);
    }

    // The points another attack has when one of a single point is only their filler.
    private const int RealAttack = 10;

    /// <summary>
    /// The same for the character as they are: an attack of a single point, in a build with a real one, goes behind everything else the build casts,
    /// as the keys are eight and what is last goes without.
    /// </summary>
    // (Meteor got its first point, the ninth skill, and Static Field, last of the list, lost its key to Ice Bolt: 26 attacks took 29 % of Duriel in 30 s, 1 % each,
    // where a cast of Static Field takes 6 % of what is left; none was cast in fourteen runs, run4191 22:52:38 to run4204 01:34:55, 27 December 2026.)
    internal static IReadOnlyList<SkillId> SkillsToBind(CharacterProfile profile, IEnumerable<SkillId> mobilitySkills, MainPlayer? player)
    {
        var all = SkillsToBind(profile, mobilitySkills);
        if (player is null)
            return all;
        // (A buff another has taken the place of needs no key: they are eight.)
        var replaced = profile.Buffs.Where(b => b.IsReplacedFor(player) && !b.ForRuns).Select(b => b.Skill).ToHashSet();
        // (Nor does a summon the character has a better one for.)
        replaced.UnionWith(profile.Summons.Where(s => s.AsLearned(player) is not null).SelectMany(s => s.AllSkills.Where(o => o != s.AsLearned(player)!.Skill)));
        all = replaced.Count == 0 ? all : [.. all.Where(s => !replaced.Contains(s))];
        int Points(SkillId skill) => player.Skills.TryGetValue(skill, out var points) ? points.Learned : 0;
        // (A summon that waits, called once in a while, goes behind the trap by the dead, wanted in every fight, and borrows its key: SkillKeyBinder.LenderFor.)
        if (profile.Immunity.AtCorpse is { } blast && Points(blast) > 0)
        {
            var waits = profile.Summons.Where(s => !s.InFight).SelectMany(s => s.AllSkills).ToHashSet();
            all = [.. all.Where(s => !waits.Contains(s)), .. all.Where(waits.Contains)];
        }

        // (Nor one for a run alone, which borrows the key of the buff it stands in for: last of all.)
        var runs = profile.Buffs.Where(b => b.ForRuns && b.IsReplacedFor(player)).Select(b => b.Skill).ToHashSet();
        if (runs.Count > 0)
            all = [.. all.Where(s => !runs.Contains(s)), .. all.Where(runs.Contains)];
        var attacks = profile.Skills.Attacks.Concat(profile.Phases.SelectMany(p => p.Skills.Attacks)).ToHashSet();
        if (!attacks.Any(a => Points(a) >= RealAttack))
            return all;
        // Of an element whose real attack falls from above (and cools down after), the one shot straight that there is fills the time between: it goes for
        // no filler. A second straight one of another element makes room for it, as the first does its work.
        // (Flayers immune to cold were given a Meteor every 1.2 s, 2.4 s in the air, and nothing between, where Fire Ball does 200 to all by the target
        // twice in that time, by the Meteor's own points and the gear's; it had no key, Ice Blast had, beside a Glacial Spike of 20 points: 87 s, 19 dead,
        // all potions drunk; run4211 03:08:31-03:09:59, 27 December 2026.)
        bool Straight(SkillId skill) => attacks.Contains(skill) && Points(skill) > 0 && SkillCooldowns.FallOf(skill) == TimeSpan.Zero;
        var between = all.FirstOrDefault(s => Straight(s) && Points(s) == 1 && Elements.TryGetValue(s, out var element)
            && all.Any(o => Points(o) >= RealAttack && SkillCooldowns.FallOf(o) > TimeSpan.Zero && Elements.TryGetValue(o, out var its) && its == element)
            && !all.Any(o => Straight(o) && Points(o) > 1 && Elements.TryGetValue(o, out var its) && its == element));
        bool Second(SkillId skill) => between != default && Straight(skill) && Points(skill) < RealAttack && Elements.TryGetValue(skill, out var element)
            && all.Any(o => Straight(o) && Points(o) >= RealAttack && Elements.TryGetValue(o, out var its) && its == element);
        bool Filler(SkillId skill) => skill != between && attacks.Contains(skill) && !mobilitySkills.Contains(skill) && (Points(skill) == 1 || Second(skill));
        return [.. all.Where(s => !Filler(s)), .. all.Where(Filler)];
    }

    /// <inheritdoc/>
    public SkillId? Selected => _selected;
}
