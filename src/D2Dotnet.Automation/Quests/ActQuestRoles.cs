using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Quests.Act4;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

// Stage 69 (step 16) of the architecture's migration: what the acts' quests borrowed from the SampleBot's bot through the
// ILegacyActQuests seam beyond the quests' services, now the roles that do it, handed to the QuestServices together (as
// WalkerRoles are to the walk and TownPortalRoles to the town portals). Each of the seam's members is a one-line member
// of QuestServices by the same name over its role.

/// <summary>
/// The roles the acts' quests ask beyond the steps every quest shares: the act's map, the game's data, their profile, the
/// waypoints on record, a new game, the cinematics, the NPC's menu, the keys, the quest log pictured, the anvil, a fight
/// by its monster, their town portal, the panels, the cursor and their mana.
/// </summary>
public sealed class ActQuestRoles
{
    /// <summary>The roles the acts' quests ask.</summary>
    /// <param name="data">The game's data (was the seam's Data).</param>
    /// <param name="act">The act's map: its difficulty and which act it is (was the seam's Difficulty and CurrentAct).</param>
    /// <param name="profile">The profile the character plays with (the game scope's, else their class's: the CurrentGame's Profile).</param>
    /// <param name="monsters">The enemies about a spot (was the seam's Enemies).</param>
    /// <param name="ground">The open ground nearest a spot (the WorldGrid's).</param>
    /// <param name="waypoints">The waypoints on record and the acts the character has been in (the WaypointRegistry's).</param>
    /// <param name="newGames">A new game started (the GameSessionManager's).</param>
    /// <param name="cinematics">The cinematics skipped.</param>
    /// <param name="menu">A row of an NPC's menu picked (the ShopService's).</param>
    /// <param name="dialog">An NPC's dialog closed (the NpcInteractor's).</param>
    /// <param name="input">The keys.</param>
    /// <param name="inputs">The inputs sent so far.</param>
    /// <param name="questLog">The quest log pictured.</param>
    /// <param name="anvil">An item handed to a reward giver's anvil (the QuestWeapons').</param>
    /// <param name="monsterFight">One monster fought by its unit (the FightEngine's).</param>
    /// <param name="portal">Their town portal opened where the character stands, and taken back (the TownPortalService's).</param>
    /// <param name="panels">The inventory, the panels closed and the panel an object opens to take an item.</param>
    /// <param name="cursor">The item held on the cursor put down (the InventoryKeeper's).</param>
    /// <param name="mana">Their mana topped up (the FieldUpkeep's).</param>
    public ActQuestRoles(GameDatabase data, IActMap act, Func<CharacterProfile> profile, MonsterQueries monsters, IWalkableGround ground,
        IWaypointRegistry waypoints, INewGames newGames, ICinematics cinematics, INpcMenu menu, INpcDialogOpener dialog, IGameInput input,
        InputStats inputs, IQuestLogProof questLog, IRewardAnvil anvil, IMonsterFight monsterFight, ITownPortalHere portal, IQuestPanels panels,
        ICursorClearer cursor, IManaTopUp mana)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(waypoints);
        ArgumentNullException.ThrowIfNull(newGames);
        ArgumentNullException.ThrowIfNull(cinematics);
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(questLog);
        ArgumentNullException.ThrowIfNull(anvil);
        ArgumentNullException.ThrowIfNull(monsterFight);
        ArgumentNullException.ThrowIfNull(portal);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(mana);
        (Data, Act, Profile, Monsters, Ground, Waypoints, NewGames, Cinematics) = (data, act, profile, monsters, ground, waypoints, newGames, cinematics);
        (Menu, Dialog, Input, Inputs, QuestLog, Anvil, MonsterFight) = (menu, dialog, input, inputs, questLog, anvil, monsterFight);
        (Portal, Panels, Cursor, Mana) = (portal, panels, cursor, mana);
    }

    /// <summary>The game's data.</summary>
    public GameDatabase Data { get; }

    /// <summary>The act's map: its difficulty and which act it is.</summary>
    public IActMap Act { get; }

    /// <summary>The profile the character plays with.</summary>
    public Func<CharacterProfile> Profile { get; }

    /// <summary>The enemies about a spot.</summary>
    public MonsterQueries Monsters { get; }

    /// <summary>The open ground nearest a spot.</summary>
    public IWalkableGround Ground { get; }

    /// <summary>The waypoints on record and the acts the character has been in.</summary>
    public IWaypointRegistry Waypoints { get; }

    /// <summary>A new game started.</summary>
    public INewGames NewGames { get; }

    /// <summary>The cinematics skipped.</summary>
    public ICinematics Cinematics { get; }

    /// <summary>A row of an NPC's menu picked.</summary>
    public INpcMenu Menu { get; }

    /// <summary>An NPC's dialog closed.</summary>
    public INpcDialogOpener Dialog { get; }

    /// <summary>The keys.</summary>
    public IGameInput Input { get; }

    /// <summary>The inputs sent so far.</summary>
    public InputStats Inputs { get; }

    /// <summary>The quest log pictured.</summary>
    public IQuestLogProof QuestLog { get; }

    /// <summary>An item handed to a reward giver's anvil.</summary>
    public IRewardAnvil Anvil { get; }

    /// <summary>The base Larzuk's sockets are for; null: their reward is left waiting.</summary>
    public ISocketBases? SocketBases { get; init; }

    /// <summary>The item Charsi's imbue is for; null: any plain one the character can wear.</summary>
    public IImbueBases? ImbueBases { get; init; }

    /// <summary>What the field is played for (a level fought clear, not crossed); null: not said.</summary>
    public FieldMode? Field { get; init; }

    /// <summary>What is known of their mercenary: told when a quest cannot do without them, so that the town brings them back (null: not told).</summary>
    public D2Dotnet.Automation.Town.MercenaryState? Mercenary { get; init; }

    /// <summary>
    /// Their town portal opened where the character stands, at once and whoever is beside them: for what a portal ends by opening, as it turns the Ancients to stone
    /// (<see cref="Town.TownPortalService.OpenPortalAtOnceAsync"/>); null: opened as any other, clear of them first.
    /// </summary>
    public Func<CancellationToken, Task<bool>>? PortalAtOnce { get; init; }

    /// <summary>Why the character goes to town for their dead mercenary before a hard fight; null when they live, or it is not paid for (null: never asked).</summary>
    public Func<string?>? BringBackMercenary { get; init; }

    /// <summary>The same where only the mercenary can win the fight under way, however lately they were brought back; null when they live, or it is not paid for (null: never asked).</summary>
    public Func<string?>? BringBackMercenaryNow { get; init; }

    /// <summary>Has the mercenary taken home before they die until what it returns is disposed (null: never).</summary>
    public Func<IDisposable>? SavingMercenary { get; init; }

    /// <summary>Told before the town visit that comes before a boss, with the level it is in where that is known, so that a dead mercenary is brought back there (null: not told).</summary>
    public Action<AreaId?>? BossNext { get; init; }

    /// <summary>What is done of the Chaos Sanctuary in this game.</summary>
    public ChaosSanctuaryProgress Sanctuary { get; init; } = new();

    /// <summary>What their attacks cost (null: not known, and only their mana's share is looked at before a boss).</summary>
    public Combat.SkillMana? Costs { get; init; }

    /// <summary>Whether their fights killed one of a kind in an area in this game (<see cref="World.TargetBlacklist.WasKilled(AreaId, MonsterId)"/>).</summary>
    public Func<AreaId, MonsterId, bool> KilledHere { get; init; } = static (_, _) => false;

    /// <summary>Whether their fights killed the super unique of a row in this game (<see cref="World.TargetBlacklist.WasKilled(int)"/>).</summary>
    public Func<int, bool> SuperUniqueKilled { get; init; } = static _ => false;

    /// <summary>How many cells wide and high an item is, by the game's tables; null: not known.</summary>
    public Func<ItemId, (int Width, int Height)?> SizeOf { get; init; } = static _ => null;

    /// <summary>
    /// The kinds of monsters every game places in an area that the character cannot kill as they are now
    /// (<see cref="IThreatAssessment.CannotKillIn"/>): a level to be emptied is put off meanwhile.
    /// </summary>
    public Func<AreaId, IReadOnlyList<MonsterId>> CannotKillIn { get; init; } = static _ => [];

    /// <summary>
    /// Whether the character cannot kill the super unique of that name an area always holds, as they are now
    /// (<see cref="IThreatAssessment.CannotKillBoss"/>): its quest is put off meanwhile.
    /// </summary>
    public Func<AreaId, string, bool> CannotKillBoss { get; init; } = static (_, _) => false;

    /// <summary>What the character cannot hurt left to their mercenary (null: nothing is).</summary>
    public Combat.MercenaryBossFight? ByMercenary { get; init; }

    /// <summary>What nothing else of the character's hurts killed with the blasts of the dead (null: nothing is).</summary>
    public Combat.BlastBossFight? ByTheDead { get; init; }

    /// <summary>What still stands about an object that calls a boss led off it before it is opened (null: opened among them).</summary>
    public Combat.LeadOff? LeadOff { get; init; }

    /// <summary>The way to a spot run past what stands about, in a level that is run through; null: every way is fought for.</summary>
    public Navigation.RunPast? Past { get; init; }

    /// <summary>What a moment beside an object with monsters about it would cost (null: not known, they are led off it or fought).</summary>
    public Combat.Engagement? Engagement { get; init; }

    /// <summary>How long the character needs to kill a monster at the resistances it has here (<see cref="ThreatAssessment.SecondsToKill"/>); null: not told.</summary>
    public Func<MainPlayer, Monster, double>? SecondsToKill { get; init; }

    /// <summary>Whether a trip to town would bring more mana potions than are carried (<see cref="Town.RestockService.HasRoomForMana"/>); null: it would.</summary>
    public Func<bool>? TownHasMana { get; init; }

    /// <summary>The boss's drop still to be picked up in this game.</summary>
    public OwedLoot Owed { get; init; } = new();

    /// <summary>The commands' bus: room made in the inventory before a reward falls (<see cref="Items.MakeRoom"/>); null: none is made.</summary>
    public Wolverine.IMessageBus? Bus { get; init; }

    /// <summary>Their area skill laid ahead where monsters will come out; null without one.</summary>
    public D2Dotnet.Automation.Combat.AreaPrecast? Precast { get; init; }

    /// <summary>Whether a monster heals back so much of what the character takes off it that it hardly dies (null: never asked).</summary>
    public Func<MainPlayer, Monster, bool>? HealsItBack { get; init; }

    /// <summary>What a fight with these takes of the character by what their kinds took before, in points of life (<see cref="FoughtKinds.Expected"/>); null: not known.</summary>
    public Func<IEnumerable<Monster>, double>? ExpectedToTake { get; init; }

    /// <summary>Whether a corpse lies among the monsters about that the character would blow up now (<see cref="CorpseExplosionFollowUp.HasOne"/>); null without the skill.</summary>
    public Func<MainPlayer, bool>? BlastReady { get; init; }

    /// <summary>Their buffs and the aura for where the character stands put on, while the character stands and waits (where no walk does it); null without one.</summary>
    public Func<CancellationToken, Task>? ReadyToFight { get; init; }

    /// <summary>Their belt refilled from their bag while the character stands and waits (where no walk refills it); null without one.</summary>
    public D2Dotnet.Automation.Survival.IBeltRefill? Belt { get; init; }

    /// <summary>The ground a fight holds (the moat's far side): the one the fight's tactics ask.</summary>
    public D2Dotnet.Automation.Combat.HeldGround Held { get; init; } = new();

    /// <summary>Where the dead lie that the character could blow up (a Necromancer's); none without the skill.</summary>
    public Func<D2Dotnet.Game.MainPlayer, IReadOnlyList<Point>> CorpsesReady { get; init; } = static _ => [];

    /// <summary>What the panel says the character is doing, for a quest's own waits (no walk or fight to say it); null without one.</summary>
    public D2Dotnet.Automation.Diagnostics.IActivityReporter? Reporter { get; init; }

    /// <summary>The rewards that wait in the other difficulties; null: they are not told.</summary>
    public WaitingRewards? Rewards { get; init; }

    /// <summary>The level their town portal stands in, open to go back through (<see cref="Town.PortalTracker.Area"/>); null: none stands.</summary>
    public Func<AreaId?> PortalTo { get; init; } = static () => null;

    /// <summary>Drinks a potion of a kind from the belt, asked before a fight and not in it: false with none there (<see cref="Survival.PotionDrinker.DrinkAsync"/>); null: nothing is drunk ahead.</summary>
    public Func<PotionType, CancellationToken, Task<bool>>? Drink { get; init; }

    /// <summary>Told each level whose way leads past a boss that a new game brings back (<see cref="Town.PortalTracker.BehindABoss"/>); null: nobody is.</summary>
    public Action<AreaId>? BehindABoss { get; init; }

    /// <summary>One monster fought by its unit.</summary>
    public IMonsterFight MonsterFight { get; }

    /// <summary>Their town portal opened where the character stands, and taken back.</summary>
    public ITownPortalHere Portal { get; }

    /// <summary>The inventory, the panels closed and the panel an object opens to take an item.</summary>
    public IQuestPanels Panels { get; }

    /// <summary>The item held on the cursor put down.</summary>
    public ICursorClearer Cursor { get; }

    /// <summary>Their mana topped up.</summary>
    public IManaTopUp Mana { get; }
}
