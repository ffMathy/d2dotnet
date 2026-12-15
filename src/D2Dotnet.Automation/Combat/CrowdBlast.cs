using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>When a blast is called down on her own spot, or on her mercenary's (<see cref="CrowdBlast"/>).</summary>
public sealed record CrowdBlastOptions
{
    /// <summary>The spells cast at a spot whose blast comes down a moment later and hurts neither her nor her mercenary, best first (then any other of hers that does: <see cref="SkillCooldowns.CoverOf"/>).</summary>
    public IReadOnlyList<SkillId> Blasts { get; init; } = [SkillId.Meteor, SkillId.Blizzard];

    /// <summary>So many it takes at the least: more than three.</summary>
    public int Crowd { get; init; } = 4;

    /// <summary>How near to her one closing in counts, in subtiles.</summary>
    public int Near { get; init; } = 8;

    /// <summary>How near one counts whether it comes closer or not: it is at her already.</summary>
    public int AtArmsLength { get; init; } = 3;

    /// <summary>How near to the mercenary one counts.</summary>
    public int NearMercenary { get; init; } = 5;

    /// <summary>How far from her the mercenary may be.</summary>
    public int Reach { get; init; } = RangedPositioning.CastRange;

    /// <summary>The mercenary has not moved for longer than this: he holds them where the blast falls.</summary>
    public TimeSpan MercenaryStill { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>So many must stand in the blast as it comes down for one aimed ahead of them: the one shot at and two others.</summary>
    public int Ahead { get; init; } = 3;

    /// <summary>One that stands for longer than this will stand there still when the blast comes down.</summary>
    public TimeSpan Still { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>One that raises others stands to do so: it need not have stood as long.</summary>
    public TimeSpan RaiserStill { get; init; } = TimeSpan.FromMilliseconds(400);

    /// <summary>With another this near to her she sees to that one first, not to those that stand.</summary>
    public int Dangerous { get; init; } = 6;

    /// <summary>How far from where it comes down the blast hits, in subtiles (one less than skills.txt's 6 for the Meteor).</summary>
    public int Radius { get; init; } = 5;

    /// <summary>The skill's level at the least (a level 1 Meteor hurts next to nothing, and its cast holds her there).</summary>
    public int MinimumLevel { get; init; } = 10;
}

/// <summary>
/// Monsters closing in on her, more than three: a blast called down on her own spot (a Meteor), where they stand when it
/// falls. The same on her mercenary's, when he stands and holds them, and on the spot where three or more will be as it
/// comes down, going on as they go (<see cref="BlastForecast"/>); and one on each place where some stand still or one
/// stands that raises the others. Her spells hurt neither of them.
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
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="mana">Whether she has the mana.</param>
    /// <param name="caster">Selects the spell by its key.</param>
    /// <param name="keys">Binds the keys again when one did not select its spell.</param>
    /// <param name="aim">The aim at the spot.</param>
    /// <param name="input">The click.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="cooldowns">The game's waits between two casts, shared with her attack.</param>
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

    /// <summary>Her shots on their way: no blast is called down for those they will kill (null: none is known of).</summary>
    public ShotsInFlight? Shots { get; init; }

    /// <inheritdoc/>
    public bool Allows(SkillId skill, Monster? target) => true;

    /// <summary>How fast the tables say each comes: no blast is cast with one about to blow up at her (null: only those near already).</summary>
    public MonsterStrength? Strength { get; init; }

    // What a hop takes after the cast.
    private const double HopTakes = 0.3;

    /// <summary>Where the game casts a blast at all (null: anywhere).</summary>
    public SpotLine? Line { get; init; }

    /// <inheritdoc/>
    public async Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        LogHowItWent();
        if (Blast(player) is not { } skill)
            return false;
        var near = _monsters.Enemies(player.Position, _options.Reach + _options.NearMercenary).Where(m => _monsters.Resistance(player, m, SkillTableAttack.ResistanceOf(skill) ?? StatId.FireResist) < 95 && Shots?.Enough(player, m) != true).ToList();
        // (The cast holds her where she stands: one that blows up as it dies is there before she could hop. Durance of Hate 1,
        // 2026-12-14: a Meteor begun with a doll 11 off, which it ran in half a second.)
        if (_monsters.Enemies(player.Position, _options.Reach + _options.NearMercenary)
            .Any(m => OutOfThePack.BlowsUpOnHer(_monsters, Strength, m, m.Position.DistanceTo(player.Position), player.CastingFrames / 25.0 + HopTakes)))
            return false;
        // (Not with a boss about: the fight steps away from those beside her instead. A Meteor's cast beside a Doom Knight,
        // Infector of Souls on his way, was her last.)
        if (!_monsters.Enemies(player.Position, 30).Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique)
            && ClosingIn(player, near).ToList() is var closing && closing.Count >= _options.Crowd
            // (Nor those that blow up as they die: dead at her feet, they are what kills her. The Durance of Hate, 2026-12-14,
            // 10:30:03: four undead Stygian Dolls, 58% of her life to none within a second.)
            && !closing.Any(_monsters.ExplodesOnDeath))
            return await CastAsync(player, skill, player.Position, $"at her own feet: {Kinds(closing)} closing in on her", cancellationToken).ConfigureAwait(false);

        bool Lands(Point at) => at.DistanceTo(player.Position) <= _options.Reach && Line?.Open(skill, player.Position, at) != false;
        var his = _reader.ReadMonsters().Where(m => m.IsMercenary && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(player.Position) <= _options.Reach)
            .MinBy(m => m.Position.DistanceTo(player.Position));
        if (his is { } mercenary
            && _motion.StillFor(mercenary) is var still && still > _options.MercenaryStill
            && Lands(mercenary.Position)
            && near.Where(m => m.Position.DistanceTo(mercenary.Position) <= _options.NearMercenary).ToList() is var round && round.Count >= _options.Crowd && !round.Any(_monsters.ExplodesOnDeath))
            return await CastAsync(player, skill, mercenary.Position, $"on her mercenary's spot: {Kinds(round)} round him, and he has stood there for {still.TotalSeconds:F0} s", cancellationToken).ConfigureAwait(false);

        // Where several will be when it comes down, though none of them is there yet.
        var fall = SkillCooldowns.FallOf(skill);
        // (The blast leaves her hands half way through the cast.)
        var ahead = fall + TimeSpan.FromSeconds(player.CastingFrames / 2.0 / 25);
        IReadOnlyCollection<Point> fronts = his is null ? [player.Position] : [player.Position, his.Position];
        // Those that stand where they are: a blast on each such place in turn, none twice while one is on its way there, before
        // anything else is shot at (the SummonersFirstSelector passes over those seen to meanwhile). Not with another at her.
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
            // (Coming down on herself it takes a crowd, as above: the cast holds her there while they come.)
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
        return enemies.Where(m => _motion.StillFor(m) is var still
            && (still > _options.RaiserStill && _monsters.IsSummoner(m)
                || still > _options.Still && enemies.Count(o => o.Position.DistanceTo(m.Position) <= _options.Radius) >= _options.Ahead));
    }

    /// <summary>Those of <paramref name="enemies"/> at her already, or near and nearer than a moment ago.</summary>
    public IEnumerable<Monster> ClosingIn(MainPlayer player, IEnumerable<Monster> enemies)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(enemies);
        return enemies.Where(m => m.Position.DistanceTo(player.Position) is var off
            && (off <= _options.AtArmsLength || off <= _options.Near && _motion.ComesCloser(m, player.Position)));
    }

    // The best blast she knows well enough, has the mana for, and the game would cast now.
    private SkillId? Blast(MainPlayer player) =>
        // (Those named first, then any other of hers that comes down on a spot: a Druid's Fissure, a Warlock's Abyss.)
        _options.Blasts.Concat(player.Skills.Keys.Where(s => _cooldowns.CoverOf(s) > TimeSpan.Zero).Order()).Distinct().Where(s => player.Skills.TryGetValue(s, out var points) && points.Level >= _options.MinimumLevel && !_cooldowns.Cooling(s)
                && _mana.CanCast(player, s, false) && (player.RightSkill == s || _caster.KeyFor(s) is not null))
            .Select(s => (SkillId?)s).FirstOrDefault();

    /// <summary>Casts <paramref name="skill"/> at a spot, whoever is there: true when her mana says it went.</summary>
    /// <param name="player">Her.</param>
    /// <param name="skill">The spell.</param>
    /// <param name="at">The spot.</param>
    /// <param name="why">What for, for the log line.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> CastAsync(MainPlayer player, SkillId skill, Point at, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        await SkillTableAttack.SelectAsync(_caster, _keys, player, skill, cancellationToken).ConfigureAwait(false);
        // (Against the most mana she had meanwhile, not what she had as the round began: what she regains, the mercenary's
        // Meditation with it, hid the cost.)
        // Clicked on until her mana says it went (a click during the cast before is lost), half a second at the most.
        var (before, cost, deadline) = (_player.Player().GetStat(StatId.Mana) ?? 0, _mana.ManaCostOf(player, skill), _clock.Time.GetUtcNow().AddMilliseconds(500));
        var went = false;
        // (What she was at while it was clicked, for one that does not go: 30 of 130 did not in run 2705, with the line open in 2706.)
        var seen = new List<string>();
        while (!went && _clock.Time.GetUtcNow() < deadline)
        {
            _aim.Aim(_player.Player().Position, at, 0);
            _input.RightClickStandingStill();
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(40), "CrowdBlast", cancellationToken).ConfigureAwait(false);
            var her = _player.Player();
            var mana = her.GetStat(StatId.Mana) ?? 0;
            before = Math.Max(before, mana);
            // (A quarter of it: a potion and the mercenary's Meditation gave back 18 of 26 between two looks.)
            went = before - mana >= cost / 4;
            seen.Add($"{her.Mode}/{her.RightSkill}/{her.GetStat(StatId.Mana)}{(her.States.Contains(StateId.Cooldown) ? "/cooling" : "")}");
        }

        if (went)
        {
            _cooldowns.Cast(skill, at);
            // (Which spell her mana went on: Static Field's casts took 25% off none of those in its reach, run2778.)
            var now = _player.Player();
            CombatLog.Line(_logger, $"Cast as {skill} ({cost} mana): mode {now.Mode}, right hand {now.RightSkill}, left hand {now.LeftSkill}, mana {before} to {now.GetStat(StatId.Mana) ?? 0}, at each click {string.Join(", ", seen)}.");
        }
        CombatLog.Line(_logger, went ? $"{skill} {why}." : $"{skill} {why}: not cast, her mana did not fall ({at.DistanceTo(_player.Player().Position):F0} off, the line {(Line?.Open(skill, _player.Player().Position, at) == false ? "blocked" : "open")}, mana {before} at the most and it costs {cost}; what she was at, the spell in her hand and her mana at each click: {string.Join(", ", seen)}; hers coming down there: {_reader.ReadMissiles().Count(m => m.Position.DistanceTo(at) <= 2)}).");
        return went;
    }

    private static string Kinds(IReadOnlyCollection<Monster> monsters) =>
        string.Join(", ", monsters.GroupBy(m => m.Class).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key}"));
}
