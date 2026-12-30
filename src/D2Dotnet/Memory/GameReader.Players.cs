// Memory layout from d2go pkg/memory/player.go and player_unit.go (github.com/hectorgimenez/d2go, MIT, (c) 2023 Héctor Giménez).

using System.Buffers.Binary;
using D2Dotnet.Game;

namespace D2Dotnet.Memory;

public sealed partial class GameReader
{
    // player.go, relative to the module base: the waypoint list of the waypoint menu.
    internal const nuint WaypointsAddress = 0x1D705F0; // d2go 0x2140E20 before Reign of the Warlock

    /// <summary>
    /// Every player unit: players, the player's corpse and the shared stash units (the 128 lists of the player unit
    /// table, each linked at <c>+0x150</c>).
    /// </summary>
    public IReadOnlyList<PlayerUnit> ReadPlayers() => Source is { } source ? source.Read<IReadOnlyList<PlayerUnit>>("Players") : Observed("Players", ReadPlayers(ReadHover()));

    /// <summary>The player this game client controls, or null when not in a game.</summary>
    public MainPlayer? ReadMainPlayer() =>
        Source is { } source ? source.Read<MainPlayer?>("MainPlayer") : Observed("MainPlayer", ReadPlayers(ReadHover()).FirstOrDefault(p => p.IsMainPlayer) is { } unit ? ReadMainPlayer(unit) : null);

    internal IReadOnlyList<PlayerUnit> ReadPlayers(HoveredUnit? hover)
    {
        var players = new List<PlayerUnit>();
        // Without the expansion offset, assume an expansion character (the D2R default).
        var isExpansion = Offsets.Expansion is not { } expansion
            || Process.ReadUInt16(unchecked(Process.ReadPointer(Module(expansion)) + 0x5C)) > 0;

        foreach (var unit in WalkUnitTable(Offsets.UnitTable))
        {
            unchecked
            {
                var id = new UnitId(Process.ReadUInt32(unit + 0x08));
                var inventory = Process.ReadPointer(unit + 0x90);

                var path = Process.ReadPointer(unit + 0x38);
                var room1 = Process.ReadPointer(path + 0x20);
                var room2 = Process.ReadPointer(room1 + 0x18);
                var level = Process.ReadPointer(room2 + 0x90);
                var area = (AreaId)Process.ReadUInt32(level + 0x1F8);
                var x = Process.ReadUInt16(path + 0x02);
                var y = Process.ReadUInt16(path + 0x06);

                var name = Process.ReadString(Process.ReadPointer(unit + 0x10));
                // The whole 8 bytes: in an expansion game the field at +0x70 is a pointer, and one at a 64 KiB boundary
                // (0x2BCADD40000, seen in a new game after a death) has its low 16 bits 0, which d2go's 16-bit read took
                // for "not the main player": no main player, so not in a game, while the character stood in the Rogue Encampment.
                var isMain = Process.ReadUInt64(inventory + (isExpansion ? (nuint)0x70 : 0x30)) > 0;
                // The corpse flag: +0x1A5 since Reign of the Warlock (d2go +0x1A6), observed on a corpse in town.
                var corpseFlag = Process.ReadByte(unit + 0x1A5);

                var statsEx = Process.ReadPointer(unit + 0x88);
                players.Add(new PlayerUnit
                {
                    Address = unit,
                    Id = id,
                    Name = name,
                    Area = area,
                    Position = new Point(x, y),
                    Mode = Process.ReadUInt32(unit + 0x0C),
                    IsMainPlayer = isMain,
                    IsCorpse = corpseFlag == 1 && inventory > 0 && x > 0 && y > 0,
                    IsHovered = hover is { } h && h.Is(UnitType.Player, id),
                    BaseStats = ReadStatList(statsEx + 0x30),
                    Stats = ReadStatList(statsEx + FullStatsOffset),
                    States = ReadStates(statsEx),
                });
            }
        }

        return players;
    }

    internal MainPlayer ReadMainPlayer(PlayerUnit unit)
    {
        unchecked
        {
            var skillList = Process.ReadPointer(unit.Address + 0x100);
            var left = Process.ReadPointer(Process.ReadPointer(skillList + 0x08));
            var right = Process.ReadPointer(Process.ReadPointer(skillList + 0x10));

            // Probably tied to the UI: only filled while the waypoint menu is open. Nine (area, active) pairs.
            // Reign of the Warlock: with the menu open in Act 1 it holds the act's nine waypoint areas (1, 3, 4, 5, 6, 27,
            // 29, 32, 35) with every second word 0, even for activated ones: the activation is kept elsewhere, so mostly
            // only the town's shows. (Standing in a level does not mean its waypoint is activated.)
            var waypoints = new List<AreaId>();
            var list = Process.ReadBytes(Module(WaypointsAddress), 0x48).AsSpan();
            for (var i = 0; i < 0x48; i += 8)
            {
                var area = (AreaId)BinaryPrimitives.ReadUInt32LittleEndian(list[i..]);
                var active = BinaryPrimitives.ReadUInt32LittleEndian(list[(i + 4)..]);
                if (area != AreaId.None && active == 1)
                    waypoints.Add(area);
            }

            return new MainPlayer
            {
                Address = unit.Address,
                Id = unit.Id,
                Name = unit.Name,
                Area = unit.Area,
                Position = unit.Position,
                IsMainPlayer = unit.IsMainPlayer,
                Mode = unit.Mode,
                IsCorpse = unit.IsCorpse,
                IsHovered = unit.IsHovered,
                Stats = unit.Stats,
                BaseStats = unit.BaseStats,
                States = unit.States,
                // The unit's class id (+0x04), as for objects; d2go's +0x174 reads 0 since Reign of the Warlock.
                Class = (CharacterClass)Process.ReadUInt32(unit.Address + 0x04),
                Skills = ReadSkills(skillList),
                LeftSkill = (SkillId)Process.ReadUInt16(left),
                RightSkill = (SkillId)Process.ReadUInt16(right),
                AvailableWaypoints = waypoints,
            };
        }
    }

    // The skill list linked at +0x08 from the list's first skill. A skill the character has points in and an item's charges of it are two
    // entries: theirs is the one without charges. (An item with Cloak of Shadows at level 13 in
    // charges read as 13 points, over their 1: the panel showed "Cloak of Shadows 13, 39 points spent" at 27, run3827 00:42,
    // 22 December 2026.) Otherwise a later entry replaces an earlier one.
    internal IReadOnlyDictionary<SkillId, SkillPoints> ReadSkills(nuint skillList)
    {
        var skills = new Dictionary<SkillId, SkillPoints>();
        var skill = Process.ReadPointer(skillList);
        for (var n = 0; skill != 0 && n < MaxListLength; n++)
        {
            unchecked
            {
                var id = (SkillId)Process.ReadUInt16(Process.ReadPointer(skill));
                var read = new SkillPoints(
                    Level: Process.ReadUInt16(skill + 0x38),
                    Quantity: Process.ReadUInt16(skill + 0x40),
                    Charges: Process.ReadUInt16(skill + 0x48));
                // (+0x44: the unit id of the item that gives the charges, all ones for a skill of the character's own; a ring's Dim Vision named the ring, 30 December 2026.)
                if (read.Charges > 0 && Process.ReadUInt32(skill + 0x44) is var item and not uint.MaxValue)
                    read = read with { Item = new UnitId(item) };
                skills[id] = skills.TryGetValue(id, out var before) ? Merged(before, read) : read;
                skill = Process.ReadPointer(skill + 0x08);
            }
        }

        return Freeze(skills);
    }

    // Two entries of one skill: theirs, the one without charges, whole. (Its charges are left out: a skill with charges is one
    // the character has from an item only, SwapCurses' test of their own curse.)
    internal static SkillPoints Merged(SkillPoints before, SkillPoints read) =>
        (before.Charges, read.Charges) switch
        {
            (0, > 0) => before,
            _ => read,
        };

    // The states the unit is in now: eight 32-bit flag words at +0xB30 (d2go +0xAD0), bit b of word i is state 32 * i + b. The eight
    // that follow, at +0xB50, are those it was in at any time of the game and never clear: read for these, Frozen Armor was cast once a
    // game, and a character once cursed or poisoned stayed so. (`probe stats --seconds 90` shows both as they change: beside Duriel the
    // potion's state came and went at +0xB30 and stood at +0xB50 with Stunned and the Frozen Armor of minutes ago; 24 December 2026.)
    internal IReadOnlyList<StateId> ReadStates(nuint statsEx)
    {
        var words = Process.ReadBytes(unchecked(statsEx + StatesOffset), StateWords * 4).AsSpan();
        var states = new List<StateId>();
        for (var i = 0; i < StateWords; i++)
            states.AddRange(StatesOfWord(BinaryPrimitives.ReadUInt32LittleEndian(words[(i * 4)..]), i));
        return states;
    }

    private const int StatesOffset = 0xB30, StateWords = 8;

    // The states of flag word `word`, lowest bit first.
    internal static IEnumerable<StateId> StatesOfWord(uint flags, int word)
    {
        for (var bit = 0; bit < 32; bit++)
        {
            if ((flags & (1u << bit)) != 0)
                yield return (StateId)(uint)((32 * word) + bit);
        }
    }

    /// <summary>
    /// The units of one unit type's table: <paramref name="tableOffset"/> (module-relative) holds 128 list heads; each
    /// unit links on at <c>+0x150</c> and at <c>+0x158</c>, and both links are followed (each unit once), keeping the
    /// units of the head's type. (Following +0x150 alone missed whole buckets: in one game Lut Gholein's Fara,
    /// Lysander, Drognan, Greiz, Elzix and Meshif were never read, though the townsfolk 95 subtiles off were, and
    /// the bot walked between Fara's place and the town's centre for minutes.)
    /// </summary>
    internal IEnumerable<nuint> WalkUnitTable(nuint tableOffset)
    {
        var heads = Process.ReadBytes(Module(tableOffset), UnitTableSize);
        var seen = new HashSet<nuint>();
        var pending = new Stack<nuint>();
        for (var i = 0; i < UnitTableBuckets; i++)
        {
            var head = (nuint)BinaryPrimitives.ReadUInt64LittleEndian(heads.AsSpan(i * 8));
            if (head == 0)
                continue;
            var type = Process.ReadUInt32(head);
            pending.Push(head);
            while (pending.Count > 0 && seen.Count < MaxListLength)
            {
                var unit = pending.Pop();
                if (unit == 0 || !seen.Add(unit))
                    continue;
                // (A unit of another type among them is passed over, not the units after it.)
                if (Process.ReadUInt32(unit) == type)
                    yield return unit;
                var next = Process.ReadBytes(unchecked(unit + 0x150), 16);
                pending.Push((nuint)BinaryPrimitives.ReadUInt64LittleEndian(next.AsSpan(8)));
                pending.Push((nuint)BinaryPrimitives.ReadUInt64LittleEndian(next));
            }
        }
    }
}
