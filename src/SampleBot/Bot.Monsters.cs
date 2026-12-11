using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    public IEnumerable<Monster> Enemies(Point from, int range) =>
        // (Not the barbarians freed from their cages in the Frigid Highlands, POW: she stepped back from one as from a monster.)
        reader.ReadMonsters().Where(m => m.IsEnemy && m.Class != MonsterId.POW && from.DistanceTo(m.Position) <= range).OrderBy(m => from.DistanceTo(m.Position));

    /// <summary>
    /// Monster levels this far below the character's give little experience (the game cuts it once the character is
    /// more than five levels above the monster), so a travelling character runs past them.
    /// </summary>
    public const int LowExperienceGap = 5;

    /// <summary>True when the monster's level (its area's, +2 for a champion, +3 for a unique) is worth fighting for.</summary>
    /// <summary>True when the monster's hits drain mana: a Ghost or another of its kind, a will-o'-wisp, or a unique with Mana Burn.</summary>
    public bool DrainsMana(Monster monster) =>
        data.Monsters.Find(monster.Class)?.DrainsMana == true || monster.Mods.Contains(ManaBurnMod);

    // monumod.txt: manahit (a unique's Mana Burn).
    private const int ManaBurnMod = 25;

    /// <summary>True when the character's attack costs mana (a spell on the right button, not Attack).</summary>
    public static bool AttackUsesMana(MainPlayer player) => player.RightSkill != SkillId.AttackSkill;

    public bool GivesExperience(MainPlayer player, Monster monster)
    {
        if (data.Levels.Find(player.Area)?.MonsterLevelIn(Act.Difficulty) is not { } level || level <= 0)
            return true;
        level += monster.Type switch { MonsterType.Champion => 2, MonsterType.Unique or MonsterType.SuperUnique => 3, _ => 0 };
        return level >= player.Level - LowExperienceGap;
    }

    // monumod.txt: lightning (Lightning Enchanted) and scarab (the beetles' charged bolts when hit).
    private const int LightningEnchantedMod = 17, ScarabMod = 20;

    /// <summary>True when hitting the monster lets loose lightning: Lightning Enchanted, or a scarab beetle.</summary>
    public static bool ShocksWhenHit(Monster monster) =>
        monster.Mods.Contains(LightningEnchantedMod) || monster.Mods.Contains(ScarabMod)
        || monster.Class is MonsterId.DungSoldier or MonsterId.SandWarrior or MonsterId.Scarab or MonsterId.SteelWeevil
            or MonsterId.AlbinoRoach or MonsterId.Scarab2 or MonsterId.SteelWeevil2 or MonsterId.SteelWeevil3;

    /// <summary>
    /// True when the monster resists the attack the character would make now so much (95% or more, such as
    /// Bishibosh against Fire Bolt: fire enchanted and magic resistant) that fighting it is a waste.
    /// </summary>
    // Act IV's trapped souls: fire-spitting traps in the walls, never hurt (twelve casts each, life still 100%).
    public bool IsImmune(MainPlayer player, Monster monster) =>
        monster.Class is MonsterId.TrappedSoul or MonsterId.TrappedSoul2 || !Combat.CanHurt(this, player, monster);

    /// <summary>
    /// True for a unique, champion or super unique that is lightning enchanted (Rakanishu, packs with it): every hit on it sends out charged bolts,
    /// which kill a low level character from full life within seconds.
    /// </summary>
    public bool IsDeadly(Monster monster) =>
        monster.Mods.Contains(LightningEnchanted)
        || (monster.Type == MonsterType.SuperUnique && data.Monsters.Find(monster.Class) is { } info
            && data.SuperUniques.Where(u => u.MonsterCode == info.Code).Any(u => u.Mods.First == LightningEnchanted || u.Mods.Second == LightningEnchanted || u.Mods.Third == LightningEnchanted));

    // monumod.txt: lightning enchanted (read on a unique Foul Crow; a unique Vile Hunter pack with it killed the
    // sorceress as she stepped out of a portal).
    private const int LightningEnchanted = 17;

    // The level below which deadly monsters are left alone.
    public const int DeadlyBelowLevel = 13;

    /// <summary>
    /// A monster's resistance: its class's for the difficulty (monstats.txt), with its unique modifiers (magic
    /// resistant +40 to fire, cold and lightning; fire, cold and lightning enchanted +50 to theirs) and what its stats
    /// add. A random unique's modifiers are not known, so they are not counted.
    /// </summary>
    public int Resistance(Monster monster, StatId resistance)
    {
        var info = data.Monsters.Find(monster.Class);
        var value = info?.ResistancesIn(_act?.Difficulty ?? Difficulty.Normal).Of(resistance) ?? 0;
        // The modifiers read from memory (any unique or champion), else a super unique's from superuniques.txt.
        IEnumerable<int> mods = monster.Mods;
        if (monster.Mods.Count == 0 && monster.Type == MonsterType.SuperUnique && info is not null
            && data.SuperUniques.FirstOrDefault(u => u.MonsterCode == info.Code) is { } unique)
            mods = [unique.Mods.First, unique.Mods.Second, unique.Mods.Third];
        {
            foreach (var mod in mods)
            {
                value += (mod, resistance) switch
                {
                    (8, StatId.FireResist or StatId.ColdResist or StatId.LightningResist) => 40,
                    (9, StatId.FireResist) or (17, StatId.LightningResist) or (18, StatId.ColdResist) => 50,
                    _ => 0,
                };
            }
        }

        // The game's own stat, when the monster carries it, already holds the base (monstats) and its modifiers: not
        // added to the table's (a Burning Dead's 50 fire read as 100, immune, and she hit them with her sword).
        return monster.GetStat(resistance) is { } inGame ? Math.Max(inGame, value) : value;
    }

    // How much further than the fight range summoners are gone for.
    private const int SummonerReach = 10;

    /// <summary>True when the monster makes more monsters (raises the dead, lets them out of a nest, lays eggs): it is fought first.</summary>
    public bool IsSummoner(Monster monster) => data.Monsters.Find(monster.Class)?.IsSummoner == true;

    /// <summary>
    /// The nearest other enemy standing in the line from <paramref name="from"/> to the target, which a bolt would hit
    /// instead; null when the line is free of monsters.
    /// </summary>
    public static Monster? InTheWay(Point from, Monster target, IEnumerable<Monster> enemies)
    {
        double dx = target.Position.X - from.X, dy = target.Position.Y - from.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1)
            return null;
        Monster? nearest = null;
        var nearestAlong = double.MaxValue;
        foreach (var other in enemies)
        {
            if (other.Id == target.Id)
                continue;
            double ox = other.Position.X - from.X, oy = other.Position.Y - from.Y;
            var along = (ox * dx + oy * dy) / length; // how far along the line
            var aside = Math.Abs(ox * dy - oy * dx) / length; // how far from it
            if (along > 0.5 && along < length - 1 && aside < InTheWayWidth && along < nearestAlong)
                (nearest, nearestAlong) = (other, along);
        }

        return nearest;
    }

    // Subtiles either side of a missile's line where a monster is hit instead of the target (a monster is about 2 wide).
    private const double InTheWayWidth = 1.6;

    /// <summary>Where the level places a monster of the class (a boss's preset), or null.</summary>
    public Point? PresetMonster(MonsterId monster)
    {
        var level = Act[Player().Area];
        return level.Presets.FirstOrDefault(p => p.Kind == PresetKind.Npc && p.ClassId == (int)monster) is { } preset && preset != default
            ? level.ToWorld(preset.Position)
            : null;
    }

    // ---- Calibration ----

    // How far above the feet each monster class is hovered (found once per class): a cast with the cursor on the monster
    // goes at it; one on the ground beside it goes where the cursor is.
    private readonly Dictionary<MonsterId, int> _aimHeights = [];
    private readonly Dictionary<MonsterId, int> _aimMisses = [];
    private static readonly int[] AimHeights = [55, 35, 75, 20];

    /// <summary>
    /// The height above its feet to aim at the monster: the one that puts it under the cursor (read back from the game,
    /// once per class); else low (15), so a missile at least flies along the ground at it. The one height for every
    /// class missed Act 4's Doom Knights and Gropers: the point above them was the ground behind, and Fire Balls flew
    /// past.
    /// </summary>
    public int AimHeightFor(Monster monster)
    {
        if (_aimHeights.TryGetValue(monster.Class, out var known))
            return known;
        var player = Player();
        foreach (var height in AimHeights)
        {
            var aim = Aim(player.Position, monster.Position, height);
            if (input.Peek(aim, reader.ReadHover) is { } hover && hover.Id == monster.Id)
            {
                _aimHeights[monster.Class] = height;
                if (height != window.AimHeight)
                    Log($"{monster.Class} is hovered {height} pixels above its feet.");
                return height;
            }
        }

        // Not found this time (it moved, it was dark): low for now, and looked for again (three times, then kept low).
        if ((_aimMisses[monster.Class] = _aimMisses.GetValueOrDefault(monster.Class) + 1) >= 3)
            _aimHeights[monster.Class] = 15;
        return 15;
    }

    /// <summary>
    /// Checks the screen mapping by putting the cursor on a nearby unit and reading back what is hovered, and finds how
    /// far above a unit's feet to aim (about 20 to 100 pixels at a height of 720 hover a unit).
    /// </summary>
    public void Calibrate()
    {
        var units = reader.ReadMonsters()
            .Where(m => Player().Position.DistanceTo(m.Position) is > 2 and < 16)
            .OrderBy(m => Player().Position.DistanceTo(m.Position))
            .Take(5)
            .ToList();
        foreach (var unit in units)
        {
            foreach (var height in new[] { 55, 40, 75, 25, 90 })
            {
                var player = Player();
                if (reader.ReadMonsters().FirstOrDefault(m => m.Id == unit.Id) is not { } now)
                    break;
                var aim = Aim(player.Position, now.Position, height);
                if (input.Peek(aim, reader.ReadHover) is { } hover && hover.Id == unit.Id)
                {
                    window.AimHeight = height;
                    Log($"Screen mapping checked on {unit.Class}: aiming {height} pixels above the feet.");
                    return;
                }
            }
        }

        // Moving or unlit monsters are often not hovered in time; the mapping was checked on town NPCs, so go on.
        window.AimHeight = 55;
        Log(units.Count == 0
            ? "No unit nearby to check the screen mapping with; aiming 55 pixels above the feet."
            : $"Warning: the cursor hovered none of {string.Join(", ", units.Select(u => u.Class))}; aiming 55 pixels above the feet.");
    }
}
