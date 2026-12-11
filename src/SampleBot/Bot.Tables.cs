using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // The town each town NPC stands in (not Cain or Tyrael, who stand in several).
    private static readonly Dictionary<MonsterId, AreaId> NpcTowns = new[]
    {
        (AreaId.RogueEncampment, new[] { MonsterId.Akara, MonsterId.Kashya, MonsterId.Charsi, MonsterId.Gheed, MonsterId.Warriv }),
        (AreaId.LutGholein, [MonsterId.Fara, MonsterId.Drognan, MonsterId.Elzix, MonsterId.Lysander, MonsterId.Greiz, MonsterId.Jerhyn, MonsterId.Atma, MonsterId.Meshif, MonsterId.Warriv2]),
        (AreaId.KurastDocks, [MonsterId.Hratli, MonsterId.Ormus, MonsterId.Asheara, MonsterId.Alkor, MonsterId.Meshif2, MonsterId.Natalya]),
        (AreaId.PandemoniumFortress, [MonsterId.Jamella, MonsterId.Halbu]),
        (AreaId.Harrogath, [MonsterId.Larzuk, MonsterId.Malah, MonsterId.Drehya, MonsterId.QualKehk]),
    }.SelectMany(t => t.Item2.Select(n => (Npc: n, Town: t.Item1))).ToDictionary(t => t.Npc, t => t.Town);

    private static readonly HashSet<StateId> DangerousCurses = [StateId.LowerResist, StateId.AmplifyDamage, StateId.Decrepify];

    /// <summary>The levels where the act bosses wait.</summary>
    public static readonly HashSet<AreaId> BossLairs = [AreaId.CatacombsLevel4, AreaId.DurielsLair, AreaId.DuranceOfHateLevel3,
        AreaId.ChaosSanctuary, AreaId.ThroneOfDestruction, AreaId.WorldstoneChamber];

    /// <summary>
    /// The levels fought hit and run from her own standing portal (out through it when life runs low, back with the
    /// foes still hurt, since a level with no player in it stands still): the act bosses' lairs, and Travincal, where
    /// the High Council's fire killed her three times in a row at level 28.
    /// </summary>
    public static readonly HashSet<AreaId> HitAndRun = [.. BossLairs, AreaId.Travincal];

    /// <summary>The act bosses, whose fights the rejuvenation potions are kept for.</summary>
    public static readonly HashSet<MonsterId> ActBosses = [MonsterId.Andariel, MonsterId.Duriel, MonsterId.Mephisto, MonsterId.Diablo, MonsterId.BaalCrab];

    // The healer of each act's town: talking to them heals.
    internal static readonly Dictionary<AreaId, MonsterId> Healers = new()
    {
        [AreaId.RogueEncampment] = MonsterId.Akara,
        [AreaId.LutGholein] = MonsterId.Fara,
        [AreaId.KurastDocks] = MonsterId.Ormus,
        [AreaId.PandemoniumFortress] = MonsterId.Jamella,
        [AreaId.Harrogath] = MonsterId.Malah,
    };
}
