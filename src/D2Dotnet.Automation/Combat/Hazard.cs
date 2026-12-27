using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Combat;

/// <summary>What a dangerous patch is called, as a player would.</summary>
/// <param name="The">In a sentence: "the fire".</param>
/// <param name="Sentence">At its start: "Fire".</param>
internal sealed record HazardWords(string The, string Sentence)
{
    public static HazardWords Of(Element? element, MissileHazardKind kind) => (element, kind) switch
    {
        (Element.Fire, MissileHazardKind.Falling) => new("the meteor's way", "A meteor coming down"),
        (Element.Cold, MissileHazardKind.Falling) => new("the blizzard", "A blizzard"),
        (Element.Fire, _) => new("the fire", "Fire"),
        (Element.Cold, _) => new("the frost", "Frost"),
        (Element.Lightning, _) => new("the lightning", "Lightning"),
        (Element.Poison, _) => new("the poison cloud", "Poison"),
        (Element.Magic, _) => new("the magic", "Magic"),
        _ => new("harm's way", "Something that hurts"),
    };
}

/// <summary>A dangerous patch of ground near them.</summary>
internal sealed record Hazard(string Name, Point At, int Reach, HazardWords Words)
{
    /// <summary>What each step in it is worth, in steps the character would rather walk (<see cref="HazardPrice"/>).</summary>
    public float PerStep { get; init; }

    /// <summary>
    /// How far its bolts reach from it, for a hydra or a trap (its missile's speed over its life, from missiles.txt); 0 for
    /// ground that hurts only who stands in it.
    /// </summary>
    public int Sight { get; init; }

    /// <summary>Where it comes next, for a stream a monster breathes (<see cref="MissileHazardKind.Sweeping"/>): on from it, away from the breather.</summary>
    public IReadOnlyList<Point> Ahead { get; init; } = [];

    /// <summary>True for a stream a monster breathes: over in a second, and aimed anew at the next one.</summary>
    public bool Sweeps { get; init; }

    /// <summary>True for a corpse that an enemy may blow up: one who fights at arm's length stays by those they make.</summary>
    public bool IsCorpse { get; init; }

    // What InFire counts as in it.
    private const int Flame = 3;

    public bool Covers(Point p) => Cover().Any(c => c.DistanceTo(p) <= Flame);

    /// <summary>True when it burns whoever stands at <paramref name="p"/>, now or before a step aside is done: a stream only once a flame of it is there.</summary>
    // (Stepped out of wherever its line came by: 13 steps in 20 s against the Infector's pack for 14 casts, the character driven out of the game, run4005
    // 14:24:45, 24 December 2026. Of that day's 129 times on a stream's way, the 63 with the nearest flame 6 or more off took 2 % of their life in all;
    // within 2 steps it is a tenth of it a second.)
    // (And only one that comes their way: 298 of 451 steps out of a Venom Lord's stream were from a flame 3 to 5 off, some three quarters of them with no life
    // lost, half a second and a hop's mana each, while the character cast 43 times in 111 s of the Sanctuary's fights; run4042 to run4044, 25 December 2026.)
    // (Where it goes is not known without its breather: near is enough then.)
    public bool Burns(Point p) => Sweeps ? At.DistanceTo(p) <= FlameIsThere && (Ahead.Count == 0 || Covers(p)) : Covers(p);

    // (A flame flies some 15 steps a second: from 5 off it is on them in a third of one.)
    private const int FlameIsThere = 5;

    /// <summary>Points that cover it, each with <see cref="Flame"/> round it: the patch itself, and for a wide one a ring or two.</summary>
    public IEnumerable<Point> Cover()
    {
        yield return At;
        foreach (var next in Ahead)
            yield return next;
        for (var ring = Reach - Flame; ring > 0; ring -= Flame)
        {
            var points = ring <= Flame ? 8 : 12;
            for (var i = 0; i < points; i++)
            {
                var angle = 2 * Math.PI * i / points;
                yield return new Point(At.X + (int)Math.Round(ring * Math.Cos(angle)), At.Y + (int)Math.Round(ring * Math.Sin(angle)));
            }
        }
    }
}

/// <summary>
/// Which missiles are dangerous ground to them, from the game's tables: those that hurt whoever stands in them, whatever their
/// element, not their own or a friend's, and not one whose damage is nothing to them.
/// </summary>
internal sealed class HazardReader
{
    // A patch that takes less than this much of their life a second is not worth a step.
    private const double WorthAStep = 0.003;

    // A fire the tables say nothing of: a few steps each, as one that takes a sixth of their life a second.
    private const float Unknown = 3;

    private readonly GameReader _reader;
    private readonly ICharacterProfileProvider _profiles;
    private readonly Func<MonsterQueries?> _monsters;
    private readonly HazardPrice _price;

    public HazardReader(GameReader reader, ICharacterProfileProvider profiles, Func<MonsterQueries?> monsters, HazardPrice price) =>
        (_reader, _profiles, _monsters, _price, _powers) = (reader, profiles, monsters, price, new(() => new MonsterPowers(reader.Database)));

    private MissileHazards Table => _reader.Database.MissileHazards;

    /// <summary>The patch <paramref name="missile"/> makes dangerous to them, or null.</summary>
    public Hazard? Read(Missile missile, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(missile);
        ArgumentNullException.ThrowIfNull(player);
        if (missile.Name is not { } name || !Table.Knows(name))
            // (No tables: fire that stays where it is, as missiles read it.)
            return missile.IsGroundFire && Hurts(missile, player)
                ? new Hazard(missile.Name ?? $"missile {missile.Class}", missile.Position, 3, HazardWords.Of(Element.Fire, MissileHazardKind.Lingering)) { PerStep = Unknown } : null;
        return Table.Find(name) is { } hazard && Matters(hazard, player) && Hurts(missile, player)
            ? new Hazard(name, missile.Position, hazard.Reach, HazardWords.Of(hazard.Element, hazard.Kind))
            {
                PerStep = _price.PerStep(hazard, player), Sweeps = hazard.Kind == MissileHazardKind.Sweeping,
                Ahead = hazard.Kind == MissileHazardKind.Sweeping ? AheadOf(name, missile.Position) : [],
            }
            : null;
    }

    // A stream's farthest reach looked at (some live on until they hit something).
    private const int LongestStream = 25;

    // How far apart the points that cover a stream's way lie: each covers 3 round it.
    private const int StreamStep = 3;

    // The rest of a stream's way: from its breather through this flame of it, to where its flames end. The breather is the nearest
    // monster that makes such flames, one in the act of it first; none within its reach, or the flame still on them: not known.
    // (Only the flames in the air were stepped out of, 4 steps on along the same stream, and the next flame was on them: 60 times in
    // Osmund's fights with Venom Lords, 0.9 s in the fire each time and 350 % of their life in all; runs 3900-3922, 23 December 2026.)
    private List<Point> AheadOf(string name, Point at)
    {
        var shot = _reader.Database.Missiles.Values.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (shot is not { Velocity: > 0, Frames: > 0 } || _monsters() is not { } monsters)
            return [];
        var reach = Math.Min(LongestStream, CastReach.FlightOf(shot.Velocity, shot.Frames));
        var casters = Table.MonstersOf(name);
        var from = monsters.Enemies(at, (int)Math.Ceiling(reach)).Where(m => casters.Contains(m.Class))
            .OrderBy(m => Breathes(m) ? 0 : 1).ThenBy(m => m.Position.DistanceTo(at)).FirstOrDefault()?.Position;
        if (from is not { } mouth || mouth.DistanceTo(at) is not (>= 2 and var off))
            return [];
        var ahead = new List<Point>();
        for (var d = off + StreamStep; d <= reach; d += StreamStep)
            ahead.Add(new Point(mouth.X + (int)Math.Round((at.X - mouth.X) * d / off), mouth.Y + (int)Math.Round((at.Y - mouth.Y) * d / off)));
        return ahead;
    }

    // Casting or using a skill of its own (the game's monster modes: 7 a cast, 8 to 11 its skills, 14 one of a sequence).
    private static bool Breathes(Monster monster) => monster.Mode is 7 or 8 or 9 or 10 or 11 or 14;

    // How far round a hydra or a trap the character keeps off: its bolts come at them from wherever the character stands in its sight, so this does not
    // take them out of them; it keeps them from standing on it, in the thick of every one it shoots.
    private const int SentryReach = 5;

    /// <summary>
    /// The patch round a hydra or a trap (<see cref="GameReader.ReadSentries"/>): kept off like fire on the ground, priced by its
    /// missile where the tables know it, else as a fire they say nothing of. A hydra of their own is kept off too: no profile
    /// raises any, and the character would not stand on one anyway.
    /// </summary>
    public Hazard Sentry(Monster sentry, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(sentry);
        ArgumentNullException.ThrowIfNull(player);
        var (missile, element) = sentry.Class switch
        {
            MonsterId.Hydra or MonsterId.Hydra2 or MonsterId.Hydra3 => ("hydra", Element.Fire),
            MonsterId.FireboltTrap => ("trapfirebolt", Element.Fire),
            MonsterId.PoisonCloudTrap => ("trappoisonjavcloud", Element.Poison),
            MonsterId.LightningTrap => ("chainlightning", Element.Lightning),
            _ => ("", (Element?)null),
        };
        var words = sentry.Class is MonsterId.Hydra or MonsterId.Hydra2 or MonsterId.Hydra3 ? new HazardWords("the hydra", "A hydra") : new HazardWords("the trap", "A trap");
        var priced = Table.Find(missile) is { } hazard ? _price.PerStep(hazard with { Reach = SentryReach }, player) : Unknown;
        // (A hydra's bolt: speed 16 for 30 frames, about 22 from it. The guides kite the Council round the temple, away from its
        // hydras, which do not move: Maxroll's Travincal farming guide, d2emu's Travincal guide.)
        var shot = _reader.Database.Missiles.Values.FirstOrDefault(m => m.Name.Equals(missile, StringComparison.OrdinalIgnoreCase));
        var sight = shot is { Velocity: > 0, Frames: > 0 } ? (int)Math.Round(CastReach.FlightOf(shot.Velocity, shot.Frames)) : 0;
        return new Hazard(sentry.Class.ToString(), sentry.Position, SentryReach, words) { PerStep = Math.Max(Unknown, priced), Sight = sight };
    }

    // Nihlathak's blast: skills.txt's min(30, 16 + level) in half steps, at the 8 or so its level is in Hell.
    // (In half steps as Corpse Explosion's own 8, which is 2 2/3 yards, four steps: CorpseExplosionFollowUp.Radius.)
    private const int CorpseReach = 12;

    private readonly Lazy<MonsterPowers> _powers;

    /// <summary>The ground about a corpse that an enemy in sight may blow up, <paramref name="percent"/> of its full life at the most; null when that is nothing to the character.</summary>
    // (Maxroll's Nihlathak farming guide and Almar's Guides: its Corpse Explosion is what kills there, so no corpse is stood beside.)
    public Hazard? Corpse(Monster corpse, int percent, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(corpse);
        ArgumentNullException.ThrowIfNull(player);
        var level = _reader.Database.Levels.Find(player.Area)?.MonsterLevelIn(_price.Difficulty) ?? 0;
        if (_powers.Value.Of(corpse.Class, corpse.Type, _price.Difficulty, level) is not { } power)
            return null;
        var blast = power.Life * percent / 100;
        return blast < WorthAStep * (player.GetStat(StatId.MaxLife) ?? 0) ? null
            : new Hazard("a corpse to blow up", corpse.Position, CorpseReach, new HazardWords("reach of a corpse that may be blown up", "A corpse that may be blown up"))
            {
                PerStep = _price.OfCorpse(blast, CorpseReach, player), IsCorpse = true,
            };
    }

    /// <summary>
    /// True for lightning on its way to them: a bolt, a beam, a nova. Not the spark that stands where one struck (speed 0 in
    /// missiles.txt: a sentry's, a Charged Bolt's on a wall), which goes nowhere.
    /// </summary>
    public bool Strikes(Missile missile, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(missile);
        return missile.IsLightning && !(missile.Velocity == 0 && missile.Name is { } name && Table.Knows(name)) && Hurts(missile, player);
    }

    /// <summary>
    /// False for their own and their friends' missiles. Monsters' fires are missiles of their own in the tables (a vampire's Meteor
    /// burns as <c>vampiremeteorfire</c>, theirs as <c>meteorfire</c>), so one that a class's skill makes is theirs; but for the few
    /// that both cast (Mephisto's Blizzard): a monster's, when the character has no point in the skill and one that casts it is near.
    /// </summary>
    public bool Hurts(Missile missile, MainPlayer player)
    {
        if (missile.Name is not { } name)
            return true;
        if (_profiles.For(player).OwnGroundFire.Contains(name, StringComparer.OrdinalIgnoreCase))
            return false;
        var skills = Table.ClassSkillsOf(name);
        if (skills.Count == 0)
            return true;
        if (skills.Any(s => player.Skills.TryGetValue(s, out var points) && points.Learned > 0))
            return false;
        var casters = Table.MonstersOf(name);
        return casters.Count > 0 && _monsters()?.Enemies(player.Position, 45).Any(m => casters.Contains(m.Class)) == true;
    }

    private bool Matters(MissileHazard hazard, MainPlayer player) => _price.OfFullLife(hazard, player) >= WorthAStep;
}
