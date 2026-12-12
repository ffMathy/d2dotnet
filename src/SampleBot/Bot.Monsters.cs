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

    // (Stage 69 of docs/architecture.md: _aimHeights, _aimMisses, AimHeights, AimHeightFor and Calibrate are the library's
    // GameWindowAim, moved verbatim; these forward to it while the quests call them.)

    /// <summary>
    /// The height above its feet to aim at the monster: the window's own with the hover held by the bot, else the one
    /// found to put it under the cursor (see <see cref="GameWindowAim.AimHeightFor"/>).
    /// </summary>
    public int AimHeightFor(Monster monster) => ScreenAim.AimHeightFor(monster);

    /// <summary>Checks the screen mapping on a nearby unit, and finds how far above a unit's feet to aim.</summary>
    public void Calibrate() => ScreenAim.Calibrate();
}
