# 5. Strategy interfaces

> The blocks of this section are the first sketch, kept for why each role is there. The code and its API reference (the site,
> or the interfaces' own remarks) are what is true now: members changed as the code moved in. The roles sketched here that did
> not become an interface (one implementation each, principle 6) are:
>
> | Sketched | Now |
> |----------|-----|
> | `IBuildStrategy` | `CharacterBuild` (the plan) and `PointSpender`, behind `IPointSpender` |
> | `IMercenaryPolicy` | `MercenaryService`, over the profile's `MercenaryPlan` |
> | `IKeepPolicy` | `KeepPolicy` |
> | `ISellRule` | `SellPolicy` |
> | `IRunewordPlanner` | `RunewordPlanner` |
> | `IRetreatPolicy` | `Retreat` and `RetreatOptions` |
> | `IDeathPolicy` | `DeathRecovery` |
> | `IEngagementPolicy` | the `Walker`: nothing on the way is fought while she has the mana to teleport, else the interjections |
> | `IRewardPolicy` | `RewardsActivity` |
> | `IWorldGrid` | `WorldGrid`, behind `IPlayerGrid` and `IWalkableGround` |

**The wish list.** `IWishList` (`WishList`) is the one answer to "does she want this, and why": it asks the plans there are
(gear, runewords, cube, imbue, restock, former gear) and adds none. Whatever picks up, stashes, swaps, sells, drops, cubes or
buys asks it, and `WantedGuard` stands before the two clicks an item is lost by (the shop's and the ground's), refusing one
that is wanted. A test fails when another file clicks there.

**Bag and stash.** `Items/Packing` is pure: `GridPacker` puts an item where the most of what she finds still fits after it,
tried over the same runs of finds in the sizes she really finds (`find-sizes.csv`), and finds the fewest moves that make room,
each into cells free at that moment. `ItemMover` clicks them. `StashService` fills every page of the stash before it lays one
out anew, and lays every page out anew before what neither the wish list nor `IOutfits.Keeps` wants makes way for a better find. A town visit
leaves her with charms, the cube, the tomes and keys, the potions of the restock plan and what a quest's reward waits for.

**Crafted items, the Horadric Cube's orange ones** (14 December 2026, the user's wish): for whoever plays and the mercenary.
- *The tables* (`D2Dotnet.Data.CraftRecipes`, `AffixTables`): the recipes of cubemain.txt, and what they roll from
  magicprefix.txt and magicsuffix.txt: item level half hers and half the base's, one to four affixes by it, three of a side at
  most, the level asked the highest affix's with 10 and 3 for each.
- *What is worth making* (`CraftPlanner`): every recipe she has a rune to spare for (beside the runewords aimed at and their
  sockets') rolled in every base she or he can wear, each roll asked of the outfits (`OutfitPlanner.Trial`),
  what the base itself would add taken off. Worth it from 4 points a craft on average. Asked in town, worked out on a thread
  beside her play (the last answer counts until then, and nothing is crafted by an old one); a fixed number of rolls of fixed
  seeds, so the machine's load changes nothing; kept until her level, points or best outfit, the mercenary's, or what gear is
  worth to them changes. Any kind of base worth it is taken, so one in hand is
  not left for a better one to come, unless it would use up the only rune or gem and the better kind adds 4 points more. The base's item level is not read: the least of the difficulty counts.
- *The ingredients* are on the wish list (`WishKind.Craft`): one base a recipe, three jewels, and the gem's colour combined up to
  one perfect one (`CubeUpgrades`; the chipped and plain ones stay the rejuvenations'). A shop's magic item is bought only as the
  last thing missing. Nothing is gambled: no code for the gambling screen, and an amulet costs more than a visit's budget.
- *The craft* (`ItemCrafter`, the town task CraftItems after the runewords): these very items in the cube (`IItemTransmuter`),
  then worn, kept or sold as any other; a crafted item counts as a rare one in the pick-up, the sale and the identifying.

Sources: the game's tables, https://maxroll.gg/d2/items/crafted-items, https://diablobytes.com/d2-resurrected/guides/crafting-guide,
https://www.invenglobal.com/articles/15220, https://d2r-lootgoblin.com/Guides/HoradricArts. Deferred live check: the log's "Crafts
worth making", "Crafting ..." and "Crafted: ..." lines, each against a screenshot.

**What defence is worth** (`DefenseNeeds`, in the score every outfit, buy and craft is judged by): the share of the blows of
the act's monsters that miss by it, of the wearer's life, by the game's chance to hit (`HitChance`: their attack rating and
level against the wearer's defence and level; spells always land). For her by her class's style (swings reach one who casts
from afar half as often), her level and her life without gear; for a mercenary by his own life, defence and shots
(`Hirelings`, hireling.txt) at his level. It is weighed over the whole outfit, as the resistances are, as each point saves
less than the one before. Sources: https://maxroll.gg/d2/resources/hit-chance-mechanics, https://www.purediablo.com/?p=1133.

**What the game will not let on** (`RefusedGear`): what the affixes of a magic, rare or crafted item are known to ask counts
as its required level (`ItemNames.RequiredLevel`); a piece refused all the same is not tried again, in later games neither,
until the one who tried it has gained a level (by `Fingerprint`, per character, kept across restarts).

Conventions for every role:

- One context parameter per method (`FightContext`, `MoveContext`, `TownContext`...), so a parameter can be added
  later without breaking implementations. The context exposes `State` (`IGameState`), `Profile`, `Clock` and
  `Events`.
- Async members return `Task`/`ValueTask` and take `CancellationToken cancellationToken = default` last.
  CPU-only decisions (pathing, scoring, choosing) are synchronous.
- Lifetimes: roles are **singletons of the game's provider**. One that reads the profile asks `CurrentGame` for it each time,
  and what one keeps for a game is cleared by an `IGameLifecycleHandler` (section 7.3).
- Several implementations are an `IEnumerable<T>` with an `Order`, or a `CanUse`/`Score` pair. Keyed services are
  used only to look up presets by `CharacterClass`, never with `KeyedService.AnyKey` (it throws on .NET 10).
- Public interfaces are frozen with PublicApiAnalyzers. A shipped interface never gains a member; a new capability
  is a new interface.

## 5.1 L1 World

```csharp
/// <summary>Reads the running game. Pure: no input, no throwing on game events, no screenshots.</summary>
/// <remarks>Caches one snapshot per <see cref="Generation"/>. The generation moves on every input sent and on every
/// clock wait, so a read after a click or a pause is always fresh.</remarks>
public interface IGameState
{
    long Generation { get; }
    GameSnapshot Snapshot { get; }
    MainPlayer Player { get; }
    IReadOnlyList<Monster> Monsters { get; }
    Inventory Inventory { get; }
    IReadOnlyList<GameObject> Objects { get; }
    QuestLog Quests { get; }
    OpenMenus Menus { get; }
    /// <summary>Drops the cache; the next read goes to memory.</summary>
    void Invalidate();
}

/// <summary>The reactions that run at a safe point: today the body of Bot.Player() besides the read.</summary>
public interface IHeartbeat
{
    /// <summary>Runs every guard in order. May throw an <see cref="AutomationInterruptedException"/>.</summary>
    void Beat();
    DateTimeOffset LastBeat { get; }
}

/// <summary>One reaction checked at each heartbeat.</summary>
/// <remarks>Defaults, in today's order: StopKeyGuard (End key, throws AutomationStoppedException),
/// DeathGuard (throws CharacterDiedException), AreaArrivalGuard (publishes AreaEntered),
/// StuckWatchdog (Bot.cs:130-160; gaps over 30 s ignored).</remarks>
public interface IHeartbeatGuard
{
    int Order { get; }
    void Check(HeartbeatContext context);
}

/// <summary>The only way to wait. Each call is measured, logs Idle/Slow lines over 200 ms with its reason,
/// observes cancellation and (with ClockOptions.BeatOnWait, stage 23) is a safe point that beats the heartbeat
/// given to its thread by BeatOn.</summary>
public interface IGameClock
{
    TimeProvider Time { get; }
    /// <summary>Synchronous wait for code moved verbatim; token-aware (waits on the token's handle).</summary>
    void Sleep(TimeSpan duration, string why);
    ValueTask DelayAsync(TimeSpan duration, string why, CancellationToken cancellationToken = default);
    /// <summary>Polls each new generation until <paramref name="done"/> holds; false on timeout.</summary>
    ValueTask<bool> UntilAsync(Func<IGameState, bool> done, TimeSpan timeout, string why,
        CancellationToken cancellationToken = default);
    /// <summary>The calling thread's waits beat <paramref name="heartbeat"/> until the scope is disposed.</summary>
    IDisposable BeatOn(IHeartbeat heartbeat);
}
```

Also in L1, as concrete classes: `IWorldGrid` (live collision over the generated grid; `GridHere`,
`OverlayLiveCollision`), `ActMapCache` keyed by (seed, difficulty, act), `IWaypointRegistry`, `ThreatTracker`
(`MonsterToFight`/`Oncoming`), `TargetBlacklist`, `MonsterQueries` (`Enemies`, `DrainsMana`, `GivesExperience`,
`IsImmune`, `IsDeadly`, `IsSummoner`).

**What monsters are to her** has one home: `IThreatAssessment` (the interface here, the default `ThreatAssessment` in
Combat). It grades the monsters round a spot, or an area's before she goes there (`AssessArea`: its packs, and apart from them the worst that stands
there for certain, `CertainMonsters`, with its guards and curses): harmless, nuisance,
danger, deadly, with the reason in a player's words, by the share of *her* life they take in the time she means to be
there (`ThreatStay`: passing, working, resting, fighting): their blows, hit chance, elements and reach from the game's
tables (`MonsterStrength`, by difficulty and area level, with the champion and unique bonuses) against her defence,
block, resistances, absorb and potions. The same pack is deadly at level 12 and nothing at 65, by the same numbers. Nobody counts monsters within a range to decide
whether she may stop, rest, pick up, open, cast her town portal or hop on: it is asked. `Engagement` (Combat) adds what she is
in the field for (`FieldPurpose`: the monsters, something on her way, prizes) and says which are fought: on her way to
something, or after champions and chests, what is no danger is passed by. A fight's own geometry (a blast's reach, a kite's
distance) is not a threat question and stays with the tactics; the potions and the flee rules read her life, not a forecast.

A **hunt for gold** (`GoldFarmRun`, `FieldMode.OnlyWorth`, what a monster has to be worth, here gold; levelling gives it `Engagement.WorthExperience`) stops for champions, uniques and chests only; `GoldHunt` keeps its
time and tally and says when magic items are no longer worth their pick-up (late in the hunt, or with the bag nearly full).

## 5.2 L2 Steps

```csharp
/// <summary>Window-message input to the game. Never the real mouse or keyboard.</summary>
public interface IGameInput
{
    void AimAt(ScreenPoint point);
    void LeftClick();  void RightClick();  void ShiftLeftClick();  void RightClickStandingStill();
    void PressKey(VirtualKey key);  void ShiftPressKey(VirtualKey key);
    void TypeText(string text);
}

/// <summary>Clicks a unit by writing it in as the game's hovered unit while the click goes.</summary>
public interface IUnitTargeter
{
    Task<bool> InteractAsync(UnitRef unit, MouseButton button = MouseButton.Left, ClickAim? aim = null,
        CancellationToken cancellationToken = default);
    /// <summary>Holds the hover on a unit for a burst of casts; dispose to release.</summary>
    IDisposable Hold(UnitRef unit);
}

/// <summary>The in-game hook: answers the game's cursor and Shift reads, blocks its own cursor and focus calls.</summary>
public interface IInputHook
{
    void Aim(ScreenPoint point);
    void Shift(bool down);
    BlockedCalls Blocked { get; }
}

/// <summary>Selecting and casting skills.</summary>
public interface ISkillCaster
{
    bool CanCast(SkillId skill, ManaReserve reserve = default);
    int ManaCostOf(SkillId skill);
    Task<bool> SelectRightAsync(SkillId skill, CancellationToken cancellationToken = default);
    Task<bool> CastAtAsync(SkillId skill, Point world, CancellationToken cancellationToken = default);
    Task<bool> CastAtUnitAsync(SkillId skill, UnitRef unit, CancellationToken cancellationToken = default);
    Task<bool> CastAtSelfAsync(SkillId skill, CancellationToken cancellationToken = default);
}

/// <summary>Binds skills to hotkeys by writing the game's binding table.</summary>
/// <remarks>The skills come from one place, <see cref="CharacterProfile.SkillsToBind"/> plus each usable
/// IMobility's RequiredSkills plus Tome of Town Portal. That replaces Bot.cs:70, Quests.cs:916 and Program.cs:1746.</remarks>
public interface ISkillHotkeys
{
    Task EnsureBoundAsync(IEnumerable<SkillId> skills, CancellationToken cancellationToken = default);
    Task SetLeftSkillAsync(SkillId skill, CancellationToken cancellationToken = default);
}
```

The panels are sealed classes, not interfaces (principle 6). Their layout comes from `HdLayout`/`StashLayout`,
built from the install in DI.

## 5.3 Class roles (L3, composed from the profile)

```csharp
/// <summary>The profile of the character being played. Resolved once per game scope, after the class is read.</summary>
public interface ICharacterProfileProvider
{
    /// <summary>The profile registered for the player's class (and chosen build), else GenericProfile.</summary>
    CharacterProfile For(MainPlayer player);
}

/// <summary>How she damages one target (today's ICombat, minus MeteorAt and the Bot parameter).</summary>
/// <remarks>Default SkillTableAttack: reads Profile.Skills (pre-attack, boss, others, immune fallback,
/// low-mana fallback, per-monster overrides), checks live per-unit resistances and mana, and attacks through
/// CastBurst (ranged: 40 ms spacing, 50 ms settle, hover held for the burst) or MeleeSwing (walks into reach,
/// hover held). Sorceress: decorated by SorceressMeteorTactics.</remarks>
public interface IAttackStrategy
{
    IReadOnlyList<SkillId> RequiredSkills { get; }
    AttackChoice? Choose(FightContext context, Monster target);
    bool CanHurt(FightContext context, Monster target);
    bool StopsAtFirstHit(FightContext context);
    Task<AttackResult> AttackAsync(FightContext context, AttackChoice choice, CancellationToken cancellationToken = default);
}

/// <summary>Optional: open on a pack at a spot before she lands there (today ICombat.MeteorAt).</summary>
/// <remarks>Default NoPackOpener. Sorceress: Meteor (Bot.cs:1369-1397). Others may register Blizzard, Hammers.</remarks>
public interface IPackOpener
{
    Task<bool> OpenOnPackAsync(FightContext context, Point at, CancellationToken cancellationToken = default);
}

/// <summary>Which monster to fight next. Default: summoners first, then the one pressing her, then the nearest
/// with a shot (FightNearby 2113-2158, 2622-2631).</summary>
public interface ITargetSelector
{
    Monster? Next(FightContext context, IReadOnlyList<Monster> candidates);
}

/// <summary>Where to stand to hit a target. RangedPositioning (WayToClearShot, the missile line, Profile.Style.CastRange)
/// or MeleePositioning (reach and reachability), chosen by Profile.Style.</summary>
public interface IPositioning
{
    bool HasShot(FightContext context, Monster target);
    Point? SpotToAttackFrom(FightContext context, Monster target);
}

/// <summary>What to do with a monster she cannot hurt, in order: secondary skill, a curse that breaks the
/// immunity (Lower Resist / Amplify Damage when it brings the resistance under 100), the mercenary, skip when not
/// required, new game when a required boss is immune to everything the build has.</summary>
public interface IImmunityPolicy
{
    ImmunityPlan Plan(FightContext context, Monster target);
}

// (What is built beside it, 2026-12-14: whom only part of her attacks hurts. The profile's LifeShare skill (Static Field) is
// the ShareOfLifeCast tactic's, after Kite and before the one at arm's length, and the MercenaryBossFight's; a table with
// HitsPerCast is a build of two elements, whose attack at a target is the one that does most to it; IHurtShare tells how
// much a monster resists, by which a level only crossed (FieldMode.Passing) is crossed past what she hardly hurts.)

/// <summary>A way to move. Several are registered; the highest score that can be used wins, per hop.</summary>
/// <remarks>WalkMobility always (FollowPath: 4/2 tolerance, 400 ms stall, 2-subtile interrupt). TeleportMobility
/// whenever she has Teleport from any source (class skill, Enigma, charges), read from memory, with the mana reserve
/// from Profile.MobilityManaReserve and cast time from CastTiming (FCR breakpoints) instead of CastMs = 550.
/// BladeWarpMobility for a Warlock with Blade Warp.</remarks>
public interface IMobility
{
    MobilityKind Kind { get; }                       // Walk, Blink, Dash
    IReadOnlyList<SkillId> RequiredSkills { get; }
    bool CanCrossHiddenWalls { get; }
    bool CanUse(MoveContext context);
    double Score(MoveContext context, Point to);
    IReadOnlyList<Point>? Plan(MoveContext context, Point to);
    Task<MoveResult> StepAsync(MoveContext context, IReadOnlyList<Point> plan, CancellationToken cancellationToken = default);
}

/// <summary>Move to a spot with the best usable mobility; replaces the 7+ copies of "teleport, else walk"
/// (Bot.cs and QuestsAct3.cs:236-243). Escape(point) is the dodge form: blink if possible, else walk.</summary>
public interface IMovement
{
    bool Can(MobilityKind kind);
    Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default);
    Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default);
}

/// <summary>One rule of the fight loop. FightEngine runs the chain in Order each tick; the first that handles the
/// tick ends it. The chain ends with IAttackStrategy.</summary>
/// <remarks>Defaults, in Bot.Fight's exact order (2396-2898): LightningDodge, FireStep, CurseEvasion (needs Blink),
/// SummonerPriority, BossKite, DiabloBeamDodge, AvoidRetaliation (ranged), PressingAttacker, DoorOnLine,
/// LineOfSight (ranged), Approach (Profile.Style.AttackRange), Kite (UsesMana), ClearLine (StopsAtFirstHit),
/// NoDamageReposition, CasterMeleeGiveUp (only profiles whose melee is a fallback).</remarks>
public interface IFightTactic
{
    int Order { get; }
    bool AppliesTo(CharacterProfile profile);
    ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default);
}

/// <summary>How to fight one boss. Several per boss; the highest Priority whose CanUse holds wins.</summary>
/// <remarks>PlainBossTactic for every boss (Boss.Fight, Quests.cs:1087-1151: 0% life beyond 25 is not dead).
/// PortalFirstBossTactic (Duriel, the Council). Act-local: MephistoMoatTactic (needs Blink), CouncilTactic,
/// DiabloSealsTactic, AncientsTactic (never leave the area), BaalWavesTactic.</remarks>
public interface IBossTactic
{
    int Priority { get; }
    bool CanUse(BossContext context);          // context.Boss, context.Profile, context.Movement
    Task<FightOutcome> FightAsync(BossContext context, CancellationToken cancellationToken = default);
}

/// <summary>Keeps the profile's buffs up (Frozen Armor, Holy Shield, Bone Armor, Battle Orders/Command, Burst of
/// Speed, Cyclone Armor) by watching their StateId. New: nothing casts buffs today.</summary>
public interface IBuffStrategy
{
    Task KeepUpAsync(BuffMoment moment, CancellationToken cancellationToken = default);  // Arrival, BeforeBoss, Lapsed
}

/// <summary>Keeps the profile's summons up and recognises them (Necromancer, Druid, Warlock demons).</summary>
public interface ISummonStrategy
{
    Task MaintainAsync(CancellationToken cancellationToken = default);
    bool IsOwn(Monster monster);
}

/// <summary>Where unspent points go, and when to respec.</summary>
/// <remarks>Default PlanBuild: the CharacterBuild.cs engine (prerequisites to depth 5, Strength only while base
/// Str &lt;= base Vit) reading Profile.Build, with save points and phases; GearStrengthGoal pulls Strength for gear
/// out of ItemRules.IsUpgrade.</remarks>
public interface IBuildStrategy
{
    StatId? NextStat(BuildContext context);
    SkillId? NextSkill(BuildContext context);
    bool WantsRespec(BuildContext context);
}

/// <summary>Which mercenary to hire and keep. Default reads Profile.Mercenary (replaces KindFor, TownChores.cs:1199).</summary>
public interface IMercenaryPolicy
{
    MercenaryChoice Choose(MercenaryContext context);
    bool MaySwap(MercenaryContext context);        // never swap a geared mercenary
}
```

## 5.4 Item, town and survival policies (L3)

```csharp
/// <summary>How good an item is for her or her mercenary in a slot (GearValue + ItemRules.Score/Gain).</summary>
/// <remarks>Needs come from the profile: the element of each skill tree from SkillTraits, the caster flag from
/// Profile.UsesMana. That replaces Fire-only (ItemRules.cs:113-115) and the 7 disagreeing caster predicates.</remarks>
public interface IItemEvaluator
{
    double? Score(Item item, EquipTarget who);
    double GainOf(Item item, EquipTarget who);
    bool IsUpgrade(Item item, EquipTarget who);
}

/// <summary>Pick it up off the ground? Pure: today's IsWanted (Bot.cs:3588-3662) without its side effect.
/// NeedsRoom is returned, and the town-trip check decides on the selling trip.</summary>
public interface IPickupPolicy { PickupDecision Decide(Item ground, PickupContext context); }

/// <summary>Keep an item once seen (or identified)? Default from ItemRules.IsKept. A NIP-file policy is planned.</summary>
public interface IKeepPolicy { KeepDecision Decide(Item item, KeepContext context); }

/// <summary>One rule for selling (SurplusPotions, LooseScrolls, Clutter, UnwearableRunewordBase...). All apply.</summary>
public interface ISellRule { bool ShouldSell(Item item, TownContext context, out string reason); }

/// <summary>What goes in the stash and what it replaces (StashPanel.StoreTreasures, Worth, the Tir/Ral rule).</summary>
public interface IStashPolicy { StashDecision Decide(Item item, TownContext context); }

/// <summary>Runewords: the best for a base, the ones worth hunting a base for (Runewords.cs:139-216, pure).</summary>
public interface IRunewordPlanner
{
    RunewordPlan? BestFor(Item @base, RunewordContext context);
    IReadOnlyList<RunewordPlan> Wanted(RunewordContext context);
    bool IsWorthyBase(Item item, RunewordContext context);
}

/// <summary>One step of a town visit. TownRoutine runs the applicable ones in Order.</summary>
/// <remarks>Defaults, in TownChores.Run's order (75-187): Heal, Identify, Sell, Stash, Restock, Repair (before
/// spending, and again after), ReviveOrHireMercenary, GearMercenary, WearUpgrades, CubeUpgrades, MakeRunewords,
/// SpendPoints, BindSkills, ReadBooks, CollectRewards, KeepFreeBlock, HuntBases (every 30 min), StashGold last.
/// TownVisitProfile Full, Quick (40-73) and Selling (253-270) pick the subset.</remarks>
public interface ITownTask
{
    string Name { get; }
    int Order { get; }
    bool ShouldRun(TownContext context, out string reason);
    Task<TownTaskResult> RunAsync(TownContext context, CancellationToken cancellationToken = default);
}

/// <summary>What to buy: potions, scrolls, keys, antidotes and thawings before a boss that needs them.</summary>
/// <remarks>Default from Shop.BuyPotions/Scrolls/Keys (243-512); belt and spares from Profile.Belt and UsesMana.</remarks>
public interface IRestockPlan { IEnumerable<RestockLine> Lines(TownContext context); }

/// <summary>The survival decision at a check: what to drink, and when to leave.</summary>
/// <remarks>Decisions: Continue, DrinkRejuvenation, DrinkHealing, DrinkMana, DrinkAntidote, DrinkThawing,
/// WaitForMana, Retreat(reason), LeaveGame(reason). The default: two potion controllers (below); its numbers in
/// SurvivalOptions.</remarks>
public interface ISurvivalPolicy { SurvivalDecision Evaluate(SurvivalContext context); }

/// <summary>What a retreat does (Retreat 4539-4581): portal or walk, and whether the area is now avoided.</summary>
/// <remarks>Default: the second retreat within 3 min avoids the area for 10 min, never a town or a hit-and-run lair.</remarks>
public interface IRetreatPolicy
{
    RetreatPlan Plan(RetreatContext context);
    bool IsAvoided(AreaId area);
}

/// <summary>After a death: new game then corpse (default, offline), or walk back to the corpse.</summary>
public interface IDeathPolicy { DeathRecoveryPlan Plan(DeathContext context); }

/// <summary>Fight this monster on the way, or pass it? Default: Bot.cs:315-322 and 1285-1288; with a usable Blink
/// nothing on the way is fought, a pack where a hop lands gets IPackOpener first.</summary>
public interface IEngagementPolicy { bool ShouldFight(Monster monster, MoveContext context); }
```

**The default survival: two potion controllers** (`DefaultSurvivalPolicy`, since 2026-12-14; before, a tree of fixed life
levels). Four parts, each tested alone:

- `PidController`: pure, driven by the samples' own times. P asks for what is missing to the wanted level, D (on the
  filtered measurement) for as much as is being lost, I for more when a loss goes on; the integral stops at saturation.
- `PotionEffects` and `PotionsAtWork`: what each potion gives each class (misc.txt, charstats.txt), and what the ones drunk
  still give. Rates do not add up (amounts and times do), so a second potion of the same strength heals longer, not faster:
  only a stronger one, or a rejuvenation, answers a greater loss.
- `VitalController`: follows the readings of the last 10 seconds (`VitalsHistory`, forgotten at an area load) and the potions
  drunk through the PID, in points: what she loses a second, the worst second of late, and what she needs. It starts anew at
  each check from what is kept, so a decision is a pure function of its context.
- `DefaultSurvivalPolicy`: the weakest potion of the belt that gives what is needed, the strongest when none does, and none
  that would run over; a rejuvenation when no potion over time acts before danger. She leaves when her life, projected over
  the time the way out takes (the portal 2.5 s, the menu 0.8 s) with the best she can drink, would not outlast one blow more:
  to town while there is the time for it, else out of the game. An empty belt is the same case: nothing she can drink heals.

Healing, mana and rejuvenation potions are drunk from the belt alone; antidotes and thawing potions are carried. Want of
mana never makes her leave. `SurvivalSimulationTests` runs the controllers and the levels before them over recorded fights.

## 5.5 Navigation (L3)

```csharp
/// <summary>A side errand at a safe point of a walk or fight, run to completion and never nested.</summary>
/// <remarks>Defaults by Priority: OncomingThreat (fought before anything else, the River of Flame fix), Loot
/// (quest items first, never given up), ShrineAndChest (900 ms chest wait), BeltRefill (when quiet), Buffs.
/// "Never nested" replaces the _usingObject and _openingDoor re-entrancy flags.</remarks>
public interface IInterjection
{
    int Priority { get; }
    bool Wants(InterjectionContext context);
    Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default);
}

/// <summary>One way out of a stall, tried in Order: DoorHandler, HiddenWallHandler (only with a mobility that
/// CanCrossHiddenWalls), MercenaryInWayHandler (keeps its 800 ms on purpose), SidestepHandler, GiveUpHandler (Stuck).</summary>
public interface IStuckHandler
{
    int Order { get; }
    Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default);
}

/// <summary>One kind of leg between areas, tried in Travel's precedence (Bot.cs:343-485): CrossAct, SpecialEntrance
/// (Arcane Sanctuary, Tristram, Canyon), ActivatePassingWaypoint, TownPortalHome, PortalBack, WaypointShortcut,
/// Route (warps and seams), then fallbacks (red portal, portal home, waypoint home, new game once).</summary>
public interface ITravelLeg
{
    int Order { get; }
    bool TryPlan(TravelState state, [NotNullWhen(true)] out TravelStep? step);
}

/// <summary>Something in the way of taking a warp: Lever, Cover, StandingOnWarp, PortalOverWarp.</summary>
public interface IWarpObstacleHandler
{
    bool Applies(WarpContext context);
    Task<bool> ClearAsync(WarpContext context, CancellationToken cancellationToken = default);
}
```

## 5.6 Activities and goals (L4, L5)

```csharp
/// <summary>A unit of work the goal runner can choose: a quest, a town routine, levelling, a farm run.</summary>
public interface IActivity
{
    string Title { get; }                                   // "Sisters' Burial Grounds", as a player says it
    bool IsDone(ActivityContext context);
    Readiness Readiness(ActivityContext context);           // Ready, NotYet(reason), Blocked(reason)
    int MinimumLevel(ActivityContext context);
    IReadOnlyList<MonsterId> RewardGivers { get; }
    Task<ActivityOutcome> RunAsync(ActivityContext context, CancellationToken cancellationToken = default);
}

/// <summary>A desired end state that lists the activities that lead to it, in priority order.</summary>
public interface IGoal
{
    string Name { get; }
    bool IsAchieved(ActivityContext context);
    IEnumerable<IActivity> Candidates(ActivityContext context);
}

/// <summary>Picks the next activity, with a reason. Default PriorityActivitySelector: the first candidate not done
/// and ready, levelling first when below IRequiredLevelPolicy, gold farming first while IFundsRequests has an open
/// request: exactly QuestRunner.Next/NextAlive (Quests.cs:801-834).</summary>
public interface IActivitySelector
{
    ActivityChoice? Next(IReadOnlyList<IActivity> candidates, ActivityContext context);   // Activity + Reason
}

/// <summary>Recovers from one kind of interrupt. The chain is QuestRunner.Run's catch ladder (Quests.cs:943-1060)
/// in order: Died, Stopped, LowLife (Retreat + heal + QuickReturn), NeedTown (town trip, retry the same activity),
/// TooDangerous (leave the area), Stuck (clear walk blocks; new game on the third in a row), Unexpected (5 per 10 min).</summary>
public interface IInterruptHandler
{
    bool CanHandle(AutomationInterruptedException interrupt);
    Task<InterruptResolution> HandleAsync(AutomationInterruptedException interrupt, ActivityContext context,
        CancellationToken cancellationToken = default);     // Resume, Reselect, NewGame, Stop(exitCode)
}

/// <summary>The level an activity needs now. Default EscalatingLevelPolicy (CountHardTry every 3rd hard try or 2nd
/// beating, the 60 s debounce, the 2% boss-progress rule; Quests.cs:569-799) over GuideLevellingPlan (LevellingGuide.cs).</summary>
public interface IRequiredLevelPolicy
{
    int RequiredLevel(IActivity activity, ActivityContext context);
    void Record(IActivity activity, TryOutcome outcome);
}

/// <summary>Where to level for a target level (GuideAreas, monster-level fallback from the XP formula,
/// too-hard memory, EasierElsewhere; Quests.cs:485-599).</summary>
public interface ILevellingAreaSelector
{
    IReadOnlyList<AreaId> Choose(ActivityContext context, int targetLevel);
}

/// <summary>When to spend Imbue, Socket and Respec rewards. Default follows Maxroll.</summary>
public interface IRewardPolicy { RewardUse? Next(ActivityContext context); }

/// <summary>A blackboard for "I need gold before this": replaces the deliberate double IsDone in QuestRunner.Next
/// (the 38,000-gold Izual case). GoldFarmRun reads it.</summary>
public interface IFundsRequests
{
    void Request(int gold, string forWhat);
    FundsRequest? Open { get; }
    void Satisfied();
}
```

## 5.7 Cross-cutting

```csharp
public interface IAutomationEvents
{
    void Publish<TEvent>(TEvent e) where TEvent : AutomationEvent;
    IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : AutomationEvent;
}

/// <summary>What she is doing and why, for the panel, the watchdog and the log (replaces the static
/// Bot.Step/Why/Reasons/Where/_lastLog, Bot.cs:4771-4861). Thread-safe.</summary>
public interface IActivityReporter
{
    string Step { get; set; }
    string Where { get; set; }
    IDisposable Because(string reason);
    IReadOnlyList<string> Reasons { get; }
}

/// <summary>One keyed store under %LOCALAPPDATA%\D2Dotnet, replacing about 12 ad hoc files.</summary>
/// <remarks>Scopes: Process, Character, CharacterDifficulty. Existing files keep their paths and formats through
/// adapters, so no learned data is lost. Typed facades: IWaypointStore, ICorpseStore, ISocketCountStore,
/// ILearnedClickStore (ClickTargets.Learned + Shop.TradeHeights), IGameOffsetsStore.</remarks>
public interface IPersistentStore
{
    T? Get<T>(StoreKey key);
    void Set<T>(StoreKey key, T value);
}
```

## 5.8 Options records, not interfaces

Per principle 6 these start as options with today's values. One becomes an interface only when a second
implementation appears.

| Options | Today's source |
|---------|----------------|
| `SurvivalOptions` | the potion controllers of life and mana, how long each way out takes, and what monsters may do before they did it (the hardest blow by difficulty, a boss's, the curse and hemmed-in margins) |
| `RetreatOptions` | HitAndRunAreas (Travincal, Durance 3...), avoid window 3/10 min, QuickReturn |
| `ArrivalOptions` | the ambush rule on returning through a portal (5+ monsters or a boss, 4x250 ms re-reads) and ClearOfPortalArrival |
| `TeleportOptions` | reach 40/34 measured, bad landings, 10 s no-path cache |
| `StuckWatchdogOptions` | box, limit, the 30 s gap rule |
| `ClockOptions` | whether a clock wait beats the heartbeat (off in the library, on in the SampleBot since stage 23), at most every 100 ms |
| `ProofTrailOptions` | every 3 s, key moments, 2 days, 1 GB |

The numbers of the kite, the retaliation, the gold, the repairs, the shops and the trips to town have no record: they are
constants beside their rule (`Kite`, `AvoidRetaliation`, `GoldService`, `RepairService`, `GearShopper`, `TownTripCheck`), until
someone needs another value.

## 5.9 Defaults per class

| Role | Sorceress | Paladin | Necromancer | Amazon | Barbarian | Druid | Assassin | Warlock |
|------|-----------|---------|-------------|--------|-----------|-------|----------|---------|
| `IAttackStrategy` | SkillTableAttack + **SorceressMeteorTactics** | SkillTableAttack (melee swing, then Hammers cast near the target) | SkillTableAttack + CorpseExplosionFollowUp | SkillTableAttack | SkillTableAttack (melee, War Cry) | SkillTableAttack | SkillTableAttack + **TrapPlacement** (5 sentries at one spot) | SkillTableAttack |
| `IPositioning` | Ranged | Melee, then **HammerPositioning** after respec | Ranged | Ranged | Melee | Ranged | Ranged (trap spot) | Ranged |
| `IPackOpener` | Meteor | none, later Hammers | none | none | none | none | none | none |
| `IMobility` extra | Teleport | Charge | (Teleport by charges) | none | Leap | none | Burst of Speed buff | **Blade Warp** |
| `IBuffStrategy` | Frozen Armor | Holy Shield | Bone Armor | none | Battle Orders, Battle Command, Shout | Cyclone Armor | Burst of Speed | none |
| `ISummonStrategy` | none | none | Clay Golem | none | none | (Grizzly) | none | the best of Goatman, Tainted, Defiler (one: they share a place) |
| `IImmunityPolicy` | Lower Resist wand, mercenary (and `LifeShare`: Static Field beside him); two elements after Hell's reset, when allowed | mercenary, skip | Corpse Explosion (magic immunes), Amplify | Lower Resist wand, mercenary | Amplify by wand, mercenary | Hurricane (physical immunes) | Death Sentry, Lower Resist | Sigils, skip magic immunes |
| Survival overrides | defaults | melee | defaults | defaults | melee | defaults | defaults | defaults |

Every class uses `ProfileBuffs`, `ProfileSummons`, `PlanBuild`, `ProfileMercenary`, `GearEvaluator` and
`ProfileRestockPlan`; the column says what the profile data makes them do.
