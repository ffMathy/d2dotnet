using System.Collections.Frozen;
using System.Collections.ObjectModel;

namespace D2Dotnet.Data;

/// <summary>The NPCs of one act's town, by what each does for a player.</summary>
/// <param name="Town">The town.</param>
/// <param name="Act">The act the town is in.</param>
/// <param name="Healer">Talking to them heals: Akara, Fara, Ormus, Jamella, Malah.</param>
/// <param name="Smith">Who repairs: Charsi, Fara, Hratli, Halbu, Larzuk.</param>
/// <param name="Buyer">Who the SampleBot sells to: the smith, but Ormus in Kurast Docks and Jamella in the Pandemonium Fortress.</param>
/// <param name="Potions">The potion seller: Akara, Lysander, Ormus, Jamella, Malah.</param>
/// <param name="Scrolls">Who sells the tomes and scrolls (in Lut Gholein Drognan, not the potion seller).</param>
/// <param name="Keys">Who sells keys (in Kurast Docks Hratli, not the potion seller).</param>
/// <param name="Hireling">Who hires out mercenaries; none in the Pandemonium Fortress.</param>
/// <param name="Cain">Deckard Cain in this town (in the Rogue Encampment only once they are freed from Tristram).</param>
/// <param name="Gambler">Who gambles: Gheed, Elzix, Alkor, Jamella, Anya (<see cref="MonsterId.Drehya"/>).</param>
/// <param name="GearShops">
/// The vendors of weapons and armour: the smith, the potion seller (staves, wands and orbs: Akara, Ormus, Jamella),
/// Drognan (Lut Gholein's staves and orbs), and the gamblers' shops of plain gear (Elzix, Asheara, Anya: Anya only once freed,
/// <see cref="TownNpcs.TradesAfter"/>).
/// </param>
/// <param name="Residents">Every NPC who stands in this town and no other (not Cain or Tyrael, who stand in several).</param>
public sealed record TownNpcSet(
    AreaId Town,
    ActId Act,
    MonsterId Healer,
    MonsterId Smith,
    MonsterId Buyer,
    MonsterId Potions,
    MonsterId Scrolls,
    MonsterId Keys,
    MonsterId? Hireling,
    MonsterId Cain,
    MonsterId Gambler,
    IReadOnlyList<MonsterId> GearShops,
    IReadOnlyList<MonsterId> Residents)
{
    /// <summary>
    /// Who brings a dead mercenary back: the hireling, and Tyrael in the Pandemonium Fortress, who hires none out
    /// (https://maxroll.gg/d2/resources/mercenary).
    /// </summary>
    public MonsterId Reviver => Hireling ?? MonsterId.Tyrael2;
}

/// <summary>
/// Who is who in the five towns: the healer, smith, potion, scroll and key sellers, the hireling, Cain, the gambler,
/// the vendors of gear, everyone who stands there, and who gives each quest's reward.
/// </summary>
public static class TownNpcs
{
    /// <summary>
    /// The quest that must be done before <paramref name="hireling"/> hires out mercenaries: Kashya's rogues only after the
    /// Sisters' Burial Grounds (Blood Raven), which gives the first; null for the others
    /// (https://www.almarsguides.com/Computer/Games/Diablo2/Quests/Act1/2SistersBurialGrounds/index.cfm,
    /// https://strategywiki.org/wiki/Diablo_II/Sisters%27_Burial_Grounds).
    /// </summary>
    /// <param name="hireling">A town's hireling.</param>
    public static QuestId? HiresAfter(MonsterId hireling) => hireling == MonsterId.Kashya ? QuestId.Act1SistersBurialGrounds : null;

    /// <summary>The quest that must be done before <paramref name="vendor"/> stands in the town and trades: Anya's rescue, the Prison of Ice; null for the others.</summary>
    /// <param name="vendor">A town's vendor.</param>
    public static QuestId? TradesAfter(MonsterId vendor) => vendor == MonsterId.Drehya ? QuestId.Act5PrisonOfIce : null;

    /// <summary>The five towns' NPCs, in act order.</summary>
    public static IReadOnlyList<TownNpcSet> All { get; } =
    [
        new(AreaId.RogueEncampment, ActId.Act1,
            Healer: MonsterId.Akara, Smith: MonsterId.Charsi, Buyer: MonsterId.Charsi,
            Potions: MonsterId.Akara, Scrolls: MonsterId.Akara, Keys: MonsterId.Akara,
            Hireling: MonsterId.Kashya, Cain: MonsterId.DeckardCain5, Gambler: MonsterId.Gheed,
            GearShops: [MonsterId.Charsi, MonsterId.Akara],
            Residents: [MonsterId.Akara, MonsterId.Kashya, MonsterId.Charsi, MonsterId.Gheed, MonsterId.Warriv]),
        new(AreaId.LutGholein, ActId.Act2,
            Healer: MonsterId.Fara, Smith: MonsterId.Fara, Buyer: MonsterId.Fara,
            Potions: MonsterId.Lysander, Scrolls: MonsterId.Drognan, Keys: MonsterId.Lysander,
            Hireling: MonsterId.Greiz, Cain: MonsterId.DeckardCain2, Gambler: MonsterId.Elzix,
            GearShops: [MonsterId.Fara, MonsterId.Drognan, MonsterId.Elzix],
            Residents: [MonsterId.Fara, MonsterId.Drognan, MonsterId.Elzix, MonsterId.Lysander, MonsterId.Greiz, MonsterId.Jerhyn,
                MonsterId.Atma, MonsterId.Meshif, MonsterId.Warriv2]),
        new(AreaId.KurastDocks, ActId.Act3,
            Healer: MonsterId.Ormus, Smith: MonsterId.Hratli, Buyer: MonsterId.Ormus,
            Potions: MonsterId.Ormus, Scrolls: MonsterId.Ormus, Keys: MonsterId.Hratli,
            Hireling: MonsterId.Asheara, Cain: MonsterId.DeckardCain3, Gambler: MonsterId.Alkor,
            GearShops: [MonsterId.Hratli, MonsterId.Ormus, MonsterId.Asheara],
            Residents: [MonsterId.Hratli, MonsterId.Ormus, MonsterId.Asheara, MonsterId.Alkor, MonsterId.Meshif2, MonsterId.Natalya]),
        new(AreaId.PandemoniumFortress, ActId.Act4,
            Healer: MonsterId.Jamella, Smith: MonsterId.Halbu, Buyer: MonsterId.Jamella,
            Potions: MonsterId.Jamella, Scrolls: MonsterId.Jamella, Keys: MonsterId.Jamella,
            Hireling: null, Cain: MonsterId.DeckardCain4, Gambler: MonsterId.Jamella,
            GearShops: [MonsterId.Halbu, MonsterId.Jamella],
            Residents: [MonsterId.Jamella, MonsterId.Halbu]),
        new(AreaId.Harrogath, ActId.Act5,
            Healer: MonsterId.Malah, Smith: MonsterId.Larzuk, Buyer: MonsterId.Larzuk,
            Potions: MonsterId.Malah, Scrolls: MonsterId.Malah, Keys: MonsterId.Malah,
            Hireling: MonsterId.QualKehk, Cain: MonsterId.DeckardCain6, Gambler: MonsterId.Drehya,
            GearShops: [MonsterId.Larzuk, MonsterId.Malah, MonsterId.Drehya],
            Residents: [MonsterId.Larzuk, MonsterId.Malah, MonsterId.Drehya, MonsterId.QualKehk]),
    ];

    private static readonly FrozenDictionary<AreaId, TownNpcSet> ByTown = All.ToFrozenDictionary(t => t.Town);

    private static readonly FrozenDictionary<MonsterId, AreaId> TownByNpc =
        All.SelectMany(t => t.Residents.Select(n => (Npc: n, t.Town))).ToFrozenDictionary(t => t.Npc, t => t.Town);

    /// <summary>The NPCs of <paramref name="town"/>; null when it is not a town.</summary>
    public static TownNpcSet? Of(AreaId town) => ByTown.GetValueOrDefault(town);

    /// <summary>The town <paramref name="npc"/> stands in; null for Cain and Tyrael, who stand in several, and for anyone else.</summary>
    public static AreaId? NpcTown(MonsterId npc) => TownByNpc.TryGetValue(npc, out var town) ? town : null;

    /// <summary>Deckard Cain, one in each act's town once they are freed (and <see cref="MonsterId.DeckardCain"/> in Tristram).</summary>
    public static IReadOnlySet<MonsterId> DeckardCains { get; } = new[]
    {
        MonsterId.DeckardCain, MonsterId.DeckardCain2, MonsterId.DeckardCain3, MonsterId.DeckardCain4, MonsterId.DeckardCain5,
        MonsterId.DeckardCain6,
    }.ToFrozenSet();

    /// <summary>Who gives each quest's reward, in quest order (act by act).</summary>
    public static IReadOnlyDictionary<QuestId, MonsterId> RewardGivers { get; } = new ReadOnlyDictionary<QuestId, MonsterId>(new Dictionary<QuestId, MonsterId>
    {
        [QuestId.Act1DenOfEvil] = MonsterId.Akara, [QuestId.Act1SistersBurialGrounds] = MonsterId.Kashya,
        [QuestId.Act1ToolsOfTheTrade] = MonsterId.Charsi, [QuestId.Act1TheSearchForCain] = MonsterId.Akara,
        [QuestId.Act1TheForgottenTower] = MonsterId.Akara, [QuestId.Act1SistersToTheSlaughter] = MonsterId.Warriv,
        [QuestId.Act2RadamentsLair] = MonsterId.Atma, [QuestId.Act2TheHoradricStaff] = MonsterId.DeckardCain2,
        [QuestId.Act2TaintedSun] = MonsterId.Drognan, [QuestId.Act2ArcaneSanctuary] = MonsterId.Drognan,
        [QuestId.Act2TheSummoner] = MonsterId.Drognan, [QuestId.Act2TheSevenTombs] = MonsterId.Jerhyn,
        [QuestId.Act3LamEsensTome] = MonsterId.Alkor, [QuestId.Act3KhalimsWill] = MonsterId.DeckardCain3,
        [QuestId.Act3BladeOfTheOldReligion] = MonsterId.Ormus, [QuestId.Act3TheGoldenBird] = MonsterId.Alkor,
        [QuestId.Act3TheBlackenedTemple] = MonsterId.DeckardCain3, [QuestId.Act3TheGuardian] = MonsterId.DeckardCain3,
        [QuestId.Act4TheFallenAngel] = MonsterId.Tyrael2, [QuestId.Act4HellForge] = MonsterId.DeckardCain4,
        [QuestId.Act5SiegeOnHarrogath] = MonsterId.Larzuk, [QuestId.Act5RescueOnMountArreat] = MonsterId.QualKehk,
        [QuestId.Act5PrisonOfIce] = MonsterId.Malah, [QuestId.Act5BetrayalOfHarrogath] = MonsterId.Drehya,
    });

    /// <summary>
    /// Who gambles in <paramref name="town"/> now: its <see cref="TownNpcSet.Gambler"/>, but in Harrogath Nihlathak until Anya is
    /// freed (<paramref name="prisonOfIceDone"/>), when the character takes over their trade and they are gone (the Diablo wiki's Prison of Ice;
    /// Fextralife's Anya; wikiwiki.jp's Gamble: "Anya takes over Nihlathak's gamble at the end of A5Q3"). Null when it is no town.
    /// </summary>
    public static MonsterId? GamblerIn(AreaId town, bool prisonOfIceDone) =>
        Of(town) is not { } npcs ? null : npcs.Gambler == MonsterId.Drehya && !prisonOfIceDone ? MonsterId.NihlathakTown : npcs.Gambler;

    /// <summary>The quests whose reward <paramref name="town"/>'s NPCs give (the town's act's), in quest order.</summary>
    public static IEnumerable<QuestId> RewardsGivenIn(AreaId town) =>
        Of(town) is { } npcs ? RewardGivers.Keys.Where(q => q.Act() == npcs.Act) : [];
}
