using System.Collections.Frozen;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

/// <summary>Where each quest is fought: the hardest place it takes them to, and what a player calls what waits there.</summary>
public static class QuestPlaces
{
    private static readonly FrozenDictionary<QuestId, (AreaId Place, string Name)> Places = new Dictionary<QuestId, (AreaId, string)>
    {
        [QuestId.Act1SistersToTheSlaughter] = (AreaId.CatacombsLevel3, "Andariel"),
        [QuestId.Act2TheSummoner] = (AreaId.ArcaneSanctuary, "the Summoner"),
        [QuestId.Act2TheSevenTombs] = (AreaId.TalRashasTomb1, "Duriel"),
        [QuestId.Act3TheBlackenedTemple] = (AreaId.Travincal, "the High Council"),
        [QuestId.Act3TheGuardian] = (AreaId.DuranceOfHateLevel2, "Mephisto"),
        [QuestId.Act4TheFallenAngel] = (AreaId.PlainsOfDespair, "Izual"),
        [QuestId.Act4HellForge] = (AreaId.RiverOfFlame, "the Hellforge"),
        [QuestId.Act4TerrorsEnd] = (AreaId.ChaosSanctuary, "Diablo"),
        [QuestId.Act5SiegeOnHarrogath] = (AreaId.BloodyFoothills, "Shenk"),
        [QuestId.Act5RescueOnMountArreat] = (AreaId.FrigidHighlands, "the rescue of the soldiers"),
        [QuestId.Act5PrisonOfIce] = (AreaId.FrozenRiver, "Anya"),
        [QuestId.Act5BetrayalOfHarrogath] = (AreaId.HallsOfVaught, "Nihlathak"),
        [QuestId.Act5EveOfDestruction] = (AreaId.ThroneOfDestruction, "Baal"),
    }.ToFrozenDictionary();

    /// <summary>The hardest place of <paramref name="quest"/>, and who or what is there; null for a quest fought nowhere hard.</summary>
    public static (AreaId Place, string Name)? Of(QuestId quest) => Places.TryGetValue(quest, out var place) ? place : null;
}
