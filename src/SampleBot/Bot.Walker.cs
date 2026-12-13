using D2Dotnet;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Navigation;

// Stage 30 of docs/architecture.md: the walk is the library's. WalkTo and WalkToCore are its Walker (Bot.Walk.cs's
// WalkTo forwards), the walk's state a WalkSession made per call (was _walkTarget, _walkPath and _walkingToName), the
// chores at each step its interjections (OncomingThreat, Loot, ShrineAndChest, BeltRefill), run in the same order by an
// InterjectionRunner that never starts one while it runs (was _usingObject); the hit noted on the way is the walker's
// (was _hitWhileWalking). (Stage 31: the doors and the way out of a stall are the DoorService's and the StuckChain's,
// Bot.Navigation.cs.)
// Stage 69 (step 11): the ILegacyWalk seam, which Bot implemented here, is retired. The walk and its interjections take
// the roles it forwarded to (WalkerRoles): the SpotDescriber (Spots), the InventoryKeeper's cursor, the LevelExplorer
// (through Lazy), the WalkState, the movement (through Lazy, for the teleport's rule, now the Walker's TeleportTravel),
// the TargetBlacklist, the ThreatTracker, the AreaClearer (through Lazy), the Meteor (through Lazy), the LootCollector
// and the ShrineUser (through Lazy) and the BeltRefiller. The interjections in their order, as before: the oncoming
// threat, the buffs, the pick-up, the chests and shrines, the belt. The walker stays hand-built: its DoorService takes
// ILegacyNavigation until step 12. (Step 12: the seam is retired, but the walker stays hand-built: its pick-up, its chests
// and its explorer's town trips take ILegacyInteraction until step 13, and its movement and fight the town portal.)
// (Step 13: ILegacyInteraction and ILegacyTownPortal are retired; the walker stays hand-built all the same: its pick-up,
// its chests and its town trips take it and the town portal, whose service takes the retreat, the movement and the caster,
// still hand-built.)
internal sealed partial class Bot
{
    private Walker? _walker;

    /// <summary>The walk along the level's paths, with its chores at each step.</summary>
    public Walker Walker => _walker ??= new Walker(PlayerRead, MonsterQueries, PanelCloser, reader, Clock, BotDiagnostics.Reporter, TeleportPaths, Teleporting, Walking,
        new InterjectionRunner([
            new OncomingThreatInterjection(PlayerRead, MonsterQueries, Threats, Blacklist, WalkState, new Lazy<INearbyFight>(() => Clearer), Clock,
                new BotLogger<OncomingThreatInterjection>()),
            new BuffInterjection(Buffs, Summons, PlayerRead, Clock, new BotLogger<BuffInterjection>()),
            new LootInterjection(new Lazy<D2Dotnet.Automation.Interaction.INearbyLoot>(() => Loot), BotDiagnostics.Reporter, Clock, new BotLogger<LootInterjection>()),
            new ShrineAndChestInterjection(new Lazy<D2Dotnet.Automation.Interaction.INearbyObjects>(() => Shrines), BotDiagnostics.Reporter, Clock,
                new BotLogger<ShrineAndChestInterjection>()),
            new BeltRefillInterjection(BeltRefiller, BotDiagnostics.Reporter, Clock, new BotLogger<BeltRefillInterjection>()),
        ]),
        Doors, StuckHandlers(),
        new WalkerRoles(Spots, InventoryKeeper, new Lazy<LevelExplorer>(() => Explorer), WalkState, new Lazy<D2Dotnet.Automation.Movement.IMovement>(() => Movement),
            Blacklist, Threats, new Lazy<INearbyFight>(() => Clearer), new Lazy<IPackOpener>(() => PackOpener), FieldMode),
        new BotLogger<Walker>(), Blinks);
}
