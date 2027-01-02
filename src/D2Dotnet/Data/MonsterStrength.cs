using System.Collections.Concurrent;
using System.Collections.Immutable;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>One kind of blow of a monster: a swing, a shot or a spell, its damage as it leaves the monster.</summary>
/// <param name="Physical">The middle physical damage.</param>
/// <param name="AttackRating">The attack rating it hits with; 0 for a spell, which only its element's resistance answers.</param>
/// <param name="Elemental">The middle damage of each element it carries, by how often it does (a poison's over its whole length).</param>
public sealed record MonsterBlow(double Physical, double AttackRating, ImmutableArray<(Element Element, double Damage)> Elemental)
{
    /// <summary>True for a spell: it is not answered by defence nor a shield.</summary>
    public bool IsSpell => AttackRating <= 0;
}

/// <summary>What a monster is in a difficulty, at a level: its life, its speed and its blows.</summary>
/// <param name="Level">Its level.</param>
/// <param name="Life">Its middle life, in points.</param>
/// <param name="Speed">How fast it comes, by the tables' velocity, the faster of its walk and its run (see <see cref="PaceOf"/>).</param>
/// <param name="Reach">How far its blows reach, in subtiles (a swing's few, a shot's many).</param>
/// <param name="BlowsPerSecond">How often it strikes, with its pause between two.</param>
/// <param name="Blows">Its blows, one of them at each strike.</param>
/// <param name="LevelDamage">monlvl.txt's damage of its level, which its blows are shares of: a charged bolt's, about.</param>
public sealed record MonsterMight(int Level, double Life, double Speed, int Reach, double BlowsPerSecond, ImmutableArray<MonsterBlow> Blows, double LevelDamage)
{
    /// <summary>
    /// What its strongest poison takes a second while it lasts, before their resistance: monstats' El poison or a skill's (or its
    /// missile's) EType pois, a frame's 256ths times 25 frames a second. Monsters' poisons add up on them (Maxroll, "Poison Damage").
    /// </summary>
    public double PoisonPerSecond { get; init; }

    /// <summary>What its Lower Resist takes off their fire, cold, lightning and poison resistance, in points; 0 when it casts none.</summary>
    public int LowersResistances { get; init; }

    /// <summary>The tables' velocity of its walk (<c>Velocity</c>; <see cref="Speed"/> is its run's where that is faster).</summary>
    public int Walks { get; init; }

    /// <summary>What its way of fighting adds to its pace as it goes for someone, in the game's percent (a doll's 50).</summary>
    public int Hurries { get; init; }

    // The percent of a velocity a monster that does not hurry is at, and the subtiles a second one of the tables' velocity
    // makes then (as a missile's does, ShotLead: 1.17). (Read in the running game, 14 December 2026, half a second of walk at a
    // time: Dark Lords of 8 went 8 to 9.7 at 75, Council Members of 6 7.5 at 75 and 15 to 20 at 175, a mercenary 8 at 75
    // and 15 at 135, undead Stygian Dolls of 10 18 to 19.5.)
    private const double UsualPercent = 75, SubtilesPerVelocity = 1.17;

    /// <summary>
    /// How fast <paramref name="monster"/> goes, in subtiles a second: the tables' velocity at the percent the game has it at
    /// now (<see cref="StatId.VelocityPercent"/>: what its way of fighting, its modifiers and a chill make of it); before it has
    /// set out, what its kind hurries at.
    /// </summary>
    /// <param name="monster">It, as read; one only thought of has no percent.</param>
    /// <param name="fast">What its leader makes of its pace, where it is not read from the game.</param>
    public double PaceOf(Monster monster, double fast = 1)
    {
        ArgumentNullException.ThrowIfNull(monster);
        const uint walking = 2, running = 15;
        // (Below a quarter, or below nothing, for one chilled and slowed at once: the game walks it on at a quarter.)
        const double least = 25;
        return monster.Mode is walking or running && monster.GetStat(StatId.VelocityPercent) is { } percent and not 0
            ? (monster.Mode == walking ? Walks : Speed) * SubtilesPerVelocity * Math.Max(least, percent) / UsualPercent
            : Speed * SubtilesPerVelocity * (UsualPercent + Hurries) / UsualPercent * fast;
    }

    /// <summary>
    /// From how far a blow of its that shakes the ground strikes everyone about it, in subtiles (a siege beast's stomp, skills.txt's radius of a
    /// skill it swings with); 0 for one without. Its other blows reach as far as <see cref="Reach"/>.
    /// </summary>
    // (Thresh Socket in Hell's Arreat Plateau, 14 off: 487 of 1,036 life in one blow, twice; run4247 11:40:30 and run4248 11:45:18, 27 December 2026.)
    public int StrikesAround { get; init; }

    /// <summary>How much farther than another's its swing reaches, by the weapon it holds, in subtiles (monstats2.txt's <c>MeleeRng</c>); 0 for most.</summary>
    // (A Blood Lord's 4: it strikes from 6 and 7 off, where it was taken neither for at arm's length nor for running up; run4302 03:23:34-03:23:38, 28 December 2026.)
    public int LongArm { get; init; }

    /// <summary>Whether its ordinary attack is a shot or a spell from afar (monstats.txt's <c>rangedtype</c>): it stops to shoot and does not come up.</summary>
    public bool StandsOff { get; init; }

    /// <summary>Whether nothing throws it back: it has no such movement (monstats2.txt's <c>mKB</c>), as the act bosses and the Ancients have none.</summary>
    // (Psychic Hammer at Korlic, Talic and Madawc eleven times in 36 s: from 6 to 3 off, 4 to 4, 1 to 1, 1 to 1; run4531 18:08:49-18:09:25, 30 December 2026. Of 21 kinds thrown back
    // in some 300 looks at them that day each has it.)
    public bool StandsFirm { get; init; }

    /// <summary>Whether it flies over what stands on the ground (monstats.txt's <c>flying</c>): a Wraith, a Succubus. Bones do not hold it.</summary>
    public bool Flies { get; init; }

    /// <summary>What its Amplify Damage or Decrepify takes off their physical resistance, in points; 0 when it casts neither.</summary>
    public int LowersPhysical { get; init; }

    /// <summary>Its way of fighting (monstats.txt's <c>AI</c>), which says how often it does what (<see cref="BossHabits"/>).</summary>
    public string Ai { get; init; } = "";

    /// <summary>The frames it waits between two things it does (monstats.txt's <c>aidel</c> of the difficulty).</summary>
    public int PauseFrames { get; init; }

    /// <summary>Each thing it can do, by name: its swings (<c>A1</c>, <c>A2</c>) and its skills (skills.txt's names), with what each does.</summary>
    public ImmutableArray<MonsterMove> Moves { get; init; } = [];
}

/// <summary>One thing a monster can do: a swing or a skill, what each of its hits takes, how many meet them and how long it takes.</summary>
/// <param name="Of">Its name: <c>A1</c>, <c>A2</c>, or the skill's in skills.txt.</param>
/// <param name="Blow">What one hit of it does; null for one that does no harm by itself (a leap, a summoning).</param>
/// <param name="Hits">How many of its hits meet one who stands in it: a stream's many (its frames), else one.</param>
/// <param name="Frames">How long it takes, in frames of 25 a second.</param>
/// <param name="Summons">What it raises (skills.txt's <c>summon</c>: Diablo's Bone Prison raises bone walls round them); null for none.</param>
public sealed record MonsterMove(string Of, MonsterBlow? Blow, int Hits, int Frames, MonsterId? Summons);

/// <summary>A pack of a kind as the game places it (<see cref="MonsterStrength.PackOf"/>).</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Count">How many of the kind stand together at the most.</param>
/// <param name="Follower">The kind that follows them.</param>
/// <param name="Followers">How many follow them at the most.</param>
public sealed record MonsterPack(MonsterId Kind, int Count, MonsterId Follower, int Followers);

/// <summary>One who stands in an area for certain, with its guards.</summary>
/// <param name="Kind">Its class.</param>
/// <param name="Type">A super unique, or an act boss's own.</param>
/// <param name="Mods">Its modifiers (monumod.txt).</param>
/// <param name="Guard">The class of its guards.</param>
/// <param name="Guards">How many.</param>
/// <param name="Name">Its name.</param>
public sealed record CertainEncounter(MonsterId Kind, MonsterType Type, ImmutableArray<int> Mods, MonsterId Guard, int Guards, string Name);

/// <summary>
/// How hard a monster hits and how much it stands, worked out from the game's tables as the game does: monstats.txt's
/// percentages (its damage, attack rating, life and elements) of monlvl.txt's numbers for its level, then a champion's,
/// unique's or minion's share more (monumod.txt's constants, difficultylevels.txt's damage bonuses) and its spells'
/// damage (skills.txt and their missiles).
/// </summary>
/// <remarks>
/// The level is the area's in Nightmare and Hell and the monster's own in Normal, 2 more for a champion and 3 for a unique
/// or its minions; an act boss keeps its own everywhere. Held to what the logs say the character lost in <c>ThreatAssessmentTests</c>.
/// </remarks>
public sealed class MonsterStrength
{
    /// <summary>How far a monster that shoots is taken to reach, in subtiles.</summary>
    public const int ShotReach = 22;

    /// <summary>How far a swing reaches, in subtiles (a monster's width and an arm).</summary>
    public const int SwingReach = 3;

    /// <summary>How near one that blows up as it dies must be for its blast to hit, in subtiles.</summary>
    public const double BlastReach = 5;

    /// <summary>The part of its life the blast of one that blows up takes off whoever stands within <see cref="BlastReach"/>.</summary>
    // (Durance of Hate, 14 December 2026, their life and each doll read every 20 ms: 17 undead Stygian Dolls of 762 to 1,231 life
    // took 137 to 196 each, 165 in the middle, all at 5 or nearer; 26 that died at 5.4 to 15.6 took nothing. It was taken for
    // all its life.)
    public const double BlastOfLife = 0.175;

    // What a way of fighting (monstats.txt's AI) adds to the pace: the fetishes set out at 50 more (D2MOO, AiThink.cpp,
    // AITHINK_Fn030_Fetish).
    private static int HurryOf(string ai) => ai.Equals("Fetish", StringComparison.OrdinalIgnoreCase) ? 50 : 0;

    // The frames a swing or a cast takes beside the pause between two (aidel): A1 of the common kinds, 13 to 18.
    private const double BlowFrames = 16;

    private const double FramesPerSecond = 25;

    // The MeleeRng of a kind that swings nothing.
    private const int NoSwing = 255;

    // How often a stream hits in one blow: some 15 frames of it, 4 between two hits.
    private const double StreamHits = 4;

    private readonly Lazy<Tables> _tables;
    private readonly ConcurrentDictionary<(MonsterId, Difficulty, int, MonsterType), MonsterMight?> _known = [];

    /// <summary>Reads <paramref name="data"/>'s tables on first use.</summary>
    public MonsterStrength(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _tables = new(() => new Tables(data));
    }

    /// <summary>What the monster is; null for one that is not in the tables.</summary>
    /// <param name="monster">Its class.</param>
    /// <param name="difficulty">The difficulty.</param>
    /// <param name="areaLevel">The level of the area's monsters in it (<see cref="LevelInfo.MonsterLevelIn"/>); 0: the monster's own.</param>
    /// <param name="type">Normal, or one of the elite kinds.</param>
    public MonsterMight? Of(MonsterId monster, Difficulty difficulty, int areaLevel, MonsterType type) =>
        _known.GetOrAdd((monster, difficulty, areaLevel, type), static (key, tables) => tables.Value.Work(key.Item1, key.Item2, key.Item3, key.Item4), _tables);

    /// <summary>
    /// The kinds of monsters a game draws an area's from (levels.txt: <c>mon1</c> on, <c>nmon1</c> on past Normal); none for a town,
    /// nor for a level the game places none in (lvlprest.txt: its preset's Populate 0, Duriel's Lair).
    /// </summary>
    /// <param name="area">The area.</param>
    /// <param name="difficulty">The difficulty.</param>
    public ImmutableArray<MonsterId> MonstersOf(AreaId area, Difficulty difficulty) => _tables.Value.KindsIn(area, difficulty);

    /// <summary>
    /// The kinds that stand in the area in every game: all of <see cref="MonstersOf"/> where the area has no more of them than a game draws
    /// (levels.txt: <c>NumMon</c>), as Hell's Den of Evil has three of three; none where a game chooses.
    /// </summary>
    /// <param name="area">The area.</param>
    /// <param name="difficulty">The difficulty.</param>
    public ImmutableArray<MonsterId> AlwaysIn(AreaId area, Difficulty difficulty) =>
        _tables.Value.KindsIn(area, difficulty) is var kinds && kinds.Length <= _tables.Value.DrawnIn(area) ? kinds : [];

    /// <summary>
    /// A pack of a kind as the game places it (monstats.txt): so many of the kind together (<c>MaxGrp</c>), and those that
    /// follow them (<c>minion1</c>, <c>PartyMax</c>: an Unraveler stands alone among their skeletons).
    /// </summary>
    /// <param name="monster">The kind.</param>
    public MonsterPack PackOf(MonsterId monster) => _tables.Value.PackOf(monster);

    /// <summary>
    /// Who stands in the area for certain (<see cref="CertainMonsters"/>), each with the guards it brings: its kind, what it is,
    /// its modifiers, and the kind and number of its guards.
    /// </summary>
    /// <param name="data">The tables it was made of.</param>
    /// <param name="area">The area.</param>
    public IReadOnlyList<CertainEncounter> CertainIn(GameDatabase data, AreaId area) =>
    [
        .. CertainMonsters.SuperUniquesOf(data, area).Select(s => (Info: s, Kind: _tables.Value.Find(s.MonsterCode))).Where(s => s.Kind is not null)
            .Select(s => new CertainEncounter(s.Kind!.Value, MonsterType.SuperUnique, [.. new[] { s.Info.Mods.Item1, s.Info.Mods.Item2, s.Info.Mods.Item3 }.Where(m => m > 0)], _tables.Value.GuardOf(s.Kind.Value), s.Info.Guards, s.Info.Code)),
        .. CertainMonsters.BossesOf(area).Select(b => new CertainEncounter(b, MonsterType.Normal, [], b, 0, b.ToString())),
    ];

    private sealed class Tables
    {
        private readonly ExcelTable _areas;
        private readonly Dictionary<string, MonsterId> _codes;
        private readonly ExcelTable _monsters, _levels, _skills, _missiles;
        private readonly Dictionary<string, int> _longArms = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _firm = new(StringComparer.OrdinalIgnoreCase);
        private readonly int[] _constants;
        private readonly (int Unique, int Champion, int SkillLevels)[] _bonuses;
        private readonly Dictionary<MonsterId, int> _rows = [];
        private readonly HashSet<int> _unpopulated = [];
        private readonly Dictionary<string, int> _skillRows = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _missileRows = new(StringComparer.OrdinalIgnoreCase);

        public Tables(GameDatabase data)
        {
            _areas = data.GetRequiredTable("levels");
            // The levels that are one preset the game places no monsters in (lvlprest.txt: Populate 0 for the preset of the
            // whole level, LevelId): Duriel's Lair, the Pandemonium Fortress, the Worldstone Chamber. Their own monsters
            // (Duriel, Baal) are placed by the map; the levels' monster lists are never used. (Duriel was said to wait behind
            // eight Gorebellies taking 419% of their life, and the character met none in all their tries: 17 December 2026.)
            if (data.GetTable("lvlprest") is { } presets)
            {
                for (var row = 0; row < presets.RowCount; row++)
                {
                    if (presets.GetInt32(row, "LevelId") is > 0 and var level && presets.GetInt32(row, "Populate") == 0)
                        _unpopulated.Add(level);
                }
            }

            _codes = data.Monsters.GroupBy(m => m.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
            (_monsters, _levels, _skills, _missiles) =
                (data.GetRequiredTable("monstats"), data.GetRequiredTable("monlvl"), data.GetRequiredTable("skills"), data.GetRequiredTable("missiles"));
            if (data.GetTable("monstats2") is { } bodies)
            {
                for (var row = 0; row < bodies.RowCount; row++)
                {
                    if (bodies.GetInt32(row, "MeleeRng") is > 0 and < NoSwing and var longer)
                        _longArms[bodies.GetString(row, "Id")] = longer;
                    if (bodies.GetInt32(row, "mKB") == 0)
                        _firm.Add(bodies.GetString(row, "Id"));
                }
            }

            var mods = data.GetRequiredTable("monumod");
            _constants = [.. Enumerable.Range(0, mods.RowCount).Select(r => mods.GetInt32(r, "constants"))];
            var difficulties = data.GetRequiredTable("difficultylevels");
            _bonuses = [.. Enumerable.Range(0, 3).Select(r => (difficulties.GetInt32(r, "UniqueDamageBonus"), difficulties.GetInt32(r, "ChampionDamageBonus"), difficulties.GetInt32(r, "MonsterSkillBonus")))];
            var rows = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var row = 0; row < _monsters.RowCount; row++)
                rows.TryAdd(_monsters.GetString(row, "Id"), row);
            foreach (var monster in data.Monsters)
                _rows.TryAdd(monster.Id, rows[monster.Code]);

            for (var row = 0; row < _skills.RowCount; row++)
                _skillRows.TryAdd(_skills.GetString(row, "skill"), row);
            for (var row = 0; row < _missiles.RowCount; row++)
                _missileRows.TryAdd(_missiles.GetString(row, "Missile"), row);
        }

        public int DrawnIn(AreaId area) => _areas.FindRow("Id", (int)area) is { } row ? _areas.GetInt32(row, "NumMon") : 0;

        public ImmutableArray<MonsterId> KindsIn(AreaId area, Difficulty difficulty)
        {
            if (_unpopulated.Contains((int)area) || _areas.FindRow("Id", (int)area) is not { } row)
                return [];
            var column = difficulty == Difficulty.Normal ? "mon" : "nmon";
            return [.. Enumerable.Range(1, 25).Select(n => _areas.GetColumnIndex($"{column}{n}")).Where(c => c >= 0)
                .Select(c => _areas.GetString(row, c)).Where(code => code.Length > 0 && _codes.ContainsKey(code)).Select(code => _codes[code]).Distinct()];
        }

        // monumod.txt's "constants", by the row each stands in ("*constant desc"): the life of a unique's minion, a champion
        // and a unique by difficulty, and the attack rating and elements they add.
        private int Constant(int row) => row < _constants.Length ? _constants[row] : 0;

        public MonsterMight? Work(MonsterId id, Difficulty difficulty, int areaLevel, MonsterType type)
        {
            if (!_rows.TryGetValue(id, out var row))
                return null;
            var d = (int)difficulty;
            var suffix = difficulty switch { Difficulty.Nightmare => "(N)", Difficulty.Hell => "(H)", _ => "" };
            int Cell(string column) => _monsters.GetInt32(row, column + suffix);
            string Text(string column) => _monsters.GetString(row, column);

            var own = Cell("Level");
            var boss = _monsters.GetInt32(row, "boss") != 0;
            var level = boss || difficulty == Difficulty.Normal || areaLevel <= 0 ? own : areaLevel;
            level += type switch { MonsterType.Champion => 2, MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Minion => 3, _ => 0 };
            level = Math.Clamp(level, 1, _levels.RowCount - 1);

            // A percentage of the level's number, or the number itself (noRatio: the act bosses and other placed ones).
            // ("L-": the expansion's numbers; they differ from the others in the life of Hell alone.)
            var plain = _monsters.GetInt32(row, "noRatio") != 0;
            double Scaled(string column, string of) => plain ? Cell(column) : Cell(column) * _levels.GetInt32(_levels.FindRow("Level", level) ?? level, $"L-{of}{suffix}") / 100.0;

            var (life, damage, rating, element) = type switch
            {
                MonsterType.Champion => (Constant(4 + d), _bonuses[d].Champion, Constant(10), (Constant(22 + d) + Constant(25 + d)) / 2),
                MonsterType.Unique or MonsterType.SuperUnique => (Constant(7 + d), _bonuses[d].Unique, Constant(13), (Constant(28 + d) + Constant(31 + d)) / 2),
                // (The tables give a minion more damage under Extra Strong alone; its blows are its leader's pack's, half theirs.)
                MonsterType.Minion => (Constant(1 + d), _bonuses[d].Unique / 2, Constant(12), (Constant(16 + d) + Constant(19 + d)) / 2),
                _ => (0, 0, 0, 0),
            };
            if (boss)
                (life, damage, rating, element) = (0, 0, 0, 0);

            // What the monster adds to its strikes of a mode, a swing or a cast.
            ImmutableArray<(Element Element, double Damage)> AddedTo(string mode)
            {
                var elements = ImmutableArray.CreateBuilder<(Element, double)>();
                for (var n = 1; n <= 3; n++)
                {
                    if (!Text($"El{n}Mode").Equals(mode, StringComparison.OrdinalIgnoreCase) || SkillTraits.ElementOf(Text($"El{n}Type")) is not { } kind)
                        continue;
                    // (A poison's numbers are a frame's, in 256ths, for its length.)
                    var middle = (Scaled($"El{n}MinD", "DM") + Scaled($"El{n}MaxD", "DM")) / 2 * (1 + element / 100.0);
                    elements.Add((kind, middle * Cell($"El{n}Pct") / 100.0 * (kind == Element.Poison ? Cell($"El{n}Dur") / 256.0 : 1)));
                }

                return elements.ToImmutable();
            }

            var blows = ImmutableArray.CreateBuilder<MonsterBlow>();
            // (The third swing, S1, for those who burn or freeze with it: the sand raiders.)
            foreach (var mode in new[] { "A1", "A2", "S1" })
            {
                var physical = (Scaled(mode + "MinD", "DM") + Scaled(mode + "MaxD", "DM")) / 2 * (1 + damage / 100.0);
                var elements = AddedTo(mode);
                if (mode == "S1" ? !elements.IsEmpty : physical > 0 || !elements.IsEmpty)
                    blows.Add(new MonsterBlow(physical, Math.Max(1, Scaled(mode + "TH", "TH") * (1 + rating / 100.0)), elements));
            }

            var poison = 0.0;
            for (var n = 1; n <= 3; n++)
                if (SkillTraits.ElementOf(Text($"El{n}Type")) == Element.Poison)
                    poison = Math.Max(poison, (Scaled($"El{n}MinD", "DM") + Scaled($"El{n}MaxD", "DM")) / 2 * (1 + element / 100.0) * FramesPerSecond / 256.0);

            var casts = false;
            var curses = new List<(string Name, int Level)>();
            for (var n = 1; n <= 8; n++)
            {
                if (Text($"Skill{n}") is { Length: > 0 } curse)
                    curses.Add((curse, Math.Max(1, _monsters.GetInt32(row, $"Sk{n}lvl")) + _bonuses[d].SkillLevels));
                if (Text($"Skill{n}") is { Length: > 0 } poisons)
                    poison = Math.Max(poison, PoisonOf(poisons, Math.Max(1, _monsters.GetInt32(row, $"Sk{n}lvl")) + _bonuses[d].SkillLevels) * (1 + element / 100.0));
                if (Text($"Skill{n}") is { Length: > 0 } name && Spell(name, Math.Max(1, _monsters.GetInt32(row, $"Sk{n}lvl")) + _bonuses[d].SkillLevels) is { } spell)
                {
                    // (With what it adds to its casts: more than half of a Black Soul's lightning. Left out, a point of lightning resistance counted a third of one of fire in Act 5,
                    // a helm and an armour with 110 of it were changed for faster casts, and two Black Souls said to take 91 life took all 1,387 in 1.7 s; run4685 14:52:44 and
                    // run4686 14:59:44, 2 January 2027.)
                    var cast = Text($"Sk{n}mode");
                    blows.Add(spell with
                    {
                        Elemental =
                        [
                            .. spell.Elemental.Select(e => (e.Element, e.Damage * (1 + element / 100.0))),
                            .. AddedTo(cast is "A1" or "A2" or "S1" ? "" : cast),
                        ],
                    });
                    casts = true;
                }
            }

            var standsOff = _monsters.GetInt32(row, "rangedtype") != 0;
            var shoots = casts || standsOff || Text("MissA1").Length > 0;
            return new MonsterMight(
                level,
                (Scaled("minHP", "HP") + Scaled("maxHP", "HP")) / 2 * (1 + life / 100.0),
                Math.Max(_monsters.GetInt32(row, "Velocity"), _monsters.GetInt32(row, "Run")),
                shoots ? ShotReach : SwingReach,
                FramesPerSecond / (BlowFrames + Math.Max(0, Cell("aidel"))),
                blows.ToImmutable(),
                _levels.GetInt32(_levels.FindRow("Level", level) ?? level, "L-DM" + suffix))
            {
                Walks = _monsters.GetInt32(row, "Velocity"),
                StandsOff = standsOff,
                Flies = _monsters.GetInt32(row, "flying") != 0,
                StandsFirm = _firm.Contains(Text("MonStatsEx")),
                Hurries = HurryOf(Text("AI")),
                LowersResistances = curses.Select(c => LowerResist(c.Name, c.Level)).DefaultIfEmpty(0).Max(),
                Ai = Text("AI"),
                PoisonPerSecond = poison,
                PauseFrames = Math.Max(0, Cell("aidel")),
                LongArm = _longArms.GetValueOrDefault(Text("MonStatsEx")),
                StrikesAround = Enumerable.Range(1, 8).Where(n => Text($"Sk{n}mode") is "A1" or "A2").Select(n => ShakesWithin(Text($"Skill{n}"))).DefaultIfEmpty(0).Max(),
                Moves = MovesOf(row, d, blows.Count > 0 ? blows.ToImmutable() : [], element),
                LowersPhysical = curses.Select(c => c.Name is "Amplify Damage" or "Decrepify" && _skillRows.TryGetValue(c.Name, out var curse)
                    ? Math.Abs(_skills.GetInt32(curse, "Param5")) : 0).DefaultIfEmpty(0).Max(),
            };
        }

        // Its swings and its skills one by one, by name: a swing as worked out above, a skill as Spell has it and more fully (its
        // missile's physical part, the missile it leaves where its own does nothing, a stream's every frame).
        private ImmutableArray<MonsterMove> MovesOf(int row, int d, ImmutableArray<MonsterBlow> blows, double element)
        {
            var moves = ImmutableArray.CreateBuilder<MonsterMove>();
            var swing = 0;
            foreach (var mode in new[] { "A1", "A2" })
            {
                // (The blows above are A1's and A2's first, in that order, each that does any harm.)
                var hurts = _monsters.GetString(row, mode + "MinD" + (d switch { 1 => "(N)", 2 => "(H)", _ => "" })).Length > 0 || Enumerable.Range(1, 3).Any(n => _monsters.GetString(row, $"El{n}Mode").Equals(mode, StringComparison.OrdinalIgnoreCase));
                if (hurts && swing < blows.Length)
                    moves.Add(new MonsterMove(mode, blows[swing++], 1, (int)BlowFrames, null));
            }

            for (var n = 1; n <= 8; n++)
            {
                if (_monsters.GetString(row, $"Skill{n}") is { Length: > 0 } name && Move(name, Math.Max(1, _monsters.GetInt32(row, $"Sk{n}lvl")) + _bonuses[d].SkillLevels, element) is { } move)
                    moves.Add(move);
            }

            return moves.ToImmutable();
        }

        private MonsterMove? Move(string name, int level, double element)
        {
            if (!_skillRows.TryGetValue(name, out var skill))
                return null;
            var summons = Find(_skills.GetString(skill, "summon"));
            MonsterBlow? blow = Damage(_skills, skill, "EType", "EMin", "EMinLev", "EMax", "EMaxLev", level);
            var (hits, frames) = (1, (int)BlowFrames);
            foreach (var column in new[] { "srvmissile", "srvmissilea" })
            {
                if (blow is not null || !_missileRows.TryGetValue(_skills.GetString(skill, column), out var missile))
                    continue;
                // (A missile that only makes others, a Firestorm's maker, harms by what it makes.)
                if (Thrown(missile, level) is null && _missileRows.TryGetValue(_missiles.GetString(missile, "SubMissile1"), out var made))
                    missile = made;
                blow = Thrown(missile, level);
                if (blow is not null && _missiles.GetInt32(missile, "DamageRate") > 0)
                {
                    // A stream: one missile each frame for as long as the skill's first parameter says (Diablo's hose 40, D2MOO's
                    // SKILLS_SrvDo152_DiabLight and SKILLS_SetInfernoFrame), or StreamHits where it says nothing.
                    var length = _skills.GetInt32(skill, "Param1");
                    (hits, frames) = length > StreamHits ? (length, Math.Max(frames, length)) : ((int)StreamHits, frames);
                }
            }

            blow = blow is null ? null : blow with { Elemental = [.. blow.Elemental.Select(e => (e.Element, e.Damage * (1 + element / 100.0)))] };
            return blow is null && summons is null ? new MonsterMove(name, null, 0, frames, null) : new MonsterMove(name, blow, blow is null ? 0 : hits, frames, summons);
        }

        // A missile's hit: its element's damage and its physical part, both by its level steps and its shift.
        private MonsterBlow? Thrown(int missile, int level)
        {
            var elemental = Damage(_missiles, missile, "EType", "EMin", "MinELev", "Emax", "MaxELev", level);
            var scale = _missiles.IsEmpty(missile, _missiles.GetColumnIndex("HitShift")) ? 1 : Math.Pow(2, _missiles.GetInt32(missile, "HitShift") - 8);
            var physical = (Stepped(_missiles, missile, "MinDamage", "MinLevDam", level) + Stepped(_missiles, missile, "MaxDamage", "MaxLevDam", level)) / 2 * scale;
            return physical <= 0 ? elemental : new MonsterBlow(physical, 0, elemental?.Elemental ?? []);
        }

        // Lower Resist, an Oblivion Knight's among their curses: the game's diminishing step between the row's two numbers.
        // (Level 3 and Nightmare's 3 more: 49. Run 2699, the Chaos Sanctuary: their fire 63 to 14, their cold -9 to -58.)
        private int LowerResist(string name, int level)
        {
            if (name is not ("Lower Resist" or "MonCurseCast") || !_skillRows.TryGetValue(name, out var row))
                return 0;
            int least = _skills.GetInt32(row, "Param5"), most = _skills.GetInt32(row, "Param6");
            return least + (most - least) * (110 * level / (level + 6)) / 100;
        }

        /// <summary>The kind its guards are of: its own, or the one it is followed by (<c>minion1</c>: a De Seis's Doom Knights).</summary>
        public MonsterId GuardOf(MonsterId monster) =>
            _rows.TryGetValue(monster, out var row) && _codes.TryGetValue(_monsters.GetString(row, "minion1"), out var guard) ? guard : monster;

        public MonsterPack PackOf(MonsterId monster) => _rows.TryGetValue(monster, out var row)
            ? new(monster, Math.Max(1, _monsters.GetInt32(row, "MaxGrp")), GuardOf(monster), _codes.ContainsKey(_monsters.GetString(row, "minion1")) ? Math.Max(0, _monsters.GetInt32(row, "PartyMax")) : 0)
            : new(monster, 1, monster, 0);

        public MonsterId? Find(string code) => _codes.TryGetValue(code, out var id) ? id : null;

        // How far about it a skill strikes with the monster's own swing: one with damage of its own, no missile and a radius of a
        // parameter ("par5"); 0 for any other.
        private int ShakesWithin(string name) =>
            _skillRows.TryGetValue(name, out var skill) && _skills.GetInt32(skill, "MaxDam") > 0 && _skills.GetString(skill, "srvmissile").Length == 0
            && _skills.GetString(skill, "aurarangecalc") is ['p', 'a', 'r', >= '1' and <= '9' and var number] ? _skills.GetInt32(skill, $"Param{number}") : 0;

        // A spell's elemental damage: the skill's own, else its missile's. Null for one without (a curse, a leap, a raise).
        private MonsterBlow? Spell(string name, int level)
        {
            if (!_skillRows.TryGetValue(name, out var skill))
                return null;
            if (Damage(_skills, skill, "EType", "EMin", "EMinLev", "EMax", "EMaxLev", level) is { } own)
                return own;
            foreach (var column in new[] { "srvmissile", "srvmissilea" })
            {
                if (_missileRows.TryGetValue(_skills.GetString(skill, column), out var missile)
                    && Damage(_missiles, missile, "EType", "EMin", "MinELev", "EMax", "MaxELev", level) is { } thrown)
                    // (A stream, an Inferno, meets them again and again while it lasts.)
                    return _missiles.GetInt32(missile, "DamageRate") > 0 ? thrown with { Elemental = [.. thrown.Elemental.Select(e => (e.Element, e.Damage * StreamHits))] } : thrown;
            }

            return null;
        }

        // A skill's poison a second at a level: its own EType pois, else its missiles' and theirs (a frame's 256ths, 25 a second).
        private double PoisonOf(string name, int level)
        {
            if (!_skillRows.TryGetValue(name, out var skill))
                return 0;
            double Of(ExcelTable table, int row, string minStep, string maxStep) => table.GetString(row, "EType") != "pois" ? 0
                : (Stepped(table, row, "EMin", minStep, level) + Stepped(table, row, "EMax", maxStep, level)) / 2 * FramesPerSecond / 256.0;
            var most = Of(_skills, skill, "EMinLev", "EMaxLev");
            foreach (var column in new[] { "srvmissile", "srvmissilea", "srvmissileb", "srvmissilec" })
            {
                if (_skills.GetColumnIndex(column) < 0 || !_missileRows.TryGetValue(_skills.GetString(skill, column), out var missile))
                    continue;
                most = Math.Max(most, Of(_missiles, missile, "MinELev", "MaxELev"));
                foreach (var sub in new[] { "SubMissile1", "SubMissile2", "SubMissile3" })
                    if (_missiles.GetColumnIndex(sub) >= 0 && _missileRows.TryGetValue(_missiles.GetString(missile, sub), out var child))
                        most = Math.Max(most, Of(_missiles, child, "MinELev", "MaxELev"));
            }

            return most;
        }

        // The levels from which the next of the five steps a level counts (as SkillDamage's).
        private static readonly ImmutableArray<int> StepsFrom = [1, 8, 16, 22, 28];

        // A number with what each level adds to it, in the five steps.
        private static double Stepped(ExcelTable table, int row, string first, string step, int level)
        {
            if (table.GetColumnIndex(first) < 0)
                return 0;
            double value = table.GetInt32(row, first);
            for (var i = 0; i < StepsFrom.Length; i++)
            {
                var to = i + 1 < StepsFrom.Length ? StepsFrom[i + 1] : int.MaxValue;
                if (table.GetColumnIndex($"{step}{i + 1}") >= 0)
                    value += table.GetInt32(row, $"{step}{i + 1}") * Math.Max(0, Math.Min(level, to) - StepsFrom[i]);
            }

            return value;
        }

        private static MonsterBlow? Damage(ExcelTable table, int row, string type, string min, string minStep, string max, string maxStep, int level)
        {
            if (SkillTraits.ElementOf(table.GetString(row, type)) is not { } element || element == Element.Poison)
                return null;
            var scale = table.IsEmpty(row, table.GetColumnIndex("HitShift")) ? 1 : Math.Pow(2, table.GetInt32(row, "HitShift") - 8);
            var damage = (Stepped(table, row, min, minStep, level) + Stepped(table, row, max, maxStep, level)) / 2 * scale;
            return damage > 0 ? new MonsterBlow(0, 0, [(element, damage)]) : null;
        }
    }
}
