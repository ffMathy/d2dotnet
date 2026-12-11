using System.Collections.Immutable;
using D2Dotnet;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // Stage 34 of docs/architecture.md: the monster reads are the library's World.MonsterQueries (Bot.Combat.cs),
    // moved verbatim; these forward to it.
    public IEnumerable<Monster> Enemies(Point from, int range) => MonsterQueries.Enemies(from, range);

    /// <summary>
    /// Monster levels this far below the character's give little experience (the game cuts it once the character is
    /// more than five levels above the monster), so a travelling character runs past them.
    /// </summary>
    public const int LowExperienceGap = MonsterQueries.LowExperienceGap;

    /// <summary>True when the monster's hits drain mana: a Ghost or another of its kind, a will-o'-wisp, or a unique with Mana Burn.</summary>
    public bool DrainsMana(Monster monster) => MonsterQueries.DrainsMana(monster);

    /// <summary>True when the character's attack costs mana (a spell on the right button, not Attack).</summary>
    public static bool AttackUsesMana(MainPlayer player) => MonsterQueries.AttackUsesMana(player);

    /// <summary>True when the monster's level (its area's, +2 for a champion, +3 for a unique) is worth fighting for.</summary>
    public bool GivesExperience(MainPlayer player, Monster monster) => MonsterQueries.GivesExperience(player, monster);

    /// <summary>True when hitting the monster lets loose lightning: Lightning Enchanted, or a scarab beetle.</summary>
    public static bool ShocksWhenHit(Monster monster) => MonsterQueries.ShocksWhenHit(monster);

    /// <summary>True when the monster resists the attack the character would make now so much that fighting it is a waste.</summary>
    public bool IsImmune(MainPlayer player, Monster monster) => MonsterQueries.IsImmune(player, monster);

    /// <summary>True for a unique, champion or super unique that is lightning enchanted.</summary>
    public bool IsDeadly(Monster monster) => MonsterQueries.IsDeadly(monster);

    // The level below which deadly monsters are left alone.
    public const int DeadlyBelowLevel = MonsterQueries.DeadlyBelowLevel;

    /// <summary>A monster's resistance, with its modifiers and what its stats add.</summary>
    public int Resistance(Monster monster, StatId resistance) => MonsterQueries.Resistance(monster, resistance);

    // How much further than the fight range summoners are gone for.
    private const int SummonerReach = MonsterQueries.SummonerReach;

    /// <summary>True when the monster makes more monsters: it is fought first.</summary>
    public bool IsSummoner(Monster monster) => MonsterQueries.IsSummoner(monster);

    /// <summary>The nearest other enemy standing in the line from <paramref name="from"/> to the target, or null.</summary>
    public static Monster? InTheWay(Point from, Monster target, IEnumerable<Monster> enemies) => MonsterQueries.InTheWay(from, target, enemies);

    /// <summary>Where the level places a monster of the class (a boss's preset), or null.</summary>
    // (The lookup moved to D2Dotnet.Maps.MapLevel.FindPreset, stage 11.)
    // (Stage 69: the ActMapCache's; a forwarder while the seams call it.)
    public Point? PresetMonster(MonsterId monster) => ActMap.PresetMonster(Player().Area, monster);

    // ---- Calibration ----

    // How far above the feet each monster class is hovered (found once per class): a cast with the cursor on the monster
    // goes at it; one on the ground beside it goes where the cursor is.
    private readonly Dictionary<MonsterId, int> _aimHeights = [];
    private readonly Dictionary<MonsterId, int> _aimMisses = [];
    private static readonly ImmutableArray<int> AimHeights = [55, 35, 75, 20];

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
