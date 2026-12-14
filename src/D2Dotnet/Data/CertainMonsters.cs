using System.Collections.Frozen;
using System.Collections.Immutable;

namespace D2Dotnet.Data;

/// <summary>
/// Who stands in an area in every game: its super uniques (superuniques.txt's names, whose class, modifiers and guards are
/// there) and its act boss or quest bosses. The tables name them but not where they stand: the level's preset maps and
/// the game's own code place them (the seal bosses of the Chaos Sanctuary, Baal's waves), so the places are written down
/// here. Those who stand in a game only now and then, or only beside a quest's object, are in their area all the same.
/// </summary>
public static class CertainMonsters
{
    private static readonly FrozenDictionary<AreaId, ImmutableArray<string>> SuperUniques = new Dictionary<AreaId, ImmutableArray<string>>
    {
        [AreaId.DenOfEvil] = ["Corpsefire"],
        [AreaId.ColdPlains] = ["Bishibosh"],
        [AreaId.CaveLevel1] = ["Coldcrow"],
        [AreaId.StonyField] = ["Rakanishu"],
        [AreaId.DarkWood] = ["Treehead WoodFist"],
        [AreaId.Tristram] = ["Griswold"],
        [AreaId.TowerCellarLevel5] = ["The Countess"],
        [AreaId.Barracks] = ["The Smith"],
        [AreaId.JailLevel2] = ["Pitspawn Fouldog"],
        [AreaId.Cathedral] = ["Boneash"],
        [AreaId.SewersLevel3Act2] = ["Radament"],
        [AreaId.HallsOfTheDeadLevel3] = ["Bloodwitch the Wild"],
        [AreaId.ClawViperTempleLevel2] = ["Fangskin"],
        [AreaId.FarOasis] = ["Beetleburst"],
        [AreaId.MaggotLairLevel3] = ["Coldworm the Burrower"],
        [AreaId.LostCity] = ["Dark Elder"],
        [AreaId.PalaceCellarLevel3] = ["Fire Eye"],
        [AreaId.ArcaneSanctuary] = ["The Summoner"],
        [AreaId.SpiderCavern] = ["Web Mage the Burning"],
        [AreaId.FlayerJungle] = ["Stormtree"],
        [AreaId.FlayerDungeonLevel3] = ["Witch Doctor Endugu"],
        [AreaId.RuinedTemple] = ["Sarina the Battlemaid"],
        [AreaId.SewersLevel1Act3] = ["Icehawk Riftwing"],
        [AreaId.Travincal] = ["Ismail Vilehand", "Geleb Flamefinger", "Toorc Icefist"],
        [AreaId.DuranceOfHateLevel3] = ["Bremm Sparkfist", "Wyand Voidfinger", "Maffer Dragonhand"],
        [AreaId.RiverOfFlame] = ["The Feature Creep"],
        [AreaId.ChaosSanctuary] = ["Infector of Souls", "Lord De Seis", "Grand Vizier of Chaos"],
        [AreaId.BloodyFoothills] = ["Siege Boss", "Dac Farren"],
        [AreaId.FrigidHighlands] = ["Eyeback Unleashed", "Sharp Tooth Sayer", "Megaflow Rectifier"],
        [AreaId.ArreatPlateau] = ["Threash Socket"],
        [AreaId.GlacialTrail] = ["Bonesaw Breaker"],
        [AreaId.IcyCellar] = ["Snapchip Shatter"],
        [AreaId.FrozenRiver] = ["Frozenstein"],
        [AreaId.NihlathaksTemple] = ["Pindleskin"],
        [AreaId.HallsOfVaught] = ["Nihlathak Boss"],
        [AreaId.ThroneOfDestruction] = ["Baal Subject 1", "Baal Subject 2", "Baal Subject 3", "Baal Subject 4", "Baal Subject 5"],
    }.ToFrozenDictionary();

    private static readonly FrozenDictionary<AreaId, ImmutableArray<MonsterId>> Bosses = new Dictionary<AreaId, ImmutableArray<MonsterId>>
    {
        [AreaId.CatacombsLevel4] = [MonsterId.Andariel],
        [AreaId.DurielsLair] = [MonsterId.Duriel],
        [AreaId.DuranceOfHateLevel3] = [MonsterId.Mephisto],
        [AreaId.ChaosSanctuary] = [MonsterId.Diablo],
        [AreaId.WorldstoneChamber] = [MonsterId.BaalCrab],
    }.ToFrozenDictionary();

    // (The High Council's six to eleven before the temple of Kurast, and the other three with theirs round Mephisto's moat: who
    // meets one meets all. Those of the Chaos Sanctuary stand at a seal each, Baal's come one after the other.)
    private static readonly FrozenSet<AreaId> Together = new[] { AreaId.Travincal, AreaId.DuranceOfHateLevel3 }.ToFrozenSet();

    /// <summary>Whether the super uniques of the area stand in one place, so that they are one fight.</summary>
    /// <param name="area">The area.</param>
    public static bool StandTogether(AreaId area) => Together.Contains(area);

    /// <summary>The super uniques of the area, as superuniques.txt has them.</summary>
    /// <param name="data">The tables.</param>
    /// <param name="area">The area.</param>
    public static IEnumerable<SuperUniqueInfo> SuperUniquesOf(GameDatabase data, AreaId area)
    {
        ArgumentNullException.ThrowIfNull(data);
        return SuperUniques.TryGetValue(area, out var names) ? data.SuperUniques.Where(s => names.Contains(s.Code)) : [];
    }

    /// <summary>The act boss of the area.</summary>
    /// <param name="area">The area.</param>
    public static ImmutableArray<MonsterId> BossesOf(AreaId area) => Bosses.GetValueOrDefault(area, []);
}
