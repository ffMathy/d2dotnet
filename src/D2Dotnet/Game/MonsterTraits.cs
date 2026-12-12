namespace D2Dotnet.Game;

/// <summary>
/// A unique modifier of a monster: a row of monumod.txt, by its <c>id</c> (as <see cref="Monster.Mods"/> and
/// <see cref="Data.SuperUniqueInfo.Mods"/> hold them). Named after the row's <c>uniquemod</c> column.
/// </summary>
public enum MonsterMod
{
    /// <summary><c>none</c>: no modifier (ends the list in memory).</summary>
    None = 0,

    /// <summary><c>rndname</c>: a random name.</summary>
    RandomName = 1,

    /// <summary><c>hpmultiply</c>: more life.</summary>
    LifeMultiplied = 2,

    /// <summary><c>light</c>: a light radius.</summary>
    Light = 3,

    /// <summary><c>leveladd</c>: a higher level.</summary>
    LevelAdded = 4,

    /// <summary><c>strong</c>: Extra Strong.</summary>
    ExtraStrong = 5,

    /// <summary><c>fast</c>: Extra Fast.</summary>
    ExtraFast = 6,

    /// <summary><c>curse</c>: Cursed (casts Amplify Damage).</summary>
    Cursed = 7,

    /// <summary><c>resist</c>: Magic Resistant (+40 to fire, cold and lightning resistance).</summary>
    MagicResistant = 8,

    /// <summary><c>fire</c>: Fire Enchanted (+50 to fire resistance).</summary>
    FireEnchanted = 9,

    /// <summary><c>poisondead</c>: a poison cloud on death.</summary>
    PoisonOnDeath = 10,

    /// <summary><c>durieldead</c>: Duriel's death.</summary>
    DurielDeath = 11,

    /// <summary><c>bloodraven</c>: Blood Raven's.</summary>
    BloodRaven = 12,

    /// <summary><c>rage</c>: rage.</summary>
    Rage = 13,

    /// <summary><c>spcdamage</c>: special damage.</summary>
    SpecialDamage = 14,

    /// <summary><c>partydead</c>: the party's death.</summary>
    PartyDead = 15,

    /// <summary><c>champion</c>: a champion.</summary>
    Champion = 16,

    /// <summary><c>lightning</c>: Lightning Enchanted (+50 to lightning resistance; charged bolts when hit).</summary>
    LightningEnchanted = 17,

    /// <summary><c>cold</c>: Cold Enchanted (+50 to cold resistance).</summary>
    ColdEnchanted = 18,

    /// <summary><c>hireable</c>: a hireling.</summary>
    Hireable = 19,

    /// <summary><c>scarab</c>: the scarab beetles' charged bolts when hit.</summary>
    Scarab = 20,

    /// <summary><c>killself</c>: kills itself.</summary>
    KillSelf = 21,

    /// <summary><c>questcomplete</c>: completes a quest.</summary>
    QuestComplete = 22,

    /// <summary><c>poisonhit</c>: poisons when it hits.</summary>
    PoisonHit = 23,

    /// <summary><c>thief</c>: a thief (disabled in the table).</summary>
    Thief = 24,

    /// <summary><c>manahit</c>: Mana Burn.</summary>
    ManaBurn = 25,

    /// <summary><c>teleport</c>: Teleportation.</summary>
    Teleport = 26,

    /// <summary><c>spectralhit</c>: Spectral Hit.</summary>
    SpectralHit = 27,

    /// <summary><c>stoneskin</c>: Stone Skin.</summary>
    StoneSkin = 28,

    /// <summary><c>multishot</c>: Multiple Shots.</summary>
    MultipleShots = 29,

    /// <summary><c>aura</c>: Aura Enchanted.</summary>
    AuraEnchanted = 30,

    /// <summary><c>goboom</c>: explodes on death.</summary>
    GoBoom = 31,

    /// <summary><c>firespike_explode</c>: a fire spike explosion.</summary>
    FireSpikeExplode = 32,

    /// <summary><c>suicideminion_explode</c>: a suicide minion's explosion.</summary>
    SuicideMinionExplode = 33,

    /// <summary><c>ai_after_death</c>: acts after death.</summary>
    AiAfterDeath = 34,

    /// <summary><c>shatter_on_death</c>: shatters on death.</summary>
    ShatterOnDeath = 35,

    /// <summary><c>ghostly</c>: Ghostly.</summary>
    Ghostly = 36,

    /// <summary><c>fanatic</c>: Fanaticism.</summary>
    Fanatic = 37,

    /// <summary><c>possessed</c>: Possessed.</summary>
    Possessed = 38,

    /// <summary><c>berserk</c>: Berserker.</summary>
    Berserk = 39,

    /// <summary><c>worms_on_death</c>: worms on death.</summary>
    WormsOnDeath = 40,

    /// <summary><c>always_run_ai</c>: its AI always runs.</summary>
    AlwaysRunAi = 41,

    /// <summary><c>lightningdeath</c>: lightning on death.</summary>
    LightningDeath = 42,
}

/// <summary>What a monster does that a fighter must reckon with, from its class and its unique modifiers.</summary>
public static class MonsterTraits
{
    /// <summary>True when the monster carries the unique modifier (read from memory: any unique or champion).</summary>
    public static bool HasMod(this Monster monster, MonsterMod mod) => monster.Mods.Contains((int)mod);

    /// <summary>
    /// True when hitting the monster lets loose lightning: Lightning Enchanted, or a scarab beetle (the scarab modifier,
    /// or a beetle class: Dung Soldier, Sand Warrior, Scarab, Steel Weevil, Albino Roach).
    /// </summary>
    public static bool ShocksWhenHit(this Monster monster) =>
        monster.HasMod(MonsterMod.LightningEnchanted) || monster.HasMod(MonsterMod.Scarab)
        || monster.Class is MonsterId.DungSoldier or MonsterId.SandWarrior or MonsterId.Scarab or MonsterId.SteelWeevil
            or MonsterId.AlbinoRoach or MonsterId.Scarab2 or MonsterId.SteelWeevil2 or MonsterId.SteelWeevil3;
}
