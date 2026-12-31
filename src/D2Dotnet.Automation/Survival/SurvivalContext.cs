using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>Their life (percent) as read at a moment, and what the potion controllers follow beside it when it is known.</summary>
/// <param name="At">When it was read (UTC).</param>
/// <param name="Life">The life, percent.</param>
public readonly record struct LifeReading(DateTime At, int Life)
{
    /// <summary>Their life in points; null: not known, the percent is taken.</summary>
    public VitalReading? LifePoints { get; init; }

    /// <summary>Their mana in points; null: not known.</summary>
    public VitalReading? ManaPoints { get; init; }
}

/// <summary>When the character last drank each kind of potion, and last fled to town; <see cref="DateTime.MinValue"/>: never.</summary>
public sealed record SurvivalTimers
{
    /// <summary>The last potion of any kind (one a second at most).</summary>
    public DateTime LastPotion { get; init; } = DateTime.MinValue;

    /// <summary>The last rejuvenation drunk as a way out (not one drunk for a plain need from the belt).</summary>
    public DateTime LastRejuvenation { get; init; } = DateTime.MinValue;

    /// <summary>The rejuvenation drunk as a way out before the <see cref="LastRejuvenation"/>, when that was one too.</summary>
    public DateTime RejuvenationBefore { get; init; } = DateTime.MinValue;

    /// <summary>When a healing potion was last asked for (whether or not one was there to drink).</summary>
    public DateTime LastHealing { get; init; } = DateTime.MinValue;

    /// <summary>When a mana potion was last asked for (whether or not one was there to drink).</summary>
    public DateTime LastMana { get; init; } = DateTime.MinValue;

    /// <summary>The last antidote.</summary>
    public DateTime LastAntidote { get; init; } = DateTime.MinValue;

    /// <summary>The last thawing potion.</summary>
    public DateTime LastThawing { get; init; } = DateTime.MinValue;

    /// <summary>The last flight to town from a fast fall (not twice within a minute: then out of the game).</summary>
    public DateTime LastFleeToTown { get; init; } = DateTime.MinValue;

    /// <summary>When the character last landed clear of the monsters after a <see cref="SurvivalAction.HopAway"/>: what was lost before it was lost elsewhere.</summary>
    public DateTime LastHopAway { get; init; } = DateTime.MinValue;

    /// <summary>
    /// When the character last landed clear of the monsters by any hop (out of a pack, away from them before a town portal, or a
    /// <see cref="SurvivalAction.HopAway"/>): a way out is judged by what was lost since.
    /// </summary>
    public DateTime LastLandedClear { get; init; } = DateTime.MinValue;
}

/// <summary>
/// What <see cref="ISurvivalPolicy"/> decides on: their life and mana, what is round them and what the character carries, read once
/// at a survival check. Pure data: the policy reads nothing else.
/// </summary>
public sealed record SurvivalContext
{
    /// <summary>The time of the check (UTC).</summary>
    public required DateTime Now { get; init; }

    /// <summary>Their life, percent (100 when not known).</summary>
    public required int Life { get; init; }

    /// <summary>Their mana, percent (100 when not known).</summary>
    public required int Mana { get; init; }

    /// <summary>Their life and mana in points, as read now; null: not known, the percents are taken.</summary>
    public LifeReading? Vitals { get; init; }

    /// <summary>The potions drunk of late (<see cref="PotionDrinker.Drunk"/>), oldest first.</summary>
    public IReadOnlyList<PotionDrunk> Drunk { get; init; } = [];

    /// <summary>
    /// Their life and mana as read in the last seconds (<see cref="VitalsHistory.Kept"/>), oldest first, this check's reading last.
    /// </summary>
    public IReadOnlyList<LifeReading> LifeSeen { get; init; } = [];

    /// <summary>Where the character is.</summary>
    public required AreaId Area { get; init; }

    /// <summary>Their position.</summary>
    public required Point Position { get; init; }

    /// <summary>Their class.</summary>
    public CharacterClass Class { get; init; }

    /// <summary>
    /// True for a build that lives on mana (their profile's <c>UsesMana</c>, stage 41 of the architecture's migration); null: not
    /// known, the class's built-in profile decides (stage 42).
    /// </summary>
    public bool? UsesMana { get; init; }

    /// <summary>
    /// How their build fights (their profile's); null: not known, the class's built-in profile decides. One that fights from
    /// afar is not to stand in a ring of monsters, one that fights hand to hand is there by choice.
    /// </summary>
    public CombatKind? Fights { get; init; }

    /// <summary>
    /// True when their weapon fights without their skills here (<see cref="CombatStyle.SwingsWithoutSkills"/>): out of mana the character
    /// fights on with it rather than standing to wait for their mana.
    /// </summary>
    public bool SwingsWithoutMana { get; init; }

    /// <summary>
    /// How many casts of their cheapest attack their mana pays for (<see cref="Combat.SkillMana.CastsLeft"/>); null when not known
    /// or an attack costs nothing.
    /// </summary>
    public int? CastsLeft { get; init; }

    /// <summary>
    /// True when their mana cannot fight a fight: under 5% of it, or one cast of their cheapest attack or none (a pool of 30
    /// is 13% at 4 mana, one Firestorm).
    /// </summary>
    public bool OutOfMana => Mana < 5 || CastsLeft <= 1;

    /// <summary>How many monsters within <see cref="DefaultSurvivalPolicy.DryAmong"/> take mana with each touch (Ghosts, will-o'-wisps, a unique with Mana Burn).</summary>
    public int ManaDrainers { get; init; }

    /// <summary>Their states (poisoned, thawing, cursed...).</summary>
    public IReadOnlyList<StateId> States { get; init; } = [];

    /// <summary>Their stamina, percent of all they have; null when not known. With none left the character walks, however hard they are pressed.</summary>
    public int? Stamina { get; init; }

    /// <summary>The difficulty of the game, or null when not known yet.</summary>
    public Difficulty? Difficulty { get; init; }

    /// <summary>Their poison length reduction, in percent (their stat PoisonLengthReduced).</summary>
    public int PoisonLengthReduced { get; init; }

    /// <summary>Their poison resistance as their stat has it, before the difficulty's penalty, in percent.</summary>
    public int PoisonResist { get; init; }

    /// <summary>Their cold resistance as their stat has it, before the difficulty's penalty, in percent.</summary>
    public int ColdResist { get; init; }

    /// <summary>True on the way to town (a retreat under way).</summary>
    public bool Retreating { get; init; }

    /// <summary>How long until the last of the named bosses near dies, at the pace their life fell in the last seconds; null with none near, or when it is not known.</summary>
    public TimeSpan? BossDiesIn { get; init; }

    /// <summary>How long of the last seconds the bot was kept from running, when that is too long to fight (<see cref="HeldUpWatch"/>); else zero.</summary>
    public TimeSpan HeldUp { get; init; }

    /// <summary>True while gold farming without potions (the cheap ones it bought are drunk; with none left, away).</summary>
    public bool NoPotions { get; init; }

    /// <summary>True in a level fought hit and run from their own standing portal (an act boss's lair, Travincal).</summary>
    public bool InHitAndRunLevel { get; init; }

    /// <summary>
    /// How far their own town portal stands, when one stands in this level; read only in a hit-and-run level (null
    /// elsewhere and when none stands).
    /// </summary>
    public double? OwnPortalDistance { get; init; }

    /// <summary>Whether that portal is still rising: nobody gets through it yet.</summary>
    public bool OwnPortalRises { get; init; }

    /// <summary>
    /// True when a Bone Prison shuts them in with no teleport out: no step aside from what strikes them, and <see cref="OwnPortalDistance"/> is
    /// that of a portal between the bars alone. Read only in a hit-and-run level.
    /// </summary>
    public bool ShutIn { get; init; }

    /// <summary>True when one teleport takes them to their own standing portal, and the character can cast it; read only in a hit-and-run level.</summary>
    public bool OwnPortalOneHopOff { get; init; }

    /// <summary>
    /// Whether so many stand round their own standing portal that another is opened clear of them instead (<see cref="Town.TownPortalService"/>): the way
    /// home is then a new portal's. Looked for only when asked.
    /// </summary>
    internal Func<bool> OwnPortalBeset { get; init; } = static () => false;

    /// <summary>Whether going home now would undo the fight they are in (the Ancients of Arreat Summit, whole again then). Asked only where a rule would send them home.</summary>
    internal Func<bool> FightLostByLeaving { get; init; } = static () => false;

    /// <summary>
    /// Where one blink, the first of at most two, takes them clear of every enemy about (beyond what reaches them for the next
    /// seconds); null when the character has no blink, or no such spot is in reach. Searched only when asked.
    /// </summary>
    public Func<Point?> SafeLanding { get; init; } = static () => null;

    /// <summary>The town portals the character can open (scrolls and the tome's charges).</summary>
    public int TownPortals { get; init; }

    /// <summary>The enemies within 45 of them, as far as a monster shoots from, nearest first.</summary>
    public IReadOnlyList<Monster> Enemies { get; init; } = [];

    /// <summary>
    /// True when those near enough that blow up as they die would, dying together, take all the life the character has now.
    /// </summary>
    public bool BurstKills { get; init; }

    // When one that blew up as it died last took life off the character (DateTime.MinValue: none did).
    internal DateTime LastBlast { get; init; }

    // One that blows up as it dies stands near enough to reach the character on the way out.
    internal bool BurstersAbout { get; init; }

    /// <summary>Their belt.</summary>
    public Belt Belt { get; init; } = new();

    /// <summary>
    /// The items in their inventory (not the belt's, not the stash's): antidotes and thawing potions are drunk from it, no other.
    /// </summary>
    public IReadOnlyList<Item> Carried { get; init; } = [];

    /// <summary>
    /// A healing potion (or a rejuvenation in a healing column) from a column the belt layout plans for another kind,
    /// drunk first when it heals as well as the one chosen, so that column empties; null when there is none. Asked only when a healing potion is to be drunk.
    /// </summary>
    public Func<Item?> HealingSurplus { get; init; } = static () => null;

    /// <summary>When the character last drank each kind.</summary>
    public SurvivalTimers Timers { get; init; } = new();

    /// <summary>The enemies within <paramref name="range"/> of them, nearest first.</summary>
    public IEnumerable<Monster> EnemiesWithin(int range) => Enemies.Where(m => Position.DistanceTo(m.Position) <= range);
}
