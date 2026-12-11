using System.Collections.Frozen;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // The town each town NPC stands in (not Cain or Tyrael, who stand in several): a forwarder to TownNpcs.
    private static readonly FrozenDictionary<MonsterId, AreaId> NpcTowns =
        TownNpcs.All.SelectMany(t => t.Residents.Select(n => (Npc: n, t.Town))).ToFrozenDictionary(t => t.Npc, t => t.Town);

    // The curses that multiply the damage she takes: the survival policy's table (stage 25: was a copy of it here).
    private static readonly IReadOnlySet<StateId> DangerousCurses = D2Dotnet.Automation.Survival.DefaultSurvivalPolicy.DangerousCurses;

    /// <summary>The levels where the act bosses wait.</summary>
    public static readonly FrozenSet<AreaId> BossLairs = FrozenSet.ToFrozenSet([AreaId.CatacombsLevel4, AreaId.DurielsLair, AreaId.DuranceOfHateLevel3,
        AreaId.ChaosSanctuary, AreaId.ThroneOfDestruction, AreaId.WorldstoneChamber]);

    /// <summary>
    /// The levels fought hit and run from her own standing portal (out through it when life runs low, back with the
    /// foes still hurt, since a level with no player in it stands still): the act bosses' lairs, and Travincal, where
    /// the High Council's fire killed her three times in a row at level 28.
    /// </summary>
    public static readonly FrozenSet<AreaId> HitAndRun = FrozenSet.ToFrozenSet([.. BossLairs, AreaId.Travincal]);

    /// <summary>The act bosses, whose fights the rejuvenation potions are kept for.</summary>
    public static readonly FrozenSet<MonsterId> ActBosses = FrozenSet.ToFrozenSet([MonsterId.Andariel, MonsterId.Duriel, MonsterId.Mephisto, MonsterId.Diablo, MonsterId.BaalCrab]);

    // The healer of each act's town: talking to them heals. A forwarder to TownNpcs.
    internal static readonly FrozenDictionary<AreaId, MonsterId> Healers = TownNpcs.All.ToFrozenDictionary(t => t.Town, t => t.Healer);
}
