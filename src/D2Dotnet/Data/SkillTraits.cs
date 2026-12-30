using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>How a missile sends out others on its way and bursts into more at its end (missiles.txt): a Frozen Orb's bolts, which do all of its harm.</summary>
/// <param name="Every">The frames (of 40 ms) from one to the next.</param>
/// <param name="Velocity">How fast the missile itself flies.</param>
/// <param name="Frames">How long it does.</param>
/// <param name="BoltVelocity">How fast those it sends out fly.</param>
/// <param name="BoltFrames">How long they do.</param>
/// <param name="Burst">How many it bursts into at its end, evenly all round.</param>
/// <param name="BurstVelocity">How fast those fly.</param>
/// <param name="BurstFrames">How long they do.</param>
public sealed record MissileSpray(int Every, int Velocity, int Frames, int BoltVelocity, int BoltFrames, int Burst, int BurstVelocity, int BurstFrames);

/// <summary>
/// What a skill does when it lands, read from skills.txt and missiles.txt rather than kept in a hand table: its element,
/// the missiles it makes, whether it stops at the first monster it hits, and whether it hits everything round where it
/// lands.
/// </summary>
/// <param name="Skill">The skill.</param>
/// <param name="Element">
/// The element of its damage, by the resistance that stops it (skills.txt's <c>EType</c>: <c>fire</c>, <c>cold</c>,
/// <c>ltng</c>, <c>pois</c>, <c>mag</c>); null for none of those (a physical skill, a buff, a curse).
/// </param>
/// <param name="Missiles">
/// The missiles the server makes for it (skills.txt's <c>srvmissile</c>, <c>srvmissilea</c> to <c>srvmissilec</c>), each
/// once, in the columns' order; empty for a skill that makes none.
/// </param>
/// <param name="Pierces">
/// True when it does not stop at the first monster it hits: it lands where it is aimed, goes through monsters or jumps
/// between them. One of its missiles does not die when it hits (missiles.txt's <c>CollideKill</c> unset) or jumps to the
/// next target (its server hit function is the chain's). False for a skill with no missile.
/// </param>
/// <param name="Area">
/// True when it hits everything round where it lands: one of its missiles makes other missiles (missiles.txt's
/// <c>SubMissile1</c> to <c>3</c> or <c>HitSubMissile1</c> to <c>4</c>: a Blizzard's shards, a Frozen Orb's bolts, a
/// Meteor's flames), explodes where it hits (the explosion's hit function: a Fire Ball) or jumps between monsters. A
/// Glacial Spike's freezing burst (its own hit function) is not counted.
/// </param>
public sealed record SkillTrait(SkillId Skill, Element? Element, IReadOnlyList<string> Missiles, bool Pierces, bool Area)
{
    /// <summary>
    /// The skills whose points make its damage more: its synergies, those whose base level (<c>skill('Fire Bolt'.blvl)</c>)
    /// is in skills.txt's <c>DmgSymPerCalc</c> or <c>EDmgSymPerCalc</c>. The base level is the points spent: levels from
    /// items add no synergy. Empty for a skill with none.
    /// </summary>
    public IReadOnlyList<SkillId> Synergies { get; init; } = [];

    /// <summary>The missiles it sends out on its way, for one whose own missile does that (a Frozen Orb's); null for every other skill.</summary>
    public MissileSpray? Spray { get; init; }

    /// <summary>How fast its first missile that flies does (missiles.txt's <c>Vel</c>); 0 when none does (a Blizzard's, a summon's).</summary>
    public int MissileVelocity { get; init; }

    /// <summary>
    /// How long that missile flies (missiles.txt's <c>Range</c>, in frames of 40 ms); with <see cref="MissileVelocity"/> how
    /// far it goes, past which a cast reaches nothing (a Frozen Orb's orb: 30 frames). Zero when none flies.
    /// </summary>
    public int MissileFrames { get; init; }

    /// <summary>
    /// True when that missile runs along the ground from the caster (missiles.txt's <c>CollideType</c> 8: a Firestorm, a Molten
    /// Boulder, a Flame Wave): whatever cannot be walked on stops it, a ledge, lava or water as a wall does, where an arrow or a
    /// Fire Ball (3) flies over. False for one that comes down where it is aimed (a Fire Wall).
    /// </summary>
    public bool AlongTheGround { get; init; }

    /// <summary>
    /// True when that missile flies over what stands in its way and becomes another on the ground where it lands, which does the harm (missiles.txt's <c>CollideType</c> 6
    /// with a <c>HitSubMissile1</c>: a Fire Blast's bomb, a Shock Web). On ground that cannot be walked on it mostly comes to nothing.
    /// </summary>
    // (Of 558 Fire Blasts thrown in the Chaos Sanctuary 517 of the 518 that came down on open ground went off, and 15 of the 36 on blocked ground; run4495 and run4496 06:10-06:22, 30 December 2026.)
    public bool LandsOnGround { get; init; }

    /// <summary>
    /// True when that missile wanders off its line as it flies (missiles.txt's <c>pSrvDoFunc</c> 27: a Tornado): the farther its target, the
    /// less often it gets there.
    /// </summary>
    public bool Wanders { get; init; }

    /// <summary>
    /// For one that comes down on the spot it is cast at and hits all round it: how long that takes from the cast, or goes on
    /// (missiles.txt's <c>Range</c>, in frames of 40 ms, of its missile that does not fly: a Meteor's fall, a Blizzard's rain).
    /// Zero for every other skill.
    /// </summary>
    public TimeSpan AtItsSpot { get; init; }

    /// <summary>
    /// True when the game casts it only where no wall or shut door lies between the caster and the spot (skills.txt's
    /// <c>LineOfSight</c>: a Meteor, a Blizzard, a Fire Wall; not a Fire Ball, which flies until it hits).
    /// </summary>
    public bool NeedsLine { get; init; }

    /// <summary>
    /// The game's wait after a cast before the skill can be cast again (skills.txt's <c>localdelay</c>, else the older
    /// <c>delay</c>, in frames of 40 ms: a Meteor's 1.2 s, a Blizzard's 1.8, a Frozen Orb's 1); zero for most skills.
    /// </summary>
    public TimeSpan Cooldown { get; init; }

    /// <summary>
    /// True when it goes on for as long as the button is held (skills.txt's <c>repeat</c>: Inferno, Arctic Blast, Blade Fury): a
    /// click alone gives a moment of it.
    /// </summary>
    public bool Held { get; init; }

    /// <summary>
    /// True when its animation is a spell's (skills.txt's <c>anim</c> SC: a War Cry, a Nova), cast where the character stands at the cast rate;
    /// false for a weapon's swing, throw or a movement (Zeal, Bash, Leap).
    /// </summary>
    public bool IsCast { get; init; }

    /// <summary>
    /// True when cast or swung at a monster it hurts it: damage of its own or the weapon's, and neither a summon, a passive, an aura, a
    /// skill for a corpse nor one for an ally (Fire Bolt and Zeal; not Raise Skeleton, Amplify Damage or Enchant).
    /// </summary>
    public bool Attacks { get; init; }

    /// <summary>
    /// How much of the weapon's damage a blow of it carries (skills.txt's <c>SrcDam</c>, in 128ths there): 1 for Zeal and Fire Arrow, 0.75 for
    /// Multiple Shot, 0 for a spell.
    /// </summary>
    public double WeaponShare { get; init; }

    /// <summary>True when the game lets it be cast in a town too (skills.txt's <c>InTown</c>: an armour, a golem, an Oak Sage; not Battle Orders).</summary>
    public bool InTown { get; init; }

    /// <summary>The mana the game asks before it starts one that is held (skills.txt's <c>startmana</c>); 0 for most skills.</summary>
    public int StartMana { get; init; }

    /// <summary>The resistance that stops it (the stat of <see cref="Element"/>), or null when it has no element.</summary>
    public StatId? Resistance => Element switch
    {
        Game.Element.Fire => StatId.FireResist,
        Game.Element.Cold => StatId.ColdResist,
        Game.Element.Lightning => StatId.LightningResist,
        Game.Element.Poison => StatId.PoisonResist,
        Game.Element.Magic => StatId.MagicResist,
        _ => null,
    };
}

/// <summary>
/// The <see cref="SkillTrait"/> of every skill of skills.txt, and which skills make each missile (for "their own" missiles:
/// a missile is a skill's when the skill's missiles make it, directly or through their sub-missiles and explosions, or
/// when missiles.txt's <c>Skill</c> column names the skill).
/// </summary>
public sealed partial class SkillTraits
{
    /// <summary>
    /// missiles.txt's <c>pSrvHitFunc</c> of a missile that explodes where it hits (a Fire Ball): over the radius in
    /// <c>sHitPar1</c>, or the skill's when that is 0 (D2R's own description of the column; its Fire Ball has 0, the
    /// classic table 4).
    /// </summary>
    public const int ExplodeHitFunction = 1;

    /// <summary>missiles.txt's <c>pSrvDoFunc</c> of a missile that sends out others as it flies, turning from one to the next (a Frozen Orb).</summary>
    public const int SprayFunction = 15;

    /// <summary>missiles.txt's <c>pSrvDoFunc</c> of a missile that wanders off its line as it flies (a Tornado).</summary>
    public const int WanderFunction = 27;

    /// <summary>missiles.txt's <c>pSrvHitFunc</c> of a missile that bursts into others all round it at the end of its way (a Frozen Orb).</summary>
    public const int BurstHitFunction = 29;

    /// <summary>missiles.txt's <c>pSrvHitFunc</c> of a missile that becomes another at the end of its way, <c>HitSubMissile1</c> (a Molten Boulder coming out of the ground).</summary>
    public const int BecomesHitFunction = 48;

    /// <summary>missiles.txt's <c>CollideType</c> of a missile that runs along the ground, stopped by what cannot be walked on.</summary>
    public const int GroundCollision = 8;

    // missiles.txt's CollideType of a missile thrown over what stands in its way, to land on the ground.
    private const int LandingCollision = 6;

    /// <summary>missiles.txt's <c>pSrvHitFunc</c> of a missile that jumps to the next target (Chain Lightning, Lightning Strike).</summary>
    public const int ChainHitFunction = 12;

    private static readonly ImmutableArray<string> SkillMissileColumns = ["srvmissile", "srvmissilea", "srvmissileb", "srvmissilec"];

    private static readonly ImmutableArray<string> SynergyColumns = ["DmgSymPerCalc", "EDmgSymPerCalc"];

    // The server's missiles a missile makes as it flies and when it hits (its explosion, ExplosionMissile, is apart: a
    // Fire Bolt's and an Ice Bolt's are only the look of the hit).
    private static readonly ImmutableArray<string> SubMissileColumns =
        ["SubMissile1", "SubMissile2", "SubMissile3", "HitSubMissile1", "HitSubMissile2", "HitSubMissile3", "HitSubMissile4"];

    private readonly Dictionary<SkillId, SkillTrait> _traits = [];
    private readonly Dictionary<string, HashSet<SkillId>> _owners = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the traits from <paramref name="data"/>'s skills.txt and missiles.txt (no missile traits when it has no missiles.txt).</summary>
    public SkillTraits(GameDatabase data)
    {
        var missiles = MissileRows.Read(data.GetTable("missiles"));
        var skills = data.GetRequiredTable("skills");
        var id = skills.FindColumn("*Id", "Id");
        var name = skills.GetRequiredColumnIndex("skill");
        var element = skills.GetColumnIndex("EType");
        var line = skills.GetColumnIndex("LineOfSight");
        var delay = skills.FindColumn("localdelay", "delay");
        var repeat = skills.GetColumnIndex("repeat");
        var startMana = skills.GetColumnIndex("startmana");
        var animation = skills.GetColumnIndex("anim");
        var inTown = skills.GetColumnIndex("InTown");
        // (What hurts, and what makes a skill none for a monster whatever its numbers say: Enchant's are the ally's.)
        var damage = new[] { "EMin", "MinDam", "SrcDam" }.Select(skills.GetColumnIndex).Where(c => c >= 0).ToArray();
        var weapon = skills.GetColumnIndex("SrcDam");
        var elsewhere = new[] { "summon", "aura", "passive", "TargetCorpse", "TargetAlly", "TargetPet" }.Select(skills.GetColumnIndex).Where(c => c >= 0).ToArray();
        bool Set(int row, int column) => skills.GetString(row, column) is { Length: > 0 } text && text != "0";
        var missileColumns = SkillMissileColumns.Select(skills.GetColumnIndex).Where(c => c >= 0).ToArray();
        var synergyColumns = SynergyColumns.Select(skills.GetColumnIndex).Where(c => c >= 0).ToArray();
        var synergies = new List<(SkillId Skill, string[] Names)>();
        var skillsByName = new Dictionary<string, SkillId>(StringComparer.OrdinalIgnoreCase);
        for (var row = 0; row < skills.RowCount; row++)
        {
            if (skills.IsEmpty(row, name) || id < 0 || !skills.TryGetInt64(row, id, out var value))
                continue;
            var skill = (SkillId)value;
            skillsByName.TryAdd(skills.GetString(row, name), skill);
            var made = missileColumns.Select(c => skills.GetString(row, c)).Where(m => m.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var rows = made.Select(missiles.Find).OfType<MissileRow>().ToList();
            var pierces = rows.Any(m => !m.DiesOnHit || m.HitFunction == ChainHitFunction);
            // (The one that crosses the ground: a Molten Boulder's first missile, the boulder coming up, moves 3 for 5 frames, and the
            // boulder it becomes 8 for 50. Taken for its flight, the first gave the skill a reach of 3, and a Druid walked at Diablo
            // for it between two Fissures, 10 times in 34 s; run3882 23:01:58, 22 December 2026.)
            var flier = missiles.Flier(rows.FirstOrDefault(m => m.Velocity > 0));
            var area = rows.Any(m => m.SubMissiles.Count > 0 || m.HitFunction is ExplodeHitFunction or ChainHitFunction);
            _traits.TryAdd(skill, new SkillTrait(skill, ElementOf(element >= 0 ? skills.GetString(row, element) : ""), made, pierces, area)
            {
                AtItsSpot = TimeSpan.FromMilliseconds(40 * rows.Where(m => m.Velocity == 0 && m.SubMissiles.Count > 0 && m.Range >= 10).Select(m => m.Range).DefaultIfEmpty(0).Max()),
                NeedsLine = line >= 0 && skills.GetInt32(row, line) > 0,
                Cooldown = TimeSpan.FromMilliseconds(40 * (delay >= 0 && !skills.IsEmpty(row, delay) ? skills.GetInt32(row, delay) : 0)),
                Held = repeat >= 0 && skills.GetInt32(row, repeat) > 0,
                IsCast = animation >= 0 && string.Equals(skills.GetString(row, animation), "SC", StringComparison.OrdinalIgnoreCase),
                InTown = inTown >= 0 && Set(row, inTown),
                Attacks = damage.Any(c => Set(row, c)) && !elsewhere.Any(c => Set(row, c)),
                WeaponShare = weapon >= 0 ? skills.GetInt32(row, weapon) / 128.0 : 0,
                StartMana = startMana >= 0 ? skills.GetInt32(row, startMana) : 0,
                Spray = rows.Select(missiles.SprayOf).FirstOrDefault(s => s is not null),
                MissileVelocity = flier?.Velocity ?? 0,
                MissileFrames = flier?.Range ?? 0,
                Wanders = flier?.DoFunction == WanderFunction,
                LandsOnGround = flier is { Collides: LandingCollision, Bursts.Length: > 0 },
                AlongTheGround = flier?.Collides == GroundCollision && !(line >= 0 && skills.GetInt32(row, line) > 0),
            });
            foreach (var missile in missiles.Tree(made))
                Owners(missile).Add(skill);
            var fedBy = synergyColumns.SelectMany(c => BaseLevels().Matches(skills.GetString(row, c))).Select(m => m.Groups[1].Value).ToArray();
            if (fedBy.Length > 0)
                synergies.Add((skill, fedBy));
        }

        // (The calculations name the skills: once every row's id is known.)
        foreach (var (skill, names) in synergies)
            _traits[skill] = _traits[skill] with { Synergies = [.. names.Where(skillsByName.ContainsKey).Select(n => skillsByName[n]).Distinct()] };

        // missiles.txt's own word on whose a missile is.
        foreach (var missile in missiles.All)
        {
            if (missile.Skill.Length > 0 && skillsByName.TryGetValue(missile.Skill, out var owner))
                Owners(missile.Name).Add(owner);
        }
    }

    private HashSet<SkillId> Owners(string missile) =>
        _owners.TryGetValue(missile, out var owners) ? owners : _owners[missile] = [];

    /// <summary>The traits of every skill of skills.txt.</summary>
    public IReadOnlyCollection<SkillTrait> All => _traits.Values;

    /// <summary>The traits of <paramref name="skill"/>, or null when skills.txt has no such row.</summary>
    public SkillTrait? Find(SkillId skill) => _traits.GetValueOrDefault(skill);

    /// <summary>
    /// The skills whose missiles make <paramref name="missile"/> (missiles.txt's name), directly or through their
    /// sub-missiles and explosions, or that missiles.txt's <c>Skill</c> column names for it; empty for a missile no skill
    /// makes (a monster's own, or one the tables do not tie to a skill).
    /// </summary>
    public IReadOnlySet<SkillId> OwnersOf(string missile) =>
        _owners.TryGetValue(missile, out var owners) ? owners : FrozenSet<SkillId>.Empty;

    [GeneratedRegex(@"skill\('([^']+)'\.blvl\)", RegexOptions.CultureInvariant)]
    private static partial Regex BaseLevels();

    internal static Element? ElementOf(string type) => type.ToLowerInvariant() switch
    {
        "fire" => Element.Fire,
        "cold" => Element.Cold,
        "ltng" => Element.Lightning,
        "pois" => Element.Poison,
        "mag" => Element.Magic,
        _ => null,
    };

    // A row of missiles.txt: what the traits need of it.
    private sealed record MissileRow(string Name, bool DiesOnHit, int HitFunction, string Skill, IReadOnlyList<string> SubMissiles, string Explosion, int Velocity, int Range)
    {
        public int DoFunction { get; init; }

        public int Collides { get; init; }

        // Its first parameter, the missiles it sends out on its way and at its end, and how sparse the latter are.
        public int Every { get; init; }

        public string Sends { get; init; } = "";

        public string Bursts { get; init; } = "";

        public int Sparse { get; init; }
    }

    private sealed class MissileRows
    {
        private readonly Dictionary<string, MissileRow> _byName = new(StringComparer.OrdinalIgnoreCase);

        public IEnumerable<MissileRow> All => _byName.Values;

        public MissileRow? Find(string name) => _byName.GetValueOrDefault(name);

        // What a missile that becomes another at its end is once it has.
        public MissileRow? Flier(MissileRow? first) =>
            first is { HitFunction: BecomesHitFunction } && Find(first.Bursts) is { Velocity: > 0 } next && next != first ? next : first;

        // (A burst is a missile to every so many of the 64 directions: hit parameter 4, 16 of them.)
        public MissileSpray? SprayOf(MissileRow row) => row.DoFunction == SprayFunction && Find(row.Sends) is { } bolt
            ? new MissileSpray(Math.Max(1, row.Every), row.Velocity, row.Range, bolt.Velocity, bolt.Range,
                row.HitFunction == BurstHitFunction && Find(row.Bursts) is not null ? 64 / Math.Max(1, row.Sparse) : 0, Find(row.Bursts)?.Velocity ?? 0, Find(row.Bursts)?.Range ?? 0)
            : null;

        public static MissileRows Read(ExcelTable? table)
        {
            var rows = new MissileRows();
            if (table is null)
                return rows;
            var name = table.GetColumnIndex("Missile");
            if (name < 0)
                return rows;
            var collideKill = table.GetColumnIndex("CollideKill");
            var hitFunction = table.GetColumnIndex("pSrvHitFunc");
            var skill = table.GetColumnIndex("Skill");
            var subs = SubMissileColumns.Select(table.GetColumnIndex).Where(c => c >= 0).ToArray();
            var explosion = table.GetColumnIndex("ExplosionMissile");
            var velocity = table.GetColumnIndex("Vel");
            var range = table.GetColumnIndex("Range");
            for (var row = 0; row < table.RowCount; row++)
            {
                if (table.IsEmpty(row, name))
                    continue;
                var missile = new MissileRow(
                    table.GetString(row, name),
                    collideKill >= 0 && table.GetBoolean(row, collideKill),
                    hitFunction >= 0 ? table.GetInt32(row, hitFunction) : 0,
                    skill >= 0 ? table.GetString(row, skill) : "",
                    subs.Select(c => table.GetString(row, c)).Where(m => m.Length > 0).ToArray(),
                    explosion >= 0 ? table.GetString(row, explosion) : "",
                    velocity >= 0 ? table.GetInt32(row, velocity) : 0,
                    range >= 0 ? table.GetInt32(row, range) : 0)
                {
                    DoFunction = Number("pSrvDoFunc"), Collides = Number("CollideType"), Every = Number("Param1"), Sends = Text("SubMissile1"), Bursts = Text("HitSubMissile1"), Sparse = Number("sHitPar1"),
                };
                int Number(string column) => table.GetColumnIndex(column) is var c and >= 0 ? table.GetInt32(row, c) : 0;
                string Text(string column) => table.GetColumnIndex(column) is var c and >= 0 ? table.GetString(row, c) : "";
                rows._byName.TryAdd(missile.Name, missile);
            }

            return rows;
        }

        // The missiles and every missile they make, each once (a missile that makes itself again is not followed twice).
        public IEnumerable<string> Tree(IEnumerable<string> missiles)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var next = new Queue<string>(missiles);
            while (next.TryDequeue(out var missile))
            {
                if (!seen.Add(missile))
                    continue;
                yield return missile;
                if (Find(missile) is not { } row)
                    continue;
                foreach (var sub in row.SubMissiles)
                    next.Enqueue(sub);
                if (row.Explosion.Length > 0)
                    next.Enqueue(row.Explosion);
            }
        }
    }
}
