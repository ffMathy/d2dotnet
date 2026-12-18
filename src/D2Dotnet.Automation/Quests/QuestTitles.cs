using System.Collections.Frozen;

namespace D2Dotnet.Automation.Quests;

// Stage 53 of the architecture's migration (.claude/rules/roles-and-registration.md: an activity's Title is "what it is, as a player says it"): the quests'
// names as the game's quest log shows them, for the panel. The log keeps the ids (QuestActivity.LogName).

/// <summary>The quests' names as a player says them ("Sisters' Burial Grounds").</summary>
public static class QuestTitles
{
    private static readonly FrozenDictionary<QuestId, string> Names = new Dictionary<QuestId, string>
    {
        [QuestId.Act1DenOfEvil] = "Den of Evil",
        [QuestId.Act1SistersBurialGrounds] = "Sisters' Burial Grounds",
        [QuestId.Act1ToolsOfTheTrade] = "Tools of the Trade",
        [QuestId.Act1TheSearchForCain] = "The Search for Cain",
        [QuestId.Act1TheForgottenTower] = "The Forgotten Tower",
        [QuestId.Act1SistersToTheSlaughter] = "Sisters to the Slaughter",
        [QuestId.Act2RadamentsLair] = "Radament's Lair",
        [QuestId.Act2TheHoradricStaff] = "The Horadric Staff",
        [QuestId.Act2TaintedSun] = "Tainted Sun",
        [QuestId.Act2ArcaneSanctuary] = "Arcane Sanctuary",
        [QuestId.Act2TheSummoner] = "The Summoner",
        [QuestId.Act2TheSevenTombs] = "The Seven Tombs",
        [QuestId.Act3LamEsensTome] = "Lam Esen's Tome",
        [QuestId.Act3KhalimsWill] = "Khalim's Will",
        [QuestId.Act3BladeOfTheOldReligion] = "Blade of the Old Religion",
        [QuestId.Act3TheGoldenBird] = "The Golden Bird",
        [QuestId.Act3TheBlackenedTemple] = "The Blackened Temple",
        [QuestId.Act3TheGuardian] = "The Guardian",
        [QuestId.Act4TheFallenAngel] = "The Fallen Angel",
        [QuestId.Act4HellForge] = "Hell's Forge",
        [QuestId.Act4TerrorsEnd] = "Terror's End",
        [QuestId.Act5SiegeOnHarrogath] = "Siege on Harrogath",
        [QuestId.Act5RescueOnMountArreat] = "Rescue on Mount Arreat",
        [QuestId.Act5PrisonOfIce] = "Prison of Ice",
        [QuestId.Act5BetrayalOfHarrogath] = "Betrayal of Harrogath",
        [QuestId.Act5RiteOfPassage] = "Rite of Passage",
        [QuestId.Act5EveOfDestruction] = "Eve of Destruction",
    }.ToFrozenDictionary();

    /// <summary>The name of <paramref name="quest"/> as the quest log shows it (its id for one not named here).</summary>
    public static string Of(QuestId quest) => Names.TryGetValue(quest, out var name) ? name : quest.ToString();
}
