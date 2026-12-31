// Memory layout from d2go pkg/memory/monsters.go and object.go (github.com/hectorgimenez/d2go, MIT, (c) 2023 Héctor Giménez).

using System.Buffers.Binary;
using System.Collections.Frozen;
using D2Dotnet.Game;

namespace D2Dotnet.Memory;

public sealed partial class GameReader
{
    // Unit tables, after the player table (module-relative offsets from the player table).
    internal const nuint MonsterTable = 1024;
    internal const nuint ObjectTable = 2 * 1024;
    internal const nuint ItemTable = 4 * 1024;
    internal const nuint TileTable = 5 * 1024;
    internal const nuint MissileTable = 3 * 1024;

    // The second set of six tables, of the units the game client made itself.
    internal const nuint ClientUnits = 6 * 1024;

    // A monster unit's mode (+0x0C) while it dies and once it is dead.
    internal const uint MonsterModeDeath = 0;
    internal const uint MonsterModeDead = 12;

    // objects.txt OperateFn of shrines.
    internal const int ShrineOperateFn = 2;

    // Critters, town folk, traps, summons and other units that are not enemies (d2go shouldBeIgnored's list).
    internal static readonly FrozenSet<MonsterId> IgnoredMonsters = new[]
    {
        MonsterId.Chicken, MonsterId.Rat, MonsterId.Rogue, MonsterId.HellMeteor, MonsterId.Bird, MonsterId.Bird2, MonsterId.Bat,
        MonsterId.Act2Male, MonsterId.Act2Female, MonsterId.Act2Child, MonsterId.Cow, MonsterId.Camel, MonsterId.Act2Guard,
        MonsterId.Act2Vendor, MonsterId.Act2Vendor2, MonsterId.Maggot, MonsterId.Bug, MonsterId.Scorpion, MonsterId.Rogue2,
        MonsterId.Rogue3, MonsterId.Larva, MonsterId.Familiar, MonsterId.Act3Male, MonsterId.Act3Female, MonsterId.Snake,
        MonsterId.Parrot, MonsterId.Fish, MonsterId.EvilHole, MonsterId.EvilHole2, MonsterId.EvilHole3, MonsterId.EvilHole4,
        MonsterId.EvilHole5, MonsterId.FireboltTrap, MonsterId.HorzMissileTrap, MonsterId.VertMissileTrap,
        MonsterId.PoisonCloudTrap, MonsterId.LightningTrap, MonsterId.InvisoSpawner, MonsterId.Guard, MonsterId.MiniSper,
        MonsterId.BoneWall, MonsterId.Hydra, MonsterId.Hydra2, MonsterId.Hydra3, MonsterId.SevenTombs, MonsterId.IronWolf,
        MonsterId.CompellingOrbNpc, MonsterId.SpiritMummy, MonsterId.Act2Guard4, MonsterId.Act2Guard5, MonsterId.Window,
        MonsterId.Window2, MonsterId.MephistoSpirit, MonsterId.WakeOfDestruction, MonsterId.ChargedBoltSentry,
        MonsterId.LightningSentry, MonsterId.InvisiblePet, MonsterId.InfernoSentry, MonsterId.DeathSentry, MonsterId.BaalThrone,
        MonsterId.InjuredBarbarian, MonsterId.InjuredBarbarian2, MonsterId.InjuredBarbarian3, MonsterId.DemonHole,
    }.ToFrozenSet();

    /// <summary>
    /// The living monsters, NPCs, mercenaries and summons of the monster unit table, nearest to the player first.
    /// Critters, town folk, traps and similar units are left out unless they give experience.
    /// </summary>
    public IReadOnlyList<Monster> ReadMonsters()
    {
        if (Source is { } source)
            return source.Read<IReadOnlyList<Monster>>("Monsters");
        // (Once per generation for the thread that read them: every tactic, the target's choice and each landing searched asked
        // the game's memory again, about 4 ms a read, 115 ms of a fight tick among four Oblivion Knights, run3595 23:49:34.)
        return Observed("Monsters", Kept(ref _keptMonsters, () => ReadMonsterTable(PlayerPosition(), ReadHover()).Living));
    }

    /// <summary>
    /// The read generation (<c>GameStateGeneration</c>: it moves on at every input and every wait of the game's clock), by
    /// which the unit tables (<see cref="ReadMonsters"/>, <see cref="ReadMissiles"/>, <see cref="ReadSentries"/>) are read once
    /// from the game's memory for the thread that asks; null: every read from it.
    /// </summary>
    public Func<long>? Generation { get; set; }

    private sealed record KeptRead<T>(long Generation, int Thread, T Value);

    // What was read for this generation on this thread, or read now and kept. (Another thread, the survival watch, reads
    // afresh: its own reads are not the flow's moment.)
    private T Kept<T>(ref KeptRead<T>? slot, Func<T> read)
    {
        var thread = Environment.CurrentManagedThreadId;
        if (Generation?.Invoke() is { } now && Volatile.Read(ref slot) is { } kept && kept.Generation == now && kept.Thread == thread)
            return kept.Value;
        var value = read();
        if (Generation?.Invoke() is { } then)
            Volatile.Write(ref slot, new KeptRead<T>(then, thread, value));
        return value;
    }

    private KeptRead<IReadOnlyList<Monster>>? _keptMonsters;
    private KeptRead<IReadOnlyList<Missile>>? _keptMissiles;
    private KeptRead<IReadOnlyList<Monster>>? _keptSentries;

    /// <summary>Diagnostics: the next-unit offset <see cref="ScanUnitTables"/> follows unless told another.</summary>
    public const int DefaultScanNext = 0x150;

    /// <summary>Diagnostics: every unit of the first tables, by table and bucket.</summary>
    /// <param name="tables">How many unit tables to scan.</param>
    /// <param name="next">The offset of the next-unit pointer in a unit, followed through each bucket (was the static
    /// <c>ScanNext</c>, a parameter of the scan since stage 13 of the architecture's migration).</param>
    public IReadOnlyList<(int Table, int Bucket, uint Type, int Class, uint Id)> ScanUnitTables(int tables, int next = DefaultScanNext) =>
        Source is { } source
            ? source.Read<IReadOnlyList<(int Table, int Bucket, uint Type, int Class, uint Id)>>("UnitTables")
            : Observed("UnitTables", ScanUnitTablesCore(tables, next));

    private IReadOnlyList<(int Table, int Bucket, uint Type, int Class, uint Id)> ScanUnitTablesCore(int tables, int next)
    {
        var found = new List<(int, int, uint, int, uint)>();
        for (var table = 0; table < tables; table++)
        {
            var heads = Process.ReadBytes(Module(unchecked(Offsets.UnitTable + (nuint)(table * UnitTableSize))), UnitTableSize);
            for (var bucket = 0; bucket < UnitTableBuckets; bucket++)
            {
                var unit = (nuint)BinaryPrimitives.ReadUInt64LittleEndian(heads.AsSpan(bucket * 8));
                for (var n = 0; unit != 0 && n < 64; n++)
                {
                    found.Add((table, bucket, Process.ReadUInt32(unit), (int)Process.ReadUInt32(unchecked(unit + 4)), Process.ReadUInt32(unchecked(unit + 8))));
                    unit = Process.ReadPointer(unchecked(unit + (nuint)next));
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Every unit of the monster unit table, unfiltered (town folk, critters and traps too), with its class id as the
    /// game holds it, its mode and where it is: for seeing what <see cref="ReadMonsters"/> leaves out.
    /// </summary>
    public IReadOnlyList<(int Class, uint Mode, Point Position)> ReadMonsterUnits() =>
        Source is { } source ? source.Read<IReadOnlyList<(int Class, uint Mode, Point Position)>>("MonsterUnits") : Observed("MonsterUnits", ReadMonsterUnitsCore());

    private IReadOnlyList<(int Class, uint Mode, Point Position)> ReadMonsterUnitsCore()
    {
        var units = new List<(int, uint, Point)>();
        foreach (var unit in WalkUnitTable(unchecked(Offsets.UnitTable + MonsterTable)))
        {
            var path = Process.ReadPointer(unchecked(unit + 0x38));
            units.Add(((int)Process.ReadUInt32(unit + 0x04), Process.ReadUInt32(unchecked(unit + 0x0C)),
                new Point(Process.ReadUInt16(unchecked(path + 0x02)), Process.ReadUInt16(unchecked(path + 0x06)))));
        }

        return units;
    }

    // Of those, the ones that harm them where they stand: a monster's hydras (the Council's, Baal's priests') and the traps.
    internal static readonly FrozenSet<MonsterId> SentryMonsters = new[]
    {
        MonsterId.Hydra, MonsterId.Hydra2, MonsterId.Hydra3, MonsterId.FireboltTrap, MonsterId.HorzMissileTrap, MonsterId.VertMissileTrap,
        MonsterId.PoisonCloudTrap, MonsterId.LightningTrap,
    }.ToFrozenSet();

    /// <summary>
    /// The units that harm them where they stand and are never fought: the hydras a monster raises, and the traps; left out of
    /// <see cref="ReadMonsters"/>. Nearest to the player first. None from a recorded source (it keeps none).
    /// </summary>
    // (The user, 17 December 2026: "It's standing directly in them", the Council's hydras in Travincal, which nothing read.)
    public IReadOnlyList<Monster> ReadSentries()
    {
        if (Source is not null)
            return [];
        // (Once per generation, as the monsters: asked with the ground fire by each landing weighed.)
        return Kept(ref _keptSentries, ReadSentriesCore);
    }

    private IReadOnlyList<Monster> ReadSentriesCore() => ReadUnitsOf(SentryMonsters);

    /// <summary>
    /// The Assassin's traps standing (Wake of Fire, the sentries, Blade Sentinel), left out of <see cref="ReadMonsters"/> as
    /// they are never fought: what their trap laying counts before laying more. Nearest to the player first. None from a
    /// recorded source.
    /// </summary>
    // (Counted from ReadMonsters, which leaves them out, none ever stood: the character laid two Wake of Fire traps three times a
    // second at Mephisto and fourteen in three seconds at Izual, and ran out of mana in both fights; run3818, 21 December 2026.)
    public IReadOnlyList<Monster> ReadTraps() => Source is not null ? [] : Kept(ref _keptTraps, () => ReadUnitsOf(TrapMonsters));

    private KeptRead<IReadOnlyList<Monster>>? _keptTraps;

    /// <summary>
    /// The standing bones of a Necromancer's Bone Wall or Bone Prison, left out of <see cref="ReadMonsters"/> as they are never fought: a wall to the
    /// character too while they stand. Nearest to the player first.
    /// </summary>
    // (Both of a player's skills raise "bonewall" (skills.txt's summon column); a monster's prison is of boneprison1 to 4, which are read as monsters. Unread, the character's own bones
    // in a lane of the Maggot Lair were taken for a wall the map does not show, and the way was given up for the town three times; run4567 04:17:44-04:20:22, 31 December 2026.)
    public IReadOnlyList<Monster> ReadBones() =>
        Source is not null ? [.. ReadMonsters().Where(m => m.Class == MonsterId.BoneWall)] : Kept(ref _keptBones, () => ReadUnitsOf(BoneMonsters));

    private KeptRead<IReadOnlyList<Monster>>? _keptBones;

    internal static readonly FrozenSet<MonsterId> BoneMonsters = new[] { MonsterId.BoneWall }.ToFrozenSet();

    // The units the Assassin's trap skills raise (skills.txt's summon column of the assassintrap pets).
    internal static readonly FrozenSet<MonsterId> TrapMonsters = new[]
    {
        MonsterId.WakeOfDestruction, MonsterId.ChargedBoltSentry, MonsterId.LightningSentry, MonsterId.InfernoSentry,
        MonsterId.DeathSentry, MonsterId.BladeCreeper,
    }.ToFrozenSet();

    // The living units of the monster table of the classes given, nearest to the player first.
    private IReadOnlyList<Monster> ReadUnitsOf(FrozenSet<MonsterId> classes)
    {
        var origin = PlayerPosition();
        var found = new List<Monster>();
        foreach (var unit in WalkUnitTable(unchecked(Offsets.UnitTable + MonsterTable)))
        {
            unchecked
            {
                var monsterClass = (MonsterId)Process.ReadUInt32(unit + 0x04);
                if (!classes.Contains(monsterClass) || Process.ReadUInt32(unit + 0x0C) is MonsterModeDeath or MonsterModeDead)
                    continue;
                var path = Process.ReadPointer(unit + 0x38);
                found.Add(new Monster
                {
                    Id = new UnitId(Process.ReadUInt32(unit + 0x08)),
                    Class = monsterClass,
                    Position = new Point(Process.ReadUInt16(path + 0x02), Process.ReadUInt16(path + 0x06)),
                    Mode = Process.ReadUInt32(unit + 0x0C),
                });
            }
        }

        return NearestFirst(found, m => m.Position, origin);
    }

    /// <summary>The dead monsters of the monster unit table, nearest to the player first, with the same exclusions as <see cref="ReadMonsters"/>.</summary>
    public IReadOnlyList<Monster> ReadCorpses() => Source is { } source ? source.Read<IReadOnlyList<Monster>>("Corpses") : Observed("Corpses", ReadMonsterTable(PlayerPosition(), ReadHover()).Dead);

    /// <summary>The objects (unit type 2) of the object unit table, nearest to the player first.</summary>
    public IReadOnlyList<GameObject> ReadObjects() => Source is { } source ? source.Read<IReadOnlyList<GameObject>>("Objects") : Observed("Objects", ReadObjects(PlayerPosition(), ReadHover()));

    /// <summary>
    /// The missiles in the game (bolts in flight, fire on the ground), nearest the player first; each named from
    /// missiles.txt, with <see cref="Missile.IsGroundFire"/> for fire that stays where it is.
    /// </summary>
    public IReadOnlyList<Missile> ReadMissiles()
    {
        if (Source is { } source)
            return source.Read<IReadOnlyList<Missile>>("Missiles");
        // (Once per generation, as the monsters: the ground fire was read again for each spot a hop out or a hop to a raiser
        // weighed, 21-47 ms a landing at the Chaos Sanctuary, run3597 00:10:30-39.)
        return Observed("Missiles", Kept(ref _keptMissiles, ReadMissilesCore));
    }

    private IReadOnlyList<Missile> ReadMissilesCore()
    {
        var missiles = new List<Missile>();
        // (The game keeps two sets of the six tables: the units its server told it of, and those it made itself. Its own
        // code indexes the second 0x1800 on, six tables. Most missiles of a cast are in the second: until 2026-12-14 only the
        // first was read, and in all the nights' logs not one of their own hundreds of Meteors, nor any Meteor's flames, was
        // ever seen.)
        foreach (var unit in WalkUnitTable(unchecked(Offsets.UnitTable + MissileTable))
                     .Concat(WalkUnitTable(unchecked(Offsets.UnitTable + ClientUnits + MissileTable))))
        {
            unchecked
            {
                if (Process.ReadUInt32(unit + 0x00) != (uint)UnitType.Missile)
                    continue;
                var missileClass = (int)Process.ReadUInt32(unit + 0x04);
                var id = new UnitId(Process.ReadUInt32(unit + 0x08));
                if (id.Value == uint.MaxValue)
                    continue; // (a unit being freed, as in ReadMonsterTable)
                // A missile moves like a monster: the dynamic path's whole-subtile position.
                var path = Process.ReadPointer(unit + 0x38);
                var position = new Point(Process.ReadUInt16(path + 0x02), Process.ReadUInt16(path + 0x06));
                var info = Database.Missiles.GetValueOrDefault(missileClass);
                missiles.Add(new Missile
                {
                    Id = id,
                    Class = missileClass,
                    Name = info?.Name,
                    Position = position,
                    IsGroundFire = info?.IsGroundFire ?? false,
                    Element = info?.Element ?? "",
                    Velocity = info?.Velocity ?? 0,
                });
            }
        }

        return NearestFirst(missiles, m => m.Position, PlayerPosition());
    }

    /// <summary>
    /// The level warps near the player (stairs, ladders, cave mouths: the game's tile units), nearest first: where each
    /// is and the <c>lvlwarp</c> row it is (its class). Only those of the rooms the game has loaded round the player.
    /// </summary>
    public IReadOnlyList<LevelWarp> ReadWarps()
    {
        if (Source is { } source)
            return source.Read<IReadOnlyList<LevelWarp>>("Warps");
        var origin = PlayerPosition();
        var warps = new List<LevelWarp>();
        foreach (var unit in WalkUnitTable(unchecked(Offsets.UnitTable + TileTable)))
        {
            unchecked
            {
                if (Process.ReadUInt32(unit + 0x00) != (uint)UnitType.Tile)
                    continue;
                var path = Process.ReadPointer(unit + 0x38);
                warps.Add(new LevelWarp(
                    new UnitId(Process.ReadUInt32(unit + 0x08)),
                    (int)Process.ReadUInt32(unit + 0x04),
                    new Point(Process.ReadUInt16(path + 0x10), Process.ReadUInt16(path + 0x14))));
            }
        }

        return Observed("Warps", NearestFirst(warps, w => w.Position, origin));
    }

    private Point PlayerPosition() => ReadPlayers(null).FirstOrDefault(p => p.IsMainPlayer)?.Position ?? default;

    // A super unique's superuniques.txt row in its monster data.
    internal const nuint SuperUniqueIdOffset = 0x2A;

    internal (IReadOnlyList<Monster> Living, IReadOnlyList<Monster> Dead) ReadMonsterTable(Point origin, HoveredUnit? hover)
    {
        var living = new List<Monster>();
        var dead = new List<Monster>();
        foreach (var unit in WalkUnitTable(unchecked(Offsets.UnitTable + MonsterTable)))
        {
            unchecked
            {
                var data = Process.ReadBytes(unit, 144).AsSpan();
                var monsterClass = (MonsterId)BinaryPrimitives.ReadUInt32LittleEndian(data[0x04..]);
                var id = new UnitId(BinaryPrimitives.ReadUInt32LittleEndian(data[0x08..]));
                // (A unit the game is freeing has the id 0xFFFFFFFF, and two such were read at once in the Chaos Sanctuary:
                // every dictionary of monsters by id threw, and the game was left; run3767, 07:02:42, 21 December 2026.)
                if (id.Value == uint.MaxValue)
                    continue;
                var unitData = (nuint)BinaryPrimitives.ReadUInt64LittleEndian(data[0x10..]);
                var typeFlag = Process.ReadByte(unitData + 0x1A);
                // The unique modifiers (monumod.txt ids, 0 ending the list) after the type flag, the last animation
                // mode and a word: +0x20 with D2R's 8-byte stats pointer (classic +0x1C). To be checked against known
                // super uniques (Bishibosh: 8 magic resistant, 9 fire enchanted).
                var modBytes = Process.ReadBytes(unitData + 0x20, 10);
                var mods = modBytes.TakeWhile(b => b != 0).Select(b => (int)b).ToArray();
                var type = MonsterTypeOf(typeFlag);
                // (A boss by the game's tables is one whatever its flag: Duriel, met again after a trip to town, had none, and no golem
                // and no walk away came for a "normal" monster; run3906 09:59:02, 23 December 2026.)
                if (type == MonsterType.Normal && _bosses.Value.Contains(monsterClass))
                    type = MonsterType.Unique;
                int? superUnique = type == MonsterType.SuperUnique ? Process.ReadUInt16(unitData + SuperUniqueIdOffset) : null;
                // Dying (mode 0) or dead (12). d2go read a flag at +0x1A6, which Reign of the Warlock no longer sets for
                // dead monsters (observed in a running game: every corpse in mode 12, the byte 0).
                var mode = BinaryPrimitives.ReadUInt32LittleEndian(data[0x0C..]);
                var isCorpse = mode is MonsterModeDeath or MonsterModeDead;

                var path = Process.ReadPointer(unit + 0x38);
                var position = new Point(Process.ReadUInt16(path + 0x02), Process.ReadUInt16(path + 0x06));

                var statsEx = (nuint)BinaryPrimitives.ReadUInt64LittleEndian(data[0x88..]);
                var stats = ReadMonsterStats(Process.ReadPointer(statsEx + 0x30), Process.ReadUInt64(statsEx + 0x38));

                // This excludes good NPCs but includes mercenaries.
                if (IgnoredMonsters.Contains(monsterClass) && (stats.GetValue(StatId.Experience) ?? 0) <= 0)
                    continue;
                // (A mercenary another was hired over stays in the table for minutes, alive and nowhere: taken for the one who
                // follows, that one's death would go unseen. Run3950 20:41:20, 23 December 2026.)
                if (position is { X: 0, Y: 0 } && (stats.GetValue(StatId.Experience) ?? 0) > 0)
                    continue;

                (isCorpse ? dead : living).Add(new Monster
                {
                    Id = id,
                    Class = monsterClass,
                    Type = type,
                    Mods = mods,
                    SuperUniqueId = superUnique,
                    Position = position,
                    Mode = mode,
                    // (Only a living boss's: a read of the game's memory more for each.)
                    States = !isCorpse && type is (MonsterType.Unique or MonsterType.SuperUnique) ? ReadStates(statsEx) : [],
                    IsHovered = hover is { } h && h.Is(UnitType.Monster, id),
                    Stats = stats,
                    CannotBeKilled = _unkillable.Value.Contains(monsterClass),
                });
            }
        }

        return (NearestFirst(living, m => m.Position, origin), NearestFirst(dead, m => m.Position, origin));
    }

    /// <summary>
    /// The skills of a monster in sight (a mercenary's: which aura, which arrows), as the game holds them for any unit; empty for
    /// one not there, or with none.
    /// </summary>
    /// <param name="monster">Its id.</param>
    public IReadOnlyDictionary<SkillId, SkillPoints> ReadSkillsOf(UnitId monster)
    {
        if (Source is { } source)
            return source.Read<IReadOnlyDictionary<SkillId, SkillPoints>>("SkillsOf");
        foreach (var unit in WalkUnitTable(unchecked(Offsets.UnitTable + MonsterTable)))
        {
            unchecked
            {
                if (Process.ReadUInt32(unit + 0x08) == monster.Value)
                    return Observed("SkillsOf", Process.ReadPointer(unit + 0x100) is var list and not 0 ? ReadSkills(list) : System.Collections.Frozen.FrozenDictionary<SkillId, SkillPoints>.Empty);
            }
        }

        return System.Collections.Frozen.FrozenDictionary<SkillId, SkillPoints>.Empty;
    }

    // The unit data's type flag.
    internal static MonsterType MonsterTypeOf(byte typeFlag) => typeFlag switch
    {
        10 => MonsterType.SuperUnique,
        1 << 2 or 12 => MonsterType.Champion,
        1 << 3 => MonsterType.Unique,
        1 << 4 => MonsterType.Minion,
        _ => MonsterType.Normal,
    };

    // count 8-byte entries (layer u16, id u16, value u32) from `list`; d2go read them from list + 0x2 as (id u16, value
    // u32), dropping the layer. Values are signed and not rescaled; a later entry for the same stat (id and layer)
    // replaces the value of an earlier one.
    internal StatList ReadMonsterStats(nuint list, ulong count)
    {
        if (count == 0 || count > MaxStats)
            return StatList.Empty;

        var buffer = Process.ReadBytes(list, (int)count * 8).AsSpan();
        var stats = new List<Stat>((int)count);
        for (var i = 0; i < (int)count; i++)
        {
            var entry = buffer[(i * 8)..];
            var stat = new Stat(
                (StatId)BinaryPrimitives.ReadInt16LittleEndian(entry[0x2..]),
                BinaryPrimitives.ReadInt32LittleEndian(entry[0x4..]),
                BinaryPrimitives.ReadUInt16LittleEndian(entry));
            var existing = stats.FindIndex(s => s.Id == stat.Id && s.Layer == stat.Layer);
            if (existing < 0)
                stats.Add(stat);
            else
                stats[existing] = stat;
        }

        return new StatList(stats);
    }

    internal IReadOnlyList<GameObject> ReadObjects(Point origin, HoveredUnit? hover)
    {
        var objects = new List<GameObject>();
        foreach (var unit in WalkUnitTable(unchecked(Offsets.UnitTable + ObjectTable)))
        {
            unchecked
            {
                if (Process.ReadUInt32(unit + 0x00) != (uint)UnitType.Object)
                    continue;

                var objectClass = (ObjectId)Process.ReadUInt32(unit + 0x04);
                var id = new UnitId(Process.ReadUInt32(unit + 0x08));
                if (id.Value == uint.MaxValue)
                    continue; // (a unit being freed, as in ReadMonsterTable)
                var mode = Process.ReadUInt32(unit + 0x0c);
                var path = Process.ReadPointer(unit + 0x38);
                var position = new Point(Process.ReadUInt16(path + 0x10), Process.ReadUInt16(path + 0x14));

                // The same unit data byte is the shrine type of a shrine and the interact type of any other object.
                var unitData = Process.ReadPointer(unit + 0x10);
                var typeByte = Process.ReadByte(unitData + 0x08);
                var isShrine = Database.Objects.Find(objectClass)?.OperateFn == ShrineOperateFn;

                objects.Add(new GameObject
                {
                    Id = id,
                    Class = objectClass,
                    Position = position,
                    IsHovered = hover is { } h && h.Is(UnitType.Object, id),
                    IsSelectable = mode == 0,
                    Mode = mode,
                    InteractType = isShrine ? InteractType.None : (InteractType)typeByte,
                    Shrine = isShrine ? (ShrineType)typeByte : null,
                    Owner = Process.ReadString(unitData + 0x34, 32),
                });
            }
        }

        return NearestFirst(objects, o => o.Position, origin);
    }
}
