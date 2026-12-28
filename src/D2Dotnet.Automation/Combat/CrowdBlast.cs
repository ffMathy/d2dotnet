using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>When a blast is called down on their own spot, or on their mercenary's (<see cref="CrowdBlast"/>).</summary>
public sealed record CrowdBlastOptions
{
    /// <summary>The spells cast at a spot whose blast comes down a moment later and hurts neither them nor their mercenary, best first (then any other of theirs that does: <see cref="SkillCooldowns.CoverOf"/>).</summary>
    public IReadOnlyList<SkillId> Blasts { get; init; } = [SkillId.Meteor, SkillId.Blizzard];

    /// <summary>So many it takes at the least: more than three.</summary>
    public int Crowd { get; init; } = 4;

    /// <summary>How near to them one closing in counts, in subtiles.</summary>
    public int Near { get; init; } = 8;

    /// <summary>How near one counts whether it comes closer or not: it is at them already.</summary>
    public int AtArmsLength { get; init; } = 3;

    /// <summary>How near to the mercenary one counts.</summary>
    public int NearMercenary { get; init; } = 5;

    /// <summary>How far from them the mercenary may be.</summary>
    public int Reach { get; init; } = RangedPositioning.CastRange;

    /// <summary>The mercenary has not moved for longer than this: they hold them where the blast falls.</summary>
    public TimeSpan MercenaryStill { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>So many must stand in the blast as it comes down for one aimed ahead of them: the one shot at and two others.</summary>
    public int Ahead { get; init; } = 3;

    /// <summary>One that stands for longer than this will stand there still when the blast comes down.</summary>
    public TimeSpan Still { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>One that raises others stands to do so: it need not have stood as long.</summary>
    public TimeSpan RaiserStill { get; init; } = TimeSpan.FromMilliseconds(400);

    /// <summary>With another this near to them the character sees to that one first, not to those that stand.</summary>
    public int Dangerous { get; init; } = 6;

    /// <summary>How far from where it comes down the blast hits, in subtiles (one less than skills.txt's 6 for the Meteor).</summary>
    public int Radius { get; init; } = 5;

    /// <summary>
    /// How long after a blink (a Teleport, any class's) a blast goes where those coming at them will be, one of them enough: the
    /// user's rule, "every time the character teleports, a Meteor on themselves while monsters are headed towards them".
    /// </summary>
    public TimeSpan AfterHop { get; init; } = TimeSpan.FromSeconds(1.5);

    /// <summary>The skill's level at the least (a level 1 Meteor hurts next to nothing, and its cast holds them there).</summary>
    public int MinimumLevel { get; init; } = 10;
}

/// <summary>
/// Monsters closing in on them, more than three: a blast called down on their own spot (a Meteor), where they stand when it
/// falls. The same on their mercenary's, when they stand and hold them, and on the spot where three or more will be as it
/// comes down, going on as they go (<see cref="BlastForecast"/>); and one on each place where some stand still or one
/// stands that raises the others. Their spells hurt neither of them.
/// </summary>
public sealed class CrowdBlast : IAttackTactics
{
    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;
    private readonly MonsterMotionTracker _motion;
    private readonly HeartbeatPlayer _player;
    private readonly SkillMana _mana;
    private readonly ISkillCaster _caster;
    private readonly SkillKeyBinder _keys;
    private readonly IScreenAim _aim;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly SkillCooldowns _cooldowns;
    private readonly CrowdBlastOptions _options;
    private readonly ILogger _logger;
    private readonly BlastForecast _forecast;

    // The last one aimed ahead, until it has come down: what came of it is logged.
    private (BlastForecast.Spot Spot, DateTimeOffset Lands)? _aimedAhead;

    /// <summary>The blasts of <paramref name="options"/>, cast at the ground.</summary>
    /// <param name="reader">The mercenary.</param>
    /// <param name="monsters">The enemies about and what they resist.</param>
    /// <param name="motion">Which come closer, and how long the mercenary stood.</param>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="mana">Whether the character has the mana.</param>
    /// <param name="caster">Selects the spell by its key.</param>
    /// <param name="keys">Binds the keys again when one did not select its spell.</param>
    /// <param name="aim">The aim at the spot.</param>
    /// <param name="input">The click.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="cooldowns">The game's waits between two casts, shared with their attack.</param>
    /// <param name="options">When (the defaults when null).</param>
    /// <param name="logger">The log lines.</param>
    public CrowdBlast(GameReader reader, MonsterQueries monsters, MonsterMotionTracker motion, HeartbeatPlayer player, SkillMana mana, ISkillCaster caster, SkillKeyBinder keys,
        IScreenAim aim, IGameInput input, IGameClock clock, SkillCooldowns cooldowns, CrowdBlastOptions? options = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(cooldowns);
        (_reader, _monsters, _motion, _player, _mana, _caster, _keys, _aim, _input, _clock, _cooldowns) =
            (reader, monsters, motion, player, mana, caster, keys, aim, input, clock, cooldowns);
        _forecast = new BlastForecast(motion);
        (_options, _logger) = (options ?? new CrowdBlastOptions(), logger ?? NullLogger.Instance);
    }

    /// <summary>Their shots on their way: no blast is called down for those they will kill (null: none is known of).</summary>
    public ShotsInFlight? Shots { get; init; }

    /// <inheritdoc/>
    public bool Allows(SkillId skill, Monster? target) => true;

    // What a hop takes after the cast.
    private const double HopTakes = 0.3;

    /// <summary>
    /// Whether the character stands where something burns or comes down (null: never): the hop is the way out of it then, and nothing is cast first.
    /// </summary>
    // (Under a Night Lord's meteor at Travincal, 0 off its middle, a Blizzard was cast before the hop out: 61 to 43 % as it landed; run4232 07:48:06, 27 December 2026.)
    public Func<MainPlayer, bool>? InHarmsWay { get; init; }

    /// <summary>Where the game casts a blast at all (null: anywhere).</summary>
    public SpotLine? Line { get; init; }

    /// <summary>Where each cast is aimed is told through it (the overlay's lines to their targets); none: not told.</summary>
    public AttackAims? Aims { get; init; }

    /// <summary>Their level's walls, for the doorways a blast is cast on (null: none is looked for).</summary>
    public IPlayerGrid? Grid { get; init; }

    /// <summary>Where their last blink set them down (null: no blast follows a landing up).</summary>
    public BlinkLandings? Landings { get; init; }

    /// <summary>What a cast of each skill does by skills.txt: the blast is the one that does most to those about (null: the first of <see cref="CrowdBlastOptions.Blasts"/>).</summary>
    public Lazy<SkillDamage>? Damage { get; init; }

    /// <summary>Their profile, for how many times each blast hits one (null: once).</summary>
    public ICharacterProfileProvider? Profiles { get; init; }

    /// <inheritdoc/>
    public async Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        LogHowItWent();
        if (Blast(player, _monsters.Enemies(player.Position, _options.Reach + _options.NearMercenary).ToList()) is not { } skill)
            return false;
        var near = _monsters.Enemies(player.Position, _options.Reach + _options.NearMercenary).Where(m => _monsters.Resistance(player, m, SkillTableAttack.ResistanceOf(skill) ?? StatId.FireResist) < 95 && Shots?.Enough(player, m) != true).ToList();
        // (The cast holds them where the character stands: one that blows up as it dies is there before the character could hop. Durance of Hate 1,
        // 2026-12-14: a Meteor begun with a doll 11 off, which it ran in half a second.)
        if (_monsters.Enemies(player.Position, _options.Reach + _options.NearMercenary)
            .Any(m => OutOfThePack.BlowsUpOnCharacter(_monsters, m, m.Position.DistanceTo(player.Position), player.CastingFrames / 25.0 + HopTakes)))
            return false;
        if (await AfterHopAsync(player, skill, near, cancellationToken).ConfigureAwait(false) is { } followed)
            return followed;

        // (Not with a boss about: the fight steps away from those beside them instead. A Meteor's cast beside a Doom Knight,
        // Infector of Souls on their way, was their last.)
        if (!_monsters.Enemies(player.Position, 30).Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique)
            && ClosingIn(player, near).ToList() is var closing && closing.Count >= _options.Crowd
            // (Nor those that blow up as they die: dead at their feet, they are what kills them. The Durance of Hate, 2026-12-14,
            // 10:30:03: four undead Stygian Dolls, 58% of their life to none within a second.)
            && !closing.Any(_monsters.ExplodesOnDeath))
            return await CastAsync(player, skill, player.Position, $"at their own feet: {Kinds(closing)} closing in on them", cancellationToken).ConfigureAwait(false);

        bool Lands(Point at) => at.DistanceTo(player.Position) <= _options.Reach && Line?.Open(skill, player.Position, at) != false;
        var them = _reader.ReadMonsters().Where(m => m.IsMercenary && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(player.Position) <= _options.Reach)
            .MinBy(m => m.Position.DistanceTo(player.Position));
        if (them is { } mercenary
            && _motion.StillFor(mercenary) is var still && still > _options.MercenaryStill
            && Lands(mercenary.Position)
            && near.Where(m => m.Position.DistanceTo(mercenary.Position) <= _options.NearMercenary).ToList() is var round && round.Count >= _options.Crowd && !round.Any(_monsters.ExplodesOnDeath))
            return await CastAsync(player, skill, mercenary.Position, $"on their mercenary's spot: {Kinds(round)} round them, and they have stood there for {still.TotalSeconds:F0} s", cancellationToken).ConfigureAwait(false);

        // A doorway between them and a crowd beyond it, some of them coming: the blast on the doorway, where they come through
        // one after the other (none twice while one still falls or burns there). Not with another at them.
        if (Grid is { } grid && !_monsters.Enemies(player.Position, _options.Dangerous).Any()
            && Chokepoint.Find(grid.GridHere(), player.Position, near.Where(m => !_monsters.ExplodesOnDeath(m)).ToList(), _options.Reach, _options.Crowd) is { } door
            && door.Beyond.Any(m => _motion.ComesCloser(m, door.Gap)) && Lands(door.Gap) && !_cooldowns.FallingOn(skill, door.Gap, _options.Radius))
            return await CastAsync(player, skill, door.Gap, $"on the doorway {door.Gap.DistanceTo(player.Position):F0} off them: {Kinds(door.Beyond)} on the other side, coming through it", cancellationToken).ConfigureAwait(false);

        // Where several will be when it comes down, though none of them is there yet.
        var fall = SkillCooldowns.FallOf(skill);
        // (The blast leaves their hands half way through the cast.)
        var ahead = fall + TimeSpan.FromSeconds(player.CastingFrames / 2.0 / 25);
        IReadOnlyCollection<Point> fronts = them is null ? [player.Position] : [player.Position, them.Position];
        // Those that stand where they are: a blast on each such place in turn, none twice while one is on its way there, before
        // anything else is shot at (the SummonersFirstSelector passes over those seen to meanwhile). Not with another at them.
        var standing = Standing(near).ToList();
        if (standing.Count > 0 && !_monsters.Enemies(player.Position, _options.Dangerous).Any()
            && _forecast.Best(standing.Where(m => !_cooldowns.SeenTo(m.Position)), ahead, _options.Radius, fronts, Lands) is { } place)
        {
            if (!await CastAsync(player, skill, place.At, $"at {Kinds(place.Hit)} standing there ({standing.Count(m => _cooldowns.SeenTo(m.Position))} of {standing.Count} that stand about have one on its way)", cancellationToken).ConfigureAwait(false))
                return false;
            if (fall > TimeSpan.Zero)
                _aimedAhead = (place, _clock.Time.GetUtcNow() + fall);
            return true;
        }

        if (fall == TimeSpan.Zero)
            return false;
        // (Those the one still falling will hit are not aimed at again.)
        var open = near.Where(m => _forecast.PositionIn(m, ahead, fronts) is { } there && !_cooldowns.FallingOn(skill, there, _options.Radius + 1));
        if (_forecast.Best(open, ahead, _options.Radius, fronts, Lands) is not { } spot
            // (Coming down on themselves it takes a crowd, as above: the cast holds them there while they come.)
            || spot.Hit.Count < (spot.At.DistanceTo(player.Position) <= _options.Radius ? _options.Crowd : _options.Ahead)
            || spot.At.DistanceTo(player.Position) <= _options.Near && spot.Hit.Any(_monsters.ExplodesOnDeath))
            return false;
        var moving = spot.Hit.Count(m => _motion.VelocityOf(m) is not (0, 0));
        if (!await CastAsync(player, skill, spot.At, $"where {Kinds(spot.Hit)} will be when it falls ({moving} of them on the move)", cancellationToken).ConfigureAwait(false))
            return false;
        _aimedAhead = (spot, _clock.Time.GetUtcNow() + fall);
        return true;
    }

    // What became of those the last one was aimed ahead of, read as it comes down: how good the forecast is.
    private void LogHowItWent()
    {
        if (_aimedAhead is not { } last || _clock.Time.GetUtcNow() < last.Lands)
            return;
        _aimedAhead = null;
        if (_clock.Time.GetUtcNow() - last.Lands > TimeSpan.FromSeconds(1))
            return; // (too late to tell where they stood)
        var now = _reader.ReadMonsters().Where(m => m.LifePercent > 0).ToDictionary(m => m.Id);
        var there = last.Spot.Hit.Count(m => now.TryGetValue(m.Id, out var alive) && alive.Position.DistanceTo(last.Spot.At) <= _options.Radius + 1);
        var gone = last.Spot.Hit.Count(m => !now.ContainsKey(m.Id));
        CombatLog.Line(_logger, $"The blast came down: of {last.Spot.Hit.Count} expected there {there} were, {last.Spot.Hit.Count - there - gone} were elsewhere, {gone} dead or out of sight.");
    }

    /// <summary>
    /// Those of <paramref name="enemies"/> a blast is for wherever they stand: one that has stood a while with two others in
    /// the blast (for fewer it is not worth its mana), and one that raises or makes others as soon as it stands.
    /// </summary>
    public IEnumerable<Monster> Standing(IReadOnlyCollection<Monster> enemies)
    {
        ArgumentNullException.ThrowIfNull(enemies);
        return enemies.Where(m => _motion.StillFor(m) is var still && Shots?.MissesThere(m) != true
            && (still > _options.RaiserStill && _monsters.IsSummoner(m)
                || still > _options.Still && enemies.Count(o => o.Position.DistanceTo(m.Position) <= _options.Radius) >= _options.Ahead));
    }

    /// <summary>Those of <paramref name="enemies"/> at them already, or near and nearer than a moment ago.</summary>
    public IEnumerable<Monster> ClosingIn(MainPlayer player, IEnumerable<Monster> enemies)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(enemies);
        return enemies.Where(m => m.Position.DistanceTo(player.Position) is var off
            && (off <= _monsters.StrikesFrom(m, _options.AtArmsLength) || off <= _options.Near && _motion.ComesCloser(m, player.Position)));
    }

    private bool Hurts(MainPlayer player, SkillId skill, Monster monster) =>
        SkillTableAttack.ResistanceOf(skill) is not { } by || _monsters.Resistance(player, monster, by) < 95;

    // The best blast the character knows well enough, has the mana for, and the game would cast now: of those, the one that does most to
    // those about by skills.txt (their points, synergies, masteries and the hits a cast lands, less what each resists), the order of
    // the options where none is known; one shared choice for every class's blasts.
    // (Those named first, then any other of theirs that comes down on a spot: a Druid's Fissure, a Warlock's Abyss.)
    internal SkillId? Blast(MainPlayer player, IReadOnlyCollection<Monster> about)
    {
        var usable = Usable(player, about);
        if (usable.Count < 2 || Damage?.Value is not { } damage || about.Count == 0)
            return usable.Count == 0 ? null : usable[0];
        var hits = Profiles?.For(player).Skills.HitsPerCast;
        return usable.Select((s, order) => (Skill: s, Order: order, Worth: about.Sum(m => AttackWorth.Of(damage, player, s, hits?.GetValueOrDefault(s, 1) ?? 1,
                SkillTableAttack.ResistanceOf(s) is { } by ? _monsters.Resistance(player, m, by) : 0))))
            .OrderByDescending(s => s.Worth).ThenBy(s => s.Order).First().Skill;
    }

    /// <summary>
    /// The blast that hits as soon as it is cast (a Blizzard, not a Meteor), when the game would cast it now and one cast where the most of them will be
    /// takes more than <paramref name="points"/>, what another cast in the same time would take: true when it was cast.
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="damage">What one cast of a skill takes off one of them.</param>
    /// <param name="points">What the other cast would take.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (Static Field was weighed against a Blizzard by the second, the Blizzard's wait counted, and won at each turn though the Blizzard was ready: seventeen
    // casts of it among the High Council of Hell and six Blizzards in 27 s, the game's wait being 1.8 s, and none of the eleven killed;
    // run4221 05:04:41-05:05:08, 27 December 2026.)
    internal async Task<bool> CastFirstAsync(MainPlayer player, Func<SkillId, Monster, double> damage, double points, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(damage);
        var about = _monsters.Enemies(player.Position, _options.Reach + _options.Radius).ToList();
        var release = TimeSpan.FromSeconds(player.CastingFrames / 2.0 / 25);
        var best = Usable(player, about).Where(s => SkillCooldowns.FallOf(s) == TimeSpan.Zero).Select(skill =>
        {
            bool Lands(Point at) => at.DistanceTo(player.Position) <= _options.Reach && Line?.Open(skill, player.Position, at) != false
                && !_cooldowns.FallingOn(skill, at, _options.Radius);
            var spot = _forecast.Best(about.Where(m => Hurts(player, skill, m)), release, _options.Radius, [player.Position], Lands);
            return (Skill: skill, Spot: spot, Points: spot?.Hit.Sum(m => damage(skill, m)) ?? 0);
        }).OrderByDescending(b => b.Points).FirstOrDefault();
        if (best.Spot is not { } to || best.Points <= points
            || to.At.DistanceTo(player.Position) <= _options.Near && to.Hit.Any(_monsters.ExplodesOnDeath))
            return false;
        return await CastAsync(player, best.Skill, to.At, $"at {Kinds(to.Hit)}, {best.Points:0} off them against {points:0} by the other cast", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether the game would not cast <paramref name="skill"/> just now: its own wait since the last cast is not over.</summary>
    internal bool Waits(SkillId skill) => _cooldowns.Cooling(skill);

    private List<SkillId> Usable(MainPlayer player, IReadOnlyCollection<Monster> about) =>
        _options.Blasts.Concat(player.Skills.Keys.Where(s => _cooldowns.CoverOf(s) > TimeSpan.Zero).Order()).Distinct().Where(s => player.Skills.TryGetValue(s, out var points) && points.Learned >= _options.MinimumLevel && !_cooldowns.Cooling(s)
                && _mana.CanCast(player, s, false) && (player.RightSkill == s || _caster.KeyFor(s) is not null)
                // (One the cooldown left alone does nothing to those immune to it: a Blizzard before each hop from the Zombies of Hell's Den of Evil, 42 mana
                // each, while the Meteor cooled down; run4209 02:48:18-24, 27 December 2026.)
                && (about.Count == 0 || about.Any(m => Hurts(player, s, m)))).ToList();

    /// <summary>
    /// Before a blink to <paramref name="landing"/>: with those chasing them fast enough to be at the landing by the time a blast
    /// cast there now comes down (or while it still rains there), it is cast there first, so they walk into it; otherwise
    /// nothing, and the blast follows the landing (<see cref="CrowdBlastOptions.AfterHop"/>). True when one was cast.
    /// </summary>
    /// <param name="player">Them, before the hop.</param>
    /// <param name="landing">Where the blink sets them down.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (The user, 15 December 2026: "when monsters move that fast, the character should always cast meteor on the spot the character's about to teleport
    // in, so that the monsters will still take damage, if possible. Or right after.")
    public async Task<bool> BeforeHopAsync(MainPlayer player, Point landing, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Area.IsTown() || Landings is null || InHarmsWay?.Invoke(player) == true)
            return false;
        // (Nor for those it does nothing to: ten Blizzards, 42 mana each, on Hell Witches immune to cold; run4071 07:49:01-07:49:36, 25 December 2026.)
        var about = _monsters.Enemies(player.Position, _options.Reach + _options.NearMercenary)
            .Where(m => _motion.ComesCloser(m, player.Position) && !_monsters.ExplodesOnDeath(m) && !_monsters.IsImmune(player, m)).ToList();
        // (Not with one at them already: the cast holds them among them, the hop out waiting on it.)
        if (about.Count == 0 || landing.DistanceTo(player.Position) > _options.Reach || _monsters.AtArmsLength(player.Position, _options.AtArmsLength).Any()
            // (Nor with one on its way whose blow lands before the cast and the hop are over: a Blizzard first with Geleb Flamefinger ten steps off, extra strong, the
            // character cursed, and one blow took 771 of their 979 life; run4221 05:19:32, 27 December 2026.)
            || _monsters.HeavyBlowWithin(player, player.CastingFrames / 25.0 + HopTakes)
            // (Nor with two or more at arm's length by the time the hop begins: their blows break it off. A Meteor first with two Urdars running up, the hop out took 1.3 s, 88 %
            // to 47 %; run4243 10:09:55-57, 27 December 2026. Of 1,249 steps back by a hop, those with a blast first took 731 ms, the others 359. The blast follows the landing.)
            || about.Count(m => m.Position.DistanceTo(player.Position) - _monsters.Comes(m, player.CastingFrames / 25.0) <= _monsters.StrikesFrom(m, _options.AtArmsLength)) >= 2
            || Blast(player, about) is not { } skill || Line?.Open(skill, player.Position, landing) == false
            // (The hop's mana kept: a blast's worth more left after it, a Meteor's 30-odd against a Teleport's 24.)
            || (player.GetStat(StatId.Mana) ?? 0) < 2 * _mana.ManaCostOf(player, skill))
            return false;
        about.RemoveAll(m => !Hurts(player, skill, m));
        var arrivals = about.Select(m => _monsters.Comes(m, 1) is > 0 and var pace
            ? Math.Max(0, m.Position.DistanceTo(landing) - _options.Radius) / pace : double.PositiveInfinity);
        if (!BlastBeforeHop(SkillCooldowns.FallOf(skill), _cooldowns.CoverOf(skill), TimeSpan.FromSeconds(player.CastingFrames / 2.0 / 25), arrivals))
            return false;
        if (!await CastAsync(player, skill, landing, $"at the spot the character hops to, before the hop: {Kinds(about)} chasing them will be there as it comes down", cancellationToken).ConfigureAwait(false))
            return false;
        Landings.BlastedAhead(landing);
        return true;
    }

    /// <summary>
    /// True when a blast cast at the landing now hurts those chasing them: one of them is within its reach by the time it comes
    /// down (<paramref name="fall"/> and the half of the cast before it leaves their hands), or while it goes on there
    /// (<paramref name="cover"/>: a Blizzard's rain).
    /// </summary>
    /// <param name="fall">How long it takes to come down (a Meteor's 2.4 s; zero for one that hits at once).</param>
    /// <param name="cover">How long it hits there from the cast (zero: only as it comes down).</param>
    /// <param name="release">The cast's time before it leaves their hands.</param>
    /// <param name="arrivals">In how many seconds each chaser is within its reach of the landing.</param>
    public static bool BlastBeforeHop(TimeSpan fall, TimeSpan cover, TimeSpan release, IEnumerable<double> arrivals)
    {
        ArgumentNullException.ThrowIfNull(arrivals);
        var lasts = ((fall > cover ? fall : cover) + release).TotalSeconds;
        return arrivals.Any(t => t <= lasts);
    }

    // Just set down by a blink, those headed for them: a blast where they will be as it comes down, one of them enough, once a
    // landing. Not with one at them already (the cast holds them among them) nor one that blows up as it dies. Null: not for this.
    // (The user's rule; Maxroll's "Meteor Sorceress": "continually cast either on top of or leading your targets", the fall's delay
    // counted.)
    private async Task<bool?> AfterHopAsync(MainPlayer player, SkillId skill, IReadOnlyCollection<Monster> near, CancellationToken cancellationToken)
    {
        if (Landings?.Fresh(_options.AfterHop) is null)
            return null;
        // (Nor with one on its way whose blow lands before the cast and the next hop are over, as before a hop: a Meteor first with Hephasto, extra fast and strong, running up
        // from 20 off, 94 % to 34 % in one blow; run4244 10:15:59-10:16:00, 27 December 2026.)
        if (_monsters.AtArmsLength(player.Position, _options.AtArmsLength).Any() || _monsters.HeavyBlowWithin(player, player.CastingFrames / 25.0 + HopTakes))
        {
            Landings.FollowedUp();
            return null;
        }

        var coming = near.Where(m => _motion.ComesCloser(m, player.Position) && !_monsters.ExplodesOnDeath(m) && !_monsters.IsImmune(player, m)).ToList();
        if (coming.Count == 0)
            return null;
        var ahead = SkillCooldowns.FallOf(skill) + TimeSpan.FromSeconds(player.CastingFrames / 2.0 / 25);
        bool Lands(Point at) => at.DistanceTo(player.Position) <= _options.Reach && Line?.Open(skill, player.Position, at) != false;
        if (_forecast.Best(coming, ahead, _options.Radius, [player.Position], Lands) is not { Hit.Count: > 0 } spot)
            return null;
        Landings.FollowedUp();
        var went = await CastAsync(player, skill, spot.At, $"after their hop, where {Kinds(spot.Hit)} headed for them will be when it falls ({spot.At.DistanceTo(player.Position):F0} off them)", cancellationToken).ConfigureAwait(false);
        if (went && SkillCooldowns.FallOf(skill) > TimeSpan.Zero)
            _aimedAhead = (spot, _clock.Time.GetUtcNow() + SkillCooldowns.FallOf(skill));
        return went;
    }

    // The mode of a character reeling from a blow.
    private const int Reeling = 4;

    // How long a cast is given to show in their mana, and how long blow after blow may put that off (then the fight looks again: a hop
    // out, a potion).
    private static readonly TimeSpan CastSeen = TimeSpan.FromMilliseconds(500), ReelsAtMost = TimeSpan.FromSeconds(1);

    /// <summary>Casts <paramref name="skill"/> at a spot, whoever is there: true when their mana says it went.</summary>
    /// <param name="player">Them.</param>
    /// <param name="skill">The spell.</param>
    /// <param name="at">The spot.</param>
    /// <param name="why">What for, for the log line.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> CastAsync(MainPlayer player, SkillId skill, Point at, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        await SkillTableAttack.SelectAsync(_caster, _keys, player, skill, cancellationToken).ConfigureAwait(false);
        Aims?.Aimed(skill, at);
        // (Against the most mana the character had meanwhile, not what the character had as the round began: what the character regains, the mercenary's
        // Meditation with it, hid the cost.)
        // Clicked on until their mana says it went (a click during the cast before is lost), half a second at the most from when they are free
        // to cast.
        // (Reeling from a blow, no cast begins: nine of the fourteen Static Fields that "did not go" on 24 December 2026 were cast as the reeling
        // ended, and given up on before the mana had fallen. Two in a row, and the spell was let be for 20 s beside Lister's pack; run4011 16:05:12.)
        var (cost, began) = (_mana.ManaCostOf(player, skill), _clock.Time.GetUtcNow());
        var sign = new CastSign(_player.Player(), cost, _cooldowns.CooldownOf(skill) > TimeSpan.Zero, CastSign.NewMissileOf(_cooldowns.TraitOf(skill), _reader.ReadMissiles));
        var deadline = began + CastSeen;
        var went = false;
        // (What the character was at while it was clicked, for one that does not go: 30 of 130 did not in run 2705, with the line open in 2706.)
        var seen = new List<string>();
        var untaken = 0;
        // (A cast of its own, begun from standing and over with nothing gone: the game refused it, and the next is refused as well. Three whole Meteors refused in 1.5 s with
        // Hephasto running up, 95 % to 45 %; run4244 10:13:39-41, 27 December 2026. In the logs of these days 27 such were clicked on for nothing, 8 went at a later one.)
        var (stood, begun, refused) = (false, false, false);
        while (!went && !refused && untaken < SkillCooldowns.UntakenClicks && _clock.Time.GetUtcNow() < deadline)
        {
            _aim.Aim(_player.Player().Position, at, 0);
            _input.RightClickStandingStill();
            // (A frame of the game between clicks: a click during a cast is ignored.)
            await _clock.DelayAsync(GameFrames.One, "CrowdBlast", cancellationToken).ConfigureAwait(false);
            var character = _player.Player();
            // (Nor while the cast before this one, or this one, is under way: half a second from the first click was over as Static Field had just begun behind a Blizzard;
            // run4233 08:21:42, 08:26:24, 27 December 2026.)
            if (character.Mode is Reeling or CastSign.Casting && _clock.Time.GetUtcNow() is var now && now - began < ReelsAtMost)
                deadline = now + CastSeen;
            went = sign.Went(character);
            untaken = character.IsIdle ? untaken + 1 : 0;
            refused = !went && begun && character.IsIdle;
            begun |= stood && character.Mode == CastSign.Casting;
            stood |= character.IsIdle;
            seen.Add($"{character.Mode}/{character.RightSkill}/{character.GetStat(StatId.Mana)}{(character.States.Contains(StateId.Cooldown) ? "/cooling" : "")}");
        }

        if (refused)
            _cooldowns.RefusedFrom(skill, _player.Player().Position, at);
        if (went)
        {
            _cooldowns.Cast(skill, at);
            // (Which spell their mana went on: Static Field's casts took 25% off none of those in its reach, run2778.)
            var after = _player.Player();
            CombatLog.Line(_logger, $"Cast as {skill} ({cost} mana): mode {after.Mode}, right hand {after.RightSkill}, left hand {after.LeftSkill}, mana {sign.MostMana} to {after.GetStat(StatId.Mana) ?? 0}, at each click {string.Join(", ", seen)}.");
        }
        CombatLog.Line(_logger, went ? $"{skill} {why}." : $"{skill} {why}: not cast, their mana did not fall ({at.DistanceTo(_player.Player().Position):F0} off, the line {(Line?.Open(skill, _player.Player().Position, at) == false ? "blocked" : "open")}, mana {sign.MostMana} at the most and it costs {cost}; what the character was at, the spell in their hand and their mana at each click: {string.Join(", ", seen)}; theirs coming down there: {_reader.ReadMissiles().Count(m => m.Position.DistanceTo(at) <= 2)}).");
        return went;
    }

    private static string Kinds(IReadOnlyCollection<Monster> monsters) =>
        string.Join(", ", monsters.GroupBy(m => m.Class).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key}"));
}
