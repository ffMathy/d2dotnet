using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// Their survival (.claude/rules/roles-and-registration.md), decided by two potion controllers (<see cref="VitalController"/>), one of
/// their life and one of their mana. The life's says how many points a second the character has to be given; the weakest potion in the belt
/// that gives them is drunk, a rejuvenation when no potion over time can act before the character is in danger, and when all the character has
/// cannot keep them alive for as long as the way out takes, the character leaves: to town by portal while there is the time for it, else
/// out of the game. Pure: it reads only the <see cref="SurvivalContext"/>. The acting is the <see cref="SurvivalCheck"/>'s.
/// </summary>
/// <remarks>
/// Until 2026-12-14 this was the SampleBot's DrinkIfNeeded tree of fixed life levels (leave below 25/40/50 by difficulty, 20
/// more when cursed, below 65 when hemmed in, below 70 and 60 beside bosses, below 50 when 20 were lost in 2 s). Healing, mana
/// and rejuvenation potions are drunk from the belt alone: the belt is all the character has (the inventory's panel holds them still for
/// over a second under their blows: in 2665 runs' logs the character was dead or out of the game within 8 s of 39% of the rejuvenations
/// taken from it). Antidotes and thawing potions are carried in the inventory.
/// </remarks>
public sealed class DefaultSurvivalPolicy : ISurvivalPolicy
{
    private readonly SurvivalOptions _options;
    private readonly Func<MonsterId, bool> _poisons;
    private readonly PotionEffects _effects;
    private readonly VitalController _life;
    private readonly VitalController _mana;

    /// <summary>The policy over the numbers given.</summary>
    /// <param name="options">The controllers' settings and what monsters are reckoned with for.</param>
    /// <param name="poisons">Whether a monster class's hits poison (monstats' elements: Andariel).</param>
    /// <param name="effects">What the potions give; null: the built-in numbers of the game's tables.</param>
    public DefaultSurvivalPolicy(SurvivalOptions options, Func<MonsterId, bool> poisons, PotionEffects? effects = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(poisons);
        (_options, _poisons, _effects) = (options, poisons, effects ?? PotionEffects.BuiltIn);
        _life = new VitalController(PotionType.Healing, options.Life, _effects);
        _mana = new VitalController(PotionType.Mana, options.Mana, _effects);
    }

    /// <summary>The policy with the game's tables telling which monsters poison and what the potions give.</summary>
    /// <param name="options">The controllers' settings and what monsters are reckoned with for.</param>
    /// <param name="data">The game's tables.</param>
    public DefaultSurvivalPolicy(SurvivalOptions options, GameDatabase data)
        : this(options, id => data.Monsters.Find(id)?.Poisons == true, new PotionEffects(data))
    {
        CastsCold = id => data.Monsters.Find(id)?.CastsCold == true;
        PoisonFrames = (id, difficulty) => data.Monsters.Find(id)?.PoisonFrames.On(difficulty) ?? 0;
        var strength = new MonsterStrength(data);
        PoisonPerSecond = (m, difficulty, area) =>
            strength.Of(m.Class, difficulty, data.Levels.Find(area)?.MonsterLevelIn(difficulty) ?? 0, m.Type)?.PoisonPerSecond ?? 0;
    }

    /// <summary>Whether a monster class casts cold (<see cref="MonsterInfo.CastsCold"/>); as built from the tables, theirs.</summary>
    internal Func<MonsterId, bool> CastsCold { get; init; } = static _ => false;

    /// <summary>
    /// What a monster's poison takes from them a second, before their resistance, by the tables (<see cref="MonsterMight.PoisonPerSecond"/>);
    /// null: not known, the poison's length not counted.
    /// </summary>
    public Func<Monster, Difficulty, AreaId, double>? PoisonPerSecond { get; init; }

    /// <summary>
    /// The longest poison a monster class's hits give, in frames, on a difficulty (null: not known, the poison counted only while
    /// the way out is taken).
    /// </summary>
    public Func<MonsterId, Difficulty, int>? PoisonFrames { get; init; }

    // How long the poison on them may still last: the longest of those near them that poison, by the tables (25 frames a second),
    // shortened by their poison length reduction less the difficulty's penalty, 40 in Nightmare and 100 in Hell, at most 75 % (a
    // reduction below zero lengthens it; Maxroll's "Poison Damage", the 75 % cap also Lurker Lounge). 0 when the character is not poisoned.

    // What the poison on them takes a second after their resistance: the strongest of those near them that poison (only one is
    // known to have struck; monsters' poisons add up, Maxroll "Poison Damage"), their resistance less the difficulty's penalty,
    // 40 in Nightmare and 100 in Hell, at most 75 % (Maxroll "Resistances"). 0 when not poisoned or not known.
    internal double PoisonDrain(SurvivalContext c)
    {
        if (!c.States.Contains(StateId.Poison) || PoisonPerSecond is not { } of || c.Difficulty is not { } difficulty)
            return 0;
        var strongest = c.EnemiesWithin(ShotFrom).Select(m => of(m, difficulty, c.Area)).DefaultIfEmpty(0).Max();
        var penalty = difficulty switch { Difficulty.Nightmare => 40, Difficulty.Hell => 100, _ => 0 };
        return strongest * (1 - (Math.Clamp(c.PoisonResist - penalty, -100, 75) / 100.0));
    }

    internal double PoisonLeft(SurvivalContext c)
    {
        if (!c.States.Contains(StateId.Poison) || PoisonFrames is not { } frames || c.Difficulty is not { } difficulty)
            return 0;
        var longest = c.EnemiesWithin(ShotFrom).Select(m => frames(m.Class, difficulty)).DefaultIfEmpty(0).Max() / 25.0;
        var penalty = difficulty switch { Difficulty.Nightmare => 40, Difficulty.Hell => 100, _ => 0 };
        return longest * (1 - (Math.Clamp(c.PoisonLengthReduced - penalty, -100, 75) / 100.0));
    }

    /// <summary>The act bosses, whose fights the rejuvenation potions are kept for.</summary>
    public static FrozenSet<MonsterId> ActBosses { get; } =
        new[] { MonsterId.Andariel, MonsterId.Duriel, MonsterId.Mephisto, MonsterId.Diablo, MonsterId.BaalCrab }.ToFrozenSet();

    /// <summary>
    /// The curses that multiply the damage the character takes: Lower Resist (resistances down, below zero), Amplify Damage
    /// (physical damage doubled), Decrepify (half as fast, more damage taken). Act 4's Oblivion Knights cast them; seen on
    /// their 24 times in the runs of 2026-12-01 (Weaken and Life Tap too, which do not hurt a caster).
    /// </summary>
    public static FrozenSet<StateId> DangerousCurses { get; } =
        new[] { StateId.LowerResist, StateId.AmplifyDamage, StateId.Decrepify }.ToFrozenSet();

    /// <summary>The numbers reckoned with.</summary>
    public SurvivalOptions Options => _options;

    /// <summary>What the controller of their life makes of <paramref name="context"/>.</summary>
    /// <param name="context">What is read at the check.</param>
    public VitalDemand LifeDemand(SurvivalContext context) => Demand(context, _life, r => r.LifePoints, r => r.Life);

    /// <summary>What the controller of their mana makes of <paramref name="context"/>.</summary>
    /// <param name="context">What is read at the check.</param>
    public VitalDemand ManaDemand(SurvivalContext context) => Demand(context, _mana, r => r.ManaPoints, _ => context.Mana);

    /// <inheritdoc/>
    public SurvivalDecision Evaluate(SurvivalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var c = context;
        if (c.Area.IsTown()) // (the healer heals)
            return SurvivalDecision.Continue;
        var life = LifeDemand(c);
        // (What struck them before a hop clear of it strikes there, not at the landing: a way out is judged by what was lost since. At 55 % a
        // second's fall of 236 sent them out of the game in the very second they had landed clear of it; run4028 21:44:30, 24 December 2026.)
        // (So too what a blast took: the one that blew up is dead. Not with others beside them that would take what is left as they die.)
        // (By whatever hop: at 42 %, teleported clear of Andariel's crowd to open a town portal, the 210 a second lost among them still counted, "the
        // portal would be too late", and Andariel's lost half of their life was given back; run4193 23:16:18, 26 December 2026.)
        var landed = c.Timers.LastLandedClear > c.Timers.LastHopAway ? c.Timers.LastLandedClear : c.Timers.LastHopAway;
        var since = !c.BurstKills && c.LastBlast > landed ? c.LastBlast : landed;
        var lost = c.LifeSeen.Any(r => r.At < since) ? LifeDemand(c with { LifeSeen = [.. c.LifeSeen.Where(r => r.At >= since)] }) : life;
        // (The poison cured first, with a key: a way out weighed with a minute of it still to come is one the antidote saves.)
        if (CureOfALongPoison(c, lost) is { } cure)
            return cure;
        if (WayOut(c, lost, landed) is { } leaving)
        {
            if (leaving.Action != SurvivalAction.LeaveGame || !IsBesideOpenPortal(c))
                return leaving;
            // (On the way through it already: on, with what else there is to do for their life.)
            if (!c.Retreating)
                return new SurvivalDecision(SurvivalAction.Retreat, $"{leaving.Reason} Their portal stands {c.OwnPortalDistance:F0} off: through it, as quick a way out as the game's menu.") { FleeToTown = true };
        }

        // One potion a second at most (the leaving above is checked every time).
        if (c.Now - c.Timers.LastPotion < TimeSpan.FromSeconds(1))
            return SurvivalDecision.Continue;
        // Gold farming drinks the cheap potions it bought too; with none left in the belt it goes to heal instead.
        if (c.NoPotions && c.Belt.FindPotion(PotionType.Healing) is null && c.Belt.FindPotion(PotionType.Rejuvenation) is null)
            return FarmWithoutHealing(c);
        return AgainstPoisonOrCold(c) ?? AgainstWeariness(c) ?? DrinkOverTime(c, life);
    }

    // ----------------------------------------------------------------------------------------------- the ways out

    // A rejuvenation, the way to town or out of the game, when the potions over time do not keep them alive; null with none needed.
    private SurvivalDecision? WayOut(SurvivalContext c, VitalDemand v, DateTime landed)
    {
        var losing = Math.Max(v.Loss, v.Burst);
        var around = c.EnemiesWithin(AboutCharacter).ToList();
        // (Hit from further off, life falling: the Burning Souls' lightning reaches from off the screen. In the Plains of
        // Despair the character was at 2% with none within 15, hopped on, and died 10 s later.)
        if (around.Count == 0 && losing >= v.Max * ShotAtLoss)
            around = c.EnemiesWithin(ShotFrom).ToList();
        // (A boss fought hit and run strikes from as far as they see them.)
        var bossLoss = c.InHitAndRunLevel ? BossNear(c) : null;
        if (around.Count == 0 && bossLoss is not null)
            around = c.EnemiesWithin(BossReach).ToList();
        // (With nothing about that can strike, a low life is healed, not fled with.)
        if (around.Count == 0)
            return null;

        // A rejuvenation heals at once: first, before any way out. While the last one does not show yet, nothing is decided for
        // want of it (its key is pressed; the next read still has the life from before it).
        if (c.Now - c.Timers.LastRejuvenation < _options.RejuvenationShows)
            return null;
        SurvivalDecision? Rejuvenate(string why) => RejuvenationFor(c, v, losing) is { } potion
            ? new SurvivalDecision(SurvivalAction.DrinkRejuvenation, why) { BeltPotion = potion, Emergency = true }
            : null;

        // Those about to blow up beside the character would take all the life there is: no potion over time comes before that. (Two and three
        // undead Stygian Dolls died within a second of each other beside a Druid of 472 life, at 278 and at 361: dead both times with
        // rejuvenation potions in the belt, run4080 10:42:15 and 10:48:36, 25 December 2026.)
        if (c.BurstKills && v.Percent <= FitsARejuvenation && Rejuvenate($"{v.Percent:F0}% life, less than those beside them take as they blow up") is { } before)
            return before;

        var threat = ThreatOf(c, around, v.Max);
        var best = BestHealing(c, v);
        var leftAtQuit = LifeAfter(v, Seconds(_options.QuitTakes), threat.Loss, best);
        // (Poisoned: the poison's own drain from the tables over all it has left, beyond the way out, beside a pack too: the loss
        // seen over the poison's length counted the monsters' blows as poison and drove them out of fights the character was winning, at
        // 90 % run2731 04:11:40, at 72 % and 92 % in the Chaos Sanctuary run2732. The pack's blows count over the way out alone.)
        var what0 = "";
        var quit = Seconds(_options.QuitTakes);
        var leftWithoutPoison = leftAtQuit;
        var poisonDrain = 0.0;
        if (PoisonLeft(c) is var poisonLeft && poisonLeft > quit && PoisonDrain(c) is > 0 and var drain
            && leftAtQuit - Math.Max(0, drain - Math.Max(best, v.Working.Rate)) * (poisonLeft - quit) is var afterPoison && afterPoison < leftAtQuit)
            (leftAtQuit, what0, poisonDrain) = (afterPoison, $", poisoned for up to {poisonLeft:F0} s more at {drain:F0} a second", drain);
        var what = $"{v.Percent:F0}% life, losing {losing:F0} a second with {around.Count} monsters about{threat.Why}{what0}";

        // A hop out of them, to a spot clear of them all, and their potions drunk there: the first way out while the character has potions,
        // faster than a portal and nothing given back as leaving the game does. Only when the character outlives the hops: only the first
        // is cast among them, the second from a landing clear of them.
        // (The user, 15 December 2026: "Teleporting away should be faster than town portaling. So that should always be the first
        // choice when there are potions left, and there is a spot that is far away from monsters to teleport to in one or two
        // hops." Runs 2777 and 2778: 20 game leaves and 9 town trips at 30-50 %, cursed among Oblivion Knights, their belt full.)
        // (Only while the hop leaves them more than just alive, the worst second struck once more: one that did died at the landing, run2946
        // 00:42:54, at 41 % losing 327 a second to a lightning-enchanted Misshapen whose bolts reach past any landing; leaving the game at 32 %
        // losing 419 a second came through, 01:20:10. Not the way out of the game after it as well: the landing is 25 from them all, beyond what
        // they shoot. Counted too, it cost 23 of the 34 games left in runs 4001 to 4036, a seal's boss and all, at 54 % with four monsters
        // about, run4036 22:57:24, 24 December 2026.)
        // (Also with no potion left: clear of them the character is no longer hemmed in, and the rules decide again from there; leaving
        // brings the whole level back. Out of potions and hemmed in at the Hellforge the character left the game at 76 % losing 14 a
        // second, run3534 12:37:23, and the next try met Hephasto's whole pack again.)
        SurvivalDecision? HopAway(string why) =>
            LifeAfter(v, Seconds(_options.HopAwayTakes), threat.Loss, best) >= v.Max * _options.HopAwayLeaves / 100 && c.SafeLanding() is { } to
                ? new SurvivalDecision(SurvivalAction.HopAway, $"{why}: a teleport clear of them{(InBelt(c, PotionType.Healing).Any() || InBelt(c, PotionType.Rejuvenation).Any() ? ", their potions drunk there" : "")}.") { Landing = to }
                : null;

        if (c.Retreating)
        {
            // Below half their life, and another second like the worst of late would take all of it: the rejuvenation at once, not when what is left is one blow. It costs no step.
            // (26 % at the decision, 9 steps to the portal, three in the belt; the first was drunk at 12 %, 108 life, among blows of up to 172: run4578 08:39:36, 31 December 2026.
            // Seven of the 259 flights home begun between 30 and 50 % in runs 4300 to 4578 ended with the character dead.)
            if (v.Percent < 50 && v.Burst >= v.Points && Rejuvenate($"{what}, on the way to town, and another second like the worst one would be the last") is { } inTime)
                return inTime;

            // On the way to town: out of the game if it gets that close all the same.
            // (On the way to their own portal standing in a boss's level, a few steps or one teleport: on down to a few percent,
            // since leaving the game gives the boss all their life back.)
            var kept = PortalClose(c) ? v.Max * _options.BlowBesideOwnPortal / 100 : threat.Blow;
            // The blow kept for is one on the way, by the portal: weighed against what the character has when it stands, not after the
            // poison's whole length, which runs on in town where nothing strikes; the poison has only to leave them alive.
            // (Run3814, 18:47:22, 21 December 2026: at 43 % losing 9 a second, poisoned for 40 s more at 1 a second, "the
            // portal would be too late", and the game left, the Radament's Sewers and their killed monsters with it.)
            // (Through a portal that stands nearer than the menu: judged by that way, not by the longer one out of the game, and the worst second
            // of late counted for as long as the way takes. At 48 %, losing 254 a second, 3 steps from it, "the portal would be too late" and
            // Diablo's lost life given back; run3970 01:04:25, 24 December 2026.)
            var there = PortalClose(c) && WayToStandingPortal(c) is { } way && way < quit
                ? Math.Max(leftWithoutPoison, LifeAfter(v with { Burst = 0 }, way, Math.Max(threat.Loss, v.Burst), best)) : leftWithoutPoison;
            if (there >= kept && (leftAtQuit > 0 || there > leftWithoutPoison) || HomeInTime(c, v, losing, best) || bossLoss is null && HopsHome(c, v, losing, best))
                return null;
            // (Nor for the one blow the way home was taken for: sent to a portal opened there after 80 % to 55 % in 72 ms, and at the next look, not a step on and nothing more lost,
            // "the portal would be too late" and the game left with 16 scrolls carried; run4515 13:15:34, 30 December 2026.)
            if (OutlivesOneMore(c, v) || bossLoss is null && OpensAfterOneBlow(c, v))
                return null;
            // (One hop clear on the way, which is judged anew from its landing by what is lost there; a second would only take them from the portal that opens.)
            return Rejuvenate($"{what}, on the way to town")
                ?? (c.Now - landed > HopOnTheWay ? HopAway($"On the way to town with {what}") : null)
                ?? new SurvivalDecision(SurvivalAction.LeaveGame, $"On the way to town with {what}: the portal would be too late{Rejuvenations(c)}.");
        }

        // The bot itself held up (the machine busy, a stall): what it does comes a second or more late, and between two looks at
        // their life the character dies from three quarters of it. Out of the fight while there is the time: by portal when the character lives till it
        // stands even held up as much again, else out of the game. (The way back out of town waits for it to be over.)
        if (c.HeldUp > TimeSpan.Zero)
        {
            var late = $"the computer is too busy, the bot was held up {Seconds(c.HeldUp):F1} s of the last {Seconds(HeldUpWatch.Within):F0}";
            return (PortalClose(c) || c.TownPortals > 0) && LifeAfter(v, WayToTown(c) + Seconds(c.HeldUp), threat.Loss, best) >= threat.Blow
                ? new SurvivalDecision(SurvivalAction.Retreat, $"{what}; {late}: to town until it is not.") { FleeToTown = true }
                : new SurvivalDecision(SurvivalAction.LeaveGame, $"{what}; {late}: out of the game{Rejuvenations(c)}.");
        }

        // Beside a boss in a hit-and-run level, their portal standing or a scroll for a new one: the way to town, judged by what
        // such a boss does to them while the character takes it. It costs a walk, and the boss keeps what they lost.
        // (Not from one all but dead, while they live through the casts that finish it: to town at 56 % from Duriel at 0 %, back 80 s
        // later, and two Firestorms killed him, run3862 17:52:21 and 17:53:43; at 51 % losing 70 a second from him at 0 % again,
        // run3863 18:01:26, 22 December 2026.)
        // (In any level: from Fangskin at 1 %, not in a boss's level of the options, for potions; the portal was too late, the game left, and the Claw Viper Temple with all its
        // killed to be done again; run4330 09:31:56, 28 December 2026.)
        // (Or by how fast it has been dying, when that is hardly longer than leaving the game takes, and the character lives through it at the worst second of late:
        // see BossFallWatch.)
        var dying = c.BossDiesIn is { } end && Seconds(end) <= Seconds(_options.QuitTakes) + LongerThanLeaving && LifeAfter(v, Seconds(end), Math.Max(threat.Loss, losing), best) > 0;
        var finishing = dying || BossNear(c) is not null && BossAllButDead(c) && LifeAfter(v, Seconds(LastCasts), Math.Max(threat.Loss, losing), best) > 0;
        // Shut in by the boss's Bone Prison and struck there: no step aside is left, and what strikes goes on until it is over. Through the portal
        // between the bars while they live through the way, not when half their life is gone.
        // (Diablo's lightning in the prison, 90 % to 44 % within two seconds, and the game left with Diablo at 46 %; run3927 15:46:31, 23 December 2026.)
        if (c.ShutIn && bossLoss is not null && !finishing && losing >= v.Max * StruckShutIn && (c.OwnPortalDistance is not null || c.TownPortals > 0)
            && LifeAfter(v, WayToTown(c), Math.Max(threat.Loss, losing), best) > 0)
            return new SurvivalDecision(SurvivalAction.Retreat, $"A boss near, {what}, shut in by a Bone Prison: to town through the portal between its bars (the boss stays hurt).");
        // (Kept for its next blow: as much as its hardest of the last seconds took, not as that fades. Two of Duriel's took 53 and 35 of 131 life within
        // a second; at 70 life, a second after one of 49, 39 were kept and the character stayed, and the next two killed them;
        // run3986 09:43:47, 24 December 2026.)
        var blowKept = Math.Max(v.Max * _options.BossBlow / 100.0, v.Hardest);
        if (bossLoss is { } hard && !finishing && (c.OwnPortalDistance <= 400 || c.TownPortals > 0)
            && LifeAfterButABlow(v, WayToTown(c), hard / 100.0 * v.Max, best, blowKept) is var afterWay && afterWay < blowKept)
        {
            // (What the rule weighed, to be held against what the next seconds took: it sent them to town from every seal boss at
            // 65 to 73 %, run2773 08:01:46 and 08:03:03, and no seal boss died.)
            what += string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $" (weighed: the way to town {WayToTown(c):0.0} s, {Math.Max(v.Loss, hard / 100.0 * v.Max):0} a second over it (seen {v.Loss:0}, burst {v.Burst:0}, the boss {hard / 100.0 * v.Max:0}), {afterWay:0} left after it, {blowKept:0} kept)");
            // (A rejuvenation in the belt first, whatever their life: it heals at once, and the walk to town gives the boss the time
            // to heal. run2777 09:12:31: to town at 61 % from a seal boss with 4 rejuvenations in the belt; no seal boss died at
            // 65-73 % either, run2773.)
            if (Rejuvenate($"a boss near, {what}") is { } instead)
                return instead;
            // (With nothing to drink one hop is enough: it heals nothing, the walk back to the boss brings the same look at the same life, and the next
            // hop. Forty of them in 50 s from Diablo at 48 %, no attack between, 53 % to 15 % of the character's life by its lightning, and then the
            // portal was too late: the game left, five seals open; run4052 02:35:07-02:35:56, 25 December 2026.)
            var drinks = InBelt(c, PotionType.Healing).Any() || InBelt(c, PotionType.Rejuvenation).Any() || v.Working.Rate > 0;
            // (Not away from their own portal, with the character beside it and time to step through: the next look finds it too far.)
            var beside = c.InHitAndRunLevel && c.OwnPortalDistance <= StepsInTheClick && LifeAfter(v, WayToTown(c), 0, best) > 0;
            if (!beside && (drinks || c.Now - c.Timers.LastHopAway > HopWithoutDrink) && HopAway($"A boss near, {what}") is { } away)
                return away;
            // (Losing so fast that the way home would be too long at that rate, but alive in the time leaving takes: on the way all the same,
            // which is out of what strikes them first, and whose own look leaves the game the moment it must. At 52 %, 94 a second
            // over two looks at Diablo's lightning, the game was left with Diablo at 55 % and the seals open; run3876, 21:40:49, 22 December 2026.)
            // (Their portal standing a few steps off: while they outlive leaving the game, without a blow kept back. Duriel at 8 % was given all their
            // life back at 41 % of the character's, the portal 1.3 s away and one second's burst of 124 taken for all of it; run3955 21:48:49,
            // 23 December 2026.)
            return LifeAfter(v, WayToTown(c), 0, best) > 0 || leftAtQuit >= (PortalClose(c) ? v.Max * _options.BlowBesideOwnPortal / 100 : threat.Blow)
                ? new SurvivalDecision(SurvivalAction.Retreat, $"A boss near, {what}: to town through their portal (the boss stays hurt).")
                : new SurvivalDecision(SurvivalAction.LeaveGame, $"A boss near, {what}: the way to their portal is too long{Rejuvenations(c)}.");
        }

        // The next second may be their last: what hits them takes more than the character has before any potion over time acts.
        // (A rejuvenation is drunk while there is still the time to leave once it shows, should it not be enough.)
        if (!dying && LifeAfter(v, Seconds(_options.QuitTakes + _options.RejuvenationShows), threat.Loss, best) < threat.Blow)
        {
            // Their own portal a few steps off and no boss near to heal meanwhile: through it, the potion kept for the way. What took this much
            // takes what the potion gives as well.
            // (Twenty Doom Knights at the Chaos Sanctuary's entrance, Amplify Damage on the character, the portal beside them: a rejuvenation
            // drunk at 43 %, 42 % a second later, and dead in the game's menu; run4139 03:09:22-25, 26 December 2026.)
            if (bossLoss is null && PortalClose(c) && LifeAfter(v, WayToStandingPortal(c) ?? 0, threat.Loss, best) >= v.Max * _options.BlowBesideOwnPortal / 100)
            {
                // (With more rejuvenations than are kept to get out alive, and no horde about: one of them first, once; the portal stands there still if it does not last. Home at 50 % with four full
                // ones in the belt, four of the throne room's dead in the fight before, and two levels walked anew as eight stood round the portal; run4713 20:23:29, 2 January 2027. In runs 4560 to
                // 4713 the character fought on for ten seconds and more after 75 of 174 drunk among fewer than ten, and after 19 of 56 among more, where 9 games were lost.)
                if (RejuvenationsHeld(c) > KeptForOwnLife && c.EnemiesWithin(AboutCharacter).Count() < Horde && c.Now - c.Timers.LastRejuvenation > AgainWithin
                    && Rejuvenate($"{what}, their portal a few steps off and more of them to spare") is { } spare)
                    return spare;
                return new SurvivalDecision(SurvivalAction.Retreat, $"{what}: to town through their portal, a few steps off.") { FleeToTown = true };
            }

            if (Rejuvenate(what) is { } drink)
                return drink;
        }

        // (Nor from a boss all but dead, while the character lives through the casts that finish it, and through a blow meanwhile: Diablo at 1 %, the character at 55 % losing 413 a second, all five seals open, and the
        // game left; run4395 02:13:52, 29 December 2026.)
        if (!dying && !(finishing && v.Points > threat.Blow) && leftAtQuit < threat.Blow)
        {
            // (Not hop after hop from what comes up again each time, their life no higher for it: home from the next landing. Five hops within 4 s at 31 to 36 %, 14 to 48
            // lost a second, where a portal takes 1.7, and the game left at the end of them; run4304 03:47:04-03:47:08, 28 December 2026.)
            if (bossLoss is null && c.Now - c.Timers.LastHopAway < HopsInARow && HopsHome(c, v, losing, best))
                return new SurvivalDecision(SurvivalAction.Retreat, $"{what}, hopped away from them a moment ago: to town to heal, by portal (what was killed stays dead).") { FleeToTown = true };
            if (HopAway(what) is { } away)
                return away;
            // Their own portal standing a few steps or one teleport off in a boss's level, when the character lives till the character is through it: into
            // it (the boss stays hurt, what was killed stays dead), not out of the game. (In the Chaos Sanctuary five flights of
            // runs 2670 to 2673 left the game with their portal standing at the entrance, and each brought everything back.)
            // Not a new one: it takes two seconds to open, too long this low (at 24% among nine in Andariel's level, the character was at 3%
            // before it stood).
            if (PortalClose(c) && LifeAfter(v, WayToStandingPortal(c) ?? 0, 0, best) >= v.Max * _options.BlowBesideOwnPortal / 100)
                return new SurvivalDecision(SurvivalAction.Retreat, $"{what}; to town through their portal (the boss stays hurt).");
            if (OutlivesOneMore(c, v))
                return new SurvivalDecision(SurvivalAction.Retreat, $"{what}, nearly all of it in one blow; to town through their portal, which one more of it leaves them alive for.");
            // Only the poison's seconds still to come put them under (the blows about them the character outlives): a town's healer cures it,
            // and a portal keeps what was killed dead. (At the Hellforge, run3557 16:27:04: 67 % life, one monster about, no healing
            // potion left, poisoned for 28 s at 12 a second: the character left the game, and the next try met Hephasto's whole pack again.)
            if (poisonDrain > 0 && leftWithoutPoison >= threat.Blow && (PortalClose(c) || c.TownPortals > 0)
                && LifeAfter(v, WayToTown(c), threat.Loss + poisonDrain, best) >= threat.Blow)
                return new SurvivalDecision(SurvivalAction.Retreat, $"{what}: to town to be cured, by portal (what was killed stays dead).") { FleeToTown = true };
            if (HomeInTime(c, v, losing, best))
                return new SurvivalDecision(SurvivalAction.Retreat, $"{what}, {Healing(v, best)}: to town to heal, by portal (what was killed stays dead).") { FleeToTown = true };
            if (bossLoss is null && OpensAfterOneBlow(c, v))
                return new SurvivalDecision(SurvivalAction.Retreat, $"{what}, nearly all of it in one blow, {Healing(v, best)}: to town by a portal opened here (what was killed stays dead).") { FleeToTown = true };
            return new SurvivalDecision(SurvivalAction.LeaveGame, $"{what}, {Healing(v, best)}{Rejuvenations(c)}.");
        }

        // A rejuvenation just drunk, and what made it needed goes on faster than any potion over time heals: the life it gave is for the way home, not to be
        // lost where the character stands with the next one after it.
        // (Three champion Maulers and Dark Lords in the Durance of Hate: 94 % to 43 % in 2 s, 87 % again after two rejuvenations, 45 % a second later, 59 % after the third, and
        // the game left with 16 scrolls carried, all that was killed back; run4365 17:57:05-17:57:09, 28 December 2026.)
        // (By what is really lost as well: cursed among twenty Maw Fiends and World Killers, 67 % to 100 % by a rejuvenation, their portal 18 off, and the blow of 44 % that a cursed
        // crowd is taken to deal kept them there to 19 % three seconds later, 81 killed that game back; run4384 22:12:20-22:12:24.)
        // (The second within a few seconds: what the first gave did not last, whatever the loss reads right after the leap of the second. Of 51 such pairs in 276 runs 19 ended with
        // the game left and four with the character dead within ten seconds: three drunk in four seconds among Doom Apes in Lower Kurast, 3 scrolls carried, and out of the game at
        // 33 %; run4575 07:43:51-07:43:56, 31 December 2026.)
        var again = c.Timers.LastRejuvenation - c.Timers.RejuvenationBefore <= AgainWithin;
        if (bossLoss is null && !finishing && c.Now - c.Timers.LastRejuvenation <= RejuvenatedOfLate && Math.Max(v.Loss, again ? v.Burst : 0) > Math.Max(v.Working.Rate, best)
            && (PortalClose(c) || c.TownPortals > 0)
            && (LifeAfter(v with { Burst = 0 }, WayToTown(c), threat.Loss, best) >= threat.Blow || HomeInTime(c, v, losing, best))
            && (again || LifeAfter(v with { Burst = 0 }, 2 * WayToTown(c), 0, best) < threat.Blow) // (not when it lasts for as long again: most such fights are won with it)
            && !FightsOn(c, v))
        {
            var why = $"{what}, a rejuvenation just drunk and {Healing(v, best)}";
            return HopAway(why) ?? new SurvivalDecision(SurvivalAction.Retreat, $"{why}: to town to heal, while it lasts.") { FleeToTown = true };
        }

        // Near a boss too, once the belt is as good as empty: no healing potion left and one rejuvenation at most. What the last one gave is for the way home, and the
        // next look at a life this low has nothing to drink.
        // (Infector of Souls and eleven extra fast Venom Lords, two of them killed in 36 s: the last healing potion drunk at 00:10:40, 93 % after a rejuvenation at 00:11:00, their
        // portal beside them all the while, the last rejuvenation at 00:11:10, and 75 % to nothing within a second of it; run4390, 29 December 2026.)
        if (bossLoss is not null && !finishing && c.Now - c.Timers.LastRejuvenation <= RejuvenatedOfLate && v.Loss > Math.Max(v.Working.Rate, best)
            && c.Belt.Items.Concat(c.Carried).All(i => !i.IsPotionOf(PotionType.Healing)) && RejuvenationsHeld(c) <= 1
            && (PortalClose(c) || c.TownPortals > 0) && LifeAfter(v, WayToTown(c), threat.Loss, best) > 0)
            return new SurvivalDecision(SurvivalAction.Retreat, $"A boss near, {what}, the belt all but drunk: to town for potions, while the last one lasts (the boss stays hurt).") { FleeToTown = true };

        // The potions do not keep up, and have not for a second: to town by portal while there is the time for it, healed there
        // and back through it, so what was killed stays dead (leaving the game brings the whole level back, and the next try
        // meets the same pack). Not twice within a minute: then on till the game has to be left.
        // (With their own portal standing in an act boss's level, any time: a walk into it, and back through it to wear them down.)
        // (With monsters round that portal it is no way home: clear of them another is opened, three times as long. At 41 % by the way to the standing one, seven of Baal's cold
        // mages round it, and 20 % as the other opened: out of the game, the wave's killed with it; run4303 03:29:55, 28 December 2026.)
        if (!finishing && v.NeededAllAlong > Math.Max(v.Working.Rate, best)
            && !InBelt(c, PotionType.Rejuvenation).Any() // (one heals at once: it is kept till the rule above drinks it)
            && (WayToStandingPortal(c) is not null && c.OwnPortalBeset()) is var beset
            && LifeAfter(v, (beset ? Seconds(_options.PortalTakes) : WayToTown(c)) + Seconds(_options.PortalSlack), threat.Loss, best) < threat.Blow
            && !FightsOn(c, v))
        {
            if (HopAway($"{what}, needs {v.Needed:F0} a second, {Healing(v, best)}") is { } away)
                return away;
            if ((PortalClose(c) || beset || c.TownPortals > 0 && c.Now - c.Timers.LastFleeToTown > TimeSpan.FromMinutes(1)) && LifeAfter(v, WayToTown(c), 0, best) > 0)
                return new SurvivalDecision(SurvivalAction.Retreat, $"{what}, needs {v.Needed:F0} a second, {Healing(v, best)}: to town to heal.") { FleeToTown = true };
        }

        return null;
    }

    // Not home yet from a fight that leaving undoes, while they outlive two more of the hardest blow of late, and have a quarter of their life at least: the life lost for it so far
    // would be lost for nothing.
    // (Home from the Ancients in Hell at 78 % after 88 s, a blow of 19 % and a rejuvenation just drunk, Korlic at 47 % and Talic at 78 %: all three whole again; run4411 07:59:10,
    // 29 December 2026.)
    private static bool FightsOn(SurvivalContext c, VitalDemand v) => v.Points >= Math.Max(v.Max * 0.25, 2 * v.Hardest) && c.FightLostByLeaving();

    // Low, but losing little: the way to town is taken by what was really lost and the hardest blow of late, not by the blow such a level is
    // taken to deal, as leaving the game brings back all that was killed.
    // (In the Durance of Hate the game was left at 22 % losing 31 a second with one monster about, at 20 % losing 31 with two and at 23 % losing
    // 45 with three, what a blast took over with it; the last 90 s and 14 undead Stygian Dolls into the level, all of them back in the next
    // game; run4134 01:57:02, run4135 02:09:19 and run4136 02:17:29, 26 December 2026.)
    // (Not cursed by what multiplies the next blow, nor in a boss's level, where a new portal was too long at 24 % among nine.)
    // Or higher, and losing much, cursed or among many as may be: what is really lost, the worst second of late for as long as the portal takes, leaves them a good share of their life
    // as it stands, and more than the hardest blow seen. Judged again on the way, and the game left then if it gets worse.
    // (At 45 % losing 197 a second, 16 scrolls carried, the game was left for a blow of 44 % it was only taken to bring, and with it all that was killed on the way to the Hellforge; run4382
    // 21:41:23; so were nine more that day, at 56 to 71 %, 28 December 2026.)
    private bool HomeInTime(SurvivalContext c, VitalDemand v, double losing, double best) =>
        HomeInTimeAsLittleIsLost(c, v, losing, best)
        || !c.BurstersAbout && !c.BurstKills && !c.InHitAndRunLevel && c.TownPortals > 0
        && LifeAfter(v, WayToTown(c), losing, best) >= Math.Max(v.Max * LeftAmongMany, v.Hardest);

    private bool HomeInTimeAsLittleIsLost(SurvivalContext c, VitalDemand v, double losing, double best) =>
        !c.BurstersAbout && !c.BurstKills && !c.InHitAndRunLevel && c.TownPortals > 0 && !c.States.Any(DangerousCurses.Contains)
        && losing <= v.Max * LittleLost && c.EnemiesWithin(AboutCharacter).Count() <= FewAbout
        && LifeAfter(v with { Burst = 0 }, WayToTown(c), losing, best) >= Math.Max(v.Max * LeftAtHome, v.Hardest);

    // Low, losing little, in a level where their portal is the way out, and one hop takes them clear of all: home by a portal opened there, not out of the game.
    // (At 31 % losing 22 a second, two about, the landing there and 18 scrolls carried, "the portal would be too late", and Baal's throne room, nearly cleared, given up;
    // run4304 03:47:08, 28 December 2026.)
    private bool HopsHome(SurvivalContext c, VitalDemand v, double losing, double best) =>
        c.InHitAndRunLevel && c.TownPortals > 0 && !c.BurstersAbout && !c.BurstKills && losing <= v.Max * LittleLost
        && LifeAfter(v, Seconds(_options.PortalTakes), losing, best) >= v.Max * LeftAtHome && c.SafeLanding() is not null;

    // How long after a rejuvenation the life it gave is still what the character stands on.
    internal static readonly TimeSpan RejuvenatedOfLate = TimeSpan.FromSeconds(3);

    // Two rejuvenations drunk for the character's life within this long of each other: the first did not last.
    private static readonly TimeSpan AgainWithin = TimeSpan.FromSeconds(4);

    // Two hops away within this long of each other: the first did not get them out of it.
    private static readonly TimeSpan HopsInARow = TimeSpan.FromSeconds(3);

    // (Proven with one to three about; ten or eighteen could take 18 % in the 1.7 s the portal needs, whatever they took so far.)
    private const int FewAbout = 3;

    // The share of all their life lost a second that counts as little, and the least share left when the portal is through.
    private const double LittleLost = 0.06, LeftAtHome = 0.12;

    // The same when much is lost, or many are about.
    private const double LeftAmongMany = 0.2;

    // Their life after that long: what the potions at work and the best one in the belt give by then, less what the character loses: what
    // was measured, what monsters are taken to do before they did it, or one more second like the worst of late.
    private double LifeAfter(VitalDemand v, double seconds, double expectedLoss, double best) =>
        v.Points + v.Working.In(seconds) + Math.Max(0, best - v.Working.Rate) * Math.Max(0, seconds - Seconds(_options.Life.Onset))
        - Math.Max(Math.Max(Math.Max(v.Loss, v.Burst), expectedLoss) * seconds, v.Burst);

    // The same with one blow kept back at its end: the worst second of late is that blow, not the rate of all the way too, and what it is more
    // than the blow kept is taken off.
    // (Counted as both, one burst of 108 sent the character home from Duriel at 63 % after two attacks, 94 left of the 95 kept, and each such
    // trip took 35 s for 3 to 5 % of its life; run3955 21:53:32, 23 December 2026.)
    private double LifeAfterButABlow(VitalDemand v, double seconds, double expectedLoss, double best, double blow) =>
        LifeAfter(v with { Burst = 0 }, seconds, expectedLoss, best) - Math.Max(0, v.Burst - blow);

    // The most the character is given a second with one more of the belt's potions at work; 0 with none.
    private double BestHealing(SurvivalContext c, VitalDemand v) =>
        InBelt(c, PotionType.Healing).Select(p => v.Working.With(p.Effect).Rate).DefaultIfEmpty(0).Max();

    private static string Healing(VitalDemand v, double best) =>
        best <= 0 && v.Working.Rate <= 0 ? "no healing potion left"
        : best <= 0 ? $"no healing potion left but the {v.Working.Rate:F0} a second at work"
        : $"the best the character can drink heals {Math.Max(best, v.Working.Rate):F0} a second";

    // What the monsters about are taken to do: a second's loss, and the hardest blow (points).
    private (double Loss, double Blow, string Why) ThreatOf(SurvivalContext c, IReadOnlyCollection<Monster> around, double max)
    {
        double loss = _options.ExpectedLoss.For(c.Difficulty), blow = _options.HardestBlow.For(c.Difficulty);
        var why = "";
        // Cursed with one that multiplies what the character takes, and a monster close.
        // (Only those within 10 count to the crowd: the user saw them leave cursed with the pack far off, every monster about
        // counted as if it could strike through the curse.)
        var close = around.Where(m => c.Position.DistanceTo(m.Position) <= CurseReach).ToList();
        if (c.States.Any(DangerousCurses.Contains) && close.Count > 0 && CurseMarginFor(close) is > 0 and var margin)
        {
            blow += margin;
            why += $", cursed ({close.Count} of {around.Count} within {CurseReach})";
        }

        // Hemmed in: their blows break off a cast that would get them out. For a build that fights from afar only: the others
        // stand in the pack they fight.
        if (c.Difficulty is Difficulty.Nightmare or Difficulty.Hell && FightsFromAfar(c) && c.EnemiesWithin(HemmedInWithin).Count() >= HemmedInBy)
        {
            loss *= 2;
            blow += _options.HemmedInMargin;
            why += ", hemmed in";
        }

        return (loss / 100 * max, blow / 100 * max, why);
    }

    // The bosses near that are fought for themselves: the super uniques and the acts' own.
    internal static IReadOnlyList<Monster> NamedBosses(IEnumerable<Monster> enemies, Point at) =>
        [.. enemies.Where(m => at.DistanceTo(m.Position) <= BossReach && (m.Type is MonsterType.SuperUnique || ActBosses.Contains(m.Class)))];

    // What the hardest boss near takes a second, percent; null with none near.
    private double? BossNear(SurvivalContext c)
    {
        var bosses = NamedBosses(c.Enemies, c.Position);
        return bosses.Count == 0 ? null : bosses.Any(m => ActBosses.Contains(m.Class)) ? _options.ActBossLoss : _options.SuperUniqueLoss;
    }

    // How long after a landing clear of them no other is made on the way to town: a portal's opening and the way into it, with room.
    private static readonly TimeSpan HopOnTheWay = TimeSpan.FromSeconds(5);

    // How long a hop away from a boss with nothing to drink stands for the next: the way to town after it.
    private static readonly TimeSpan HopWithoutDrink = TimeSpan.FromSeconds(30);

    // Every boss near is at AllButDead of its life or under it, in the game's percent (rounded down: 0 still lives).
    private static bool BossAllButDead(SurvivalContext c) =>
        NamedBosses(c.Enemies, c.Position).All(m => m.LifePercent <= AllButDead);

    // What a character at the level of the quest takes off an act boss in a second (Duriel went from 10 % to 0 % in two, run3862
    // 17:52:19-21), with room to spare, and that second.
    private const int AllButDead = 2;
    private static readonly TimeSpan LastCasts = TimeSpan.FromSeconds(1);

    // How much longer than leaving the game takes a boss may still live to be finished instead: the character stands under the same blows in the game's menu.
    private const double LongerThanLeaving = 0.7;

    // How long the character is under their blows on the way to town: through their own portal where the character fights from it, else a new one.
    private double WayToTown(SurvivalContext c)
    {
        var opened = Seconds(_options.PortalTakes);
        return WayToStandingPortal(c) is not { } standing ? opened : c.TownPortals > 0 ? Math.Min(standing, opened) : standing;
    }

    // The first steps to a portal are in what the click and the step through it take: 0.7 s at one in ten up to 3 steps off (35 ways in), 0.5 at 4 to 6
    // (23), 0.85 at 7 to 9 (13), 0.9 at 10 to 14 (7); the runs 3900 to 3970, 24 December 2026.
    private const int StepsInTheClick = 6;

    // The same through their own portal standing in a hit-and-run level, on foot or by one teleport; null with none.
    private double? WayToStandingPortal(SurvivalContext c) =>
        !c.InHitAndRunLevel || c.OwnPortalDistance is not { } steps ? null
        : Math.Min(Math.Max(0, steps - StepsInTheClick) / _options.RunSpeed, c.OwnPortalOneHopOff ? Seconds(_options.HopTakes) : double.PositiveInfinity) + Seconds(_options.StandingPortalTakes);

    // (The part of all their life lost a second, shut in, that is the boss's own blow and not a poison or a burn wearing off.)
    private const double StruckShutIn = 0.10;

    // Through their own open portal this near is as quick a way out as the game's menu, and keeps what was killed dead: whatever is weighed, never the menu there.
    // (Of 254 ways in from up to 5 steps off the character was away in 0.28 to 0.5 s at the median, by how busy they were, and 0.75 s at one in ten; of 798 Saves and Exits in 0.46 s, 0.51 at
    // one in ten; 2 of 1946 ways in failed. 21 of 108 games given up stood beside their portal so; the last, 25 dead in the Chaos Sanctuary's hall and the portal 2 off, run4499 07:27:43,
    // 30 December 2026.)
    // (Seven, not five: away in 0.42 s at the median from 6 off and 0.56 from 7, of 50 ways in each. Twice the High Council's fight was given up a hair over five steps off the portal, most of
    // the council dead or worn down; run4578 08:45:38 and run4581 09:20:47, 31 December 2026.)
    private const int BesidePortal = 7;

    private static bool IsBesideOpenPortal(SurvivalContext c) => c.InHitAndRunLevel && !c.OwnPortalRises && c.OwnPortalDistance <= BesidePortal;

    private static bool PortalClose(SurvivalContext c) => c.InHitAndRunLevel && (c.OwnPortalDistance <= StepsToOwnPortal || c.OwnPortalOneHopOff);

    // Nearly all that was lost of late was one blow, and the way to their own portal leaves them alive should it come once more: it is a blow, not what every second of
    // the way takes. (One Meteor's worth in the High Council's courtyard, 97 % to 62 % within 81 ms after a second without a scratch, the portal 21 steps off: 562 a second
    // over the 2.4 s to it, the game left, and the four of the council killed that visit and the last ones back again; run4360 16:40:12, 28 December 2026.)
    private bool OutlivesOneMore(SurvivalContext c, VitalDemand v)
    {
        if (!PortalClose(c) || c.BurstersAbout || c.BurstKills || c.States.Any(DangerousCurses.Contains) || WayToStandingPortal(c) is not { } way || c.OwnPortalBeset())
            return false;
        return LeftAfterOneMore(c, v, way) >= v.Max * _options.BlowBesideOwnPortal / 100;
    }

    // The same where a portal is opened first, no boss near: a good share of their life kept, and more while cursed, as the next blow may be the first the curse counts for. Judged again
    // on the way, and the game left then if it gets worse.
    // (77 % to 54 % by a Venom Lord in the Chaos Sanctuary, 80 more in the 3 s before: taken for 319 a second, the game left with 11 scrolls carried, and some fifty dead in it back again;
    // run4495 05:38:11, 30 December 2026.)
    private bool OpensAfterOneBlow(SurvivalContext c, VitalDemand v) =>
        c.TownPortals > 0 && !c.BurstersAbout && !c.BurstKills
        && LeftAfterOneMore(c, v, Seconds(_options.PortalTakes)) >= v.Max * (c.States.Any(DangerousCurses.Contains) ? LeftCursed : LeftAmongMany);

    private const double LeftCursed = 0.25;

    // What is left after the hardest blow of the last seconds once more and all else as before over <way> seconds; nothing when it was not nearly all one blow.
    private static double LeftAfterOneMore(SurvivalContext c, VitalDemand v, double way)
    {
        List<LifeReading> late = [.. c.LifeSeen.Where(r => c.Now - r.At <= OneBlowOver)];
        if (late.Count < 2 || (late[^1].At - late[0].At).TotalSeconds < 1)
            return 0;
        double PointsOf(LifeReading r) => r.LifePoints is { Max: > 0 } points ? points.Points * v.Max / points.Max : r.Life / 100.0 * v.Max;
        var falls = late.Zip(late.Skip(1), (a, b) => Math.Max(0, PointsOf(a) - PointsOf(b))).ToList();
        var (hardest, all) = (falls.Max(), falls.Sum());
        var rest = (all - hardest) / (late[^1].At - late[0].At).TotalSeconds;
        return hardest >= all * MostOfIt ? v.Points - hardest - rest * way : 0;
    }

    // Over how long the blow is looked for, and the share of all that was lost then that makes it one blow and not a fight's.
    private static readonly TimeSpan OneBlowOver = TimeSpan.FromSeconds(3);
    private const double MostOfIt = 0.8;

    // The weakest rejuvenation in the belt that brings them out of danger, else the strongest; null with none.
    private Item? RejuvenationFor(SurvivalContext c, VitalDemand v, double losing)
    {
        var potions = InBelt(c, PotionType.Rejuvenation).OrderBy(p => p.Effect.AtOnce).ToList();
        // (Out of danger: above half their life, after two seconds more of what the character loses.)
        var wanted = v.Max / 2 + 2 * losing - v.Points;
        var enough = potions.FindIndex(p => v.Max * p.Effect.AtOnce / 100 >= wanted);
        return potions.Count == 0 ? null : potions[enough < 0 ? ^1 : enough].Potion;
    }

    // How near a monster strikes through their curse soon.
    private const int CurseReach = 10;

    // How much more is kept while cursed: by how many there are to hit them through it, and whether one hits hard alone.
    private int CurseMarginFor(IReadOnlyCollection<Monster> about) =>
        about.Count >= _options.CurseCrowd || about.Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Champion) ? _options.CurseMargin
        : about.Count * 2 >= _options.CurseCrowd ? _options.CurseMargin / 2
        : 0;

    // ----------------------------------------------------------------------------------------------- the potions over time

    private SurvivalDecision DrinkOverTime(SurvivalContext c, VitalDemand life)
    {
        // Mana potions only with monsters within 25 (for the spells of a fight): mana spent teleporting comes back on
        // its own, and a potion is not drunk just to teleport on.
        var fighting = InAFight(c);
        var caster = UsesMana(c);
        var mana = ManaDemand(c);
        // A caster nearly out of mana cannot fight back at all: mana before healing while life holds (at 1% mana with
        // life near 70% the character drank healing, walked up to the High Council without a spell, and died).
        var dry = fighting && (c.Mana < ManaFirstBelow || c.OutOfMana);
        if (dry && caster && c.Life >= 50 && Choose(c, _mana, PotionType.Mana, mana) is { } first)
            return first;
        if (Choose(c, _life, PotionType.Healing, life) is { } healing)
            return healing;
        if (KeptAtWork(c, life) is { } steady)
            return steady;
        // Low, with nothing over time left to drink or at work: a rejuvenation, monsters about or not.
        if (life.Percent < RejuvenateBelow / 2 && life.Working.Rate <= 0 && !InBelt(c, PotionType.Healing).Any()
            && c.Now - c.Timers.LastRejuvenation >= _options.RejuvenationShows && RejuvenationFor(c, life, life.Loss) is { } rejuvenation)
            return new SurvivalDecision(SurvivalAction.DrinkRejuvenation, "no healing potion left") { BeltPotion = rejuvenation, Emergency = true, Need = PotionType.Healing };
        if (!fighting)
            return SurvivalDecision.Continue;
        if (Choose(c, _mana, PotionType.Mana, mana) is { } filling)
            return filling;
        // Dry for a second with a mana potion at work: it is burned or spent as fast as it comes, and a rejuvenation's third of it, there at once,
        // is some hammers. (Apparitions burned all of Aldren's: 12 s of swings that do nothing to a ghost, life 89 % to 55 %, eight
        // rejuvenations in the belt; run4128 00:53:43-55, 26 December 2026.)
        if (dry && caster && c.Life <= FitsARejuvenation && StaysDry(c) && c.EnemiesWithin(BurnedAmong).Any() && RejuvenationsHeld(c) > KeptForOwnLife
            && c.Now - c.Timers.LastRejuvenation >= _options.RejuvenationShows && RejuvenationFor(c, life, 0) is { } atOnce)
            return new SurvivalDecision(SurvivalAction.DrinkRejuvenation, "out of mana, and the mana potion does not keep up") { BeltPotion = atOnce, Emergency = true, Need = PotionType.Mana };
        // The same with no rejuvenation to spare, a burner of it at the character and their own portal near: home for all of it, not potion after potion burned beside it.
        // (Ismail Vilehand at arm's length: 24 s with a spear every third second, the portal four steps off, three potions gone; run4582 09:47:29-09:47:53, 31 December 2026.)
        if (dry && caster && !c.SwingsWithoutMana && c.ManaDrainers > 0 && mana.Working.Rate > 0 && StaysDry(c) && c.EnemiesWithin(BurnedAmong).Any() && PortalClose(c) && ToTownForMana(c))
            return new SurvivalDecision(SurvivalAction.Retreat, $"Mana is at {c.Mana}%, burned as fast as the potion brings it: to town for mana, by portal (what was killed stays dead).") { FleeToTown = true, ForMana = true };
        // Among several that drain it, the last potion drunk and under a half: gone with the next touch or two, by when they are all about the character.
        // (Osmund among the ghosts of three unique packs in the Tower Cellar, 34 % and no potion left, their portal 28 steps off: ten seconds on, seventeen of them about, none
        // of it left and 100 % of their life to dead in 2 s; run4573 06:53:44-06:53:54, 31 December 2026.)
        if (caster && !c.SwingsWithoutMana && c.ManaDrainers >= DryAmongPack && c.Mana < DrainedBelow && mana.Working.Rate <= 0 && !InBelt(c, PotionType.Mana).Any()
            && !Items.BeltNeeds.RefillsFrom(c.Belt, c.Carried, PotionType.Mana) && ToTownForMana(c))
            return new SurvivalDecision(SurvivalAction.Retreat, $"Mana is at {c.Mana}%, no mana potion left and {c.ManaDrainers} about that drain it: to town for mana, by portal (what was killed stays dead).") { FleeToTown = true, ForMana = true };
        if (!dry || !caster || mana.Working.Rate > 0 || InBelt(c, PotionType.Mana).Any())
            return SurvivalDecision.Continue;
        // No mana potion left at all: a caster cannot fight, so a rejuvenation (it fills mana too), of those beyond the ones kept
        // for their life. (In the City of the Damned two went so in nine seconds at 97% and 100% life, the only two the character had.)
        // (The last one not shown yet: the next is a moment off, nothing to leave for. Osmund, 2 s after one, went to town for mana with four
        // rejuvenations on them, and drank the next a second later, the portal already asked for; run4114 20:58:20-23, 25 December 2026.)
        if (RejuvenationsHeld(c) > KeptForOwnLife && RejuvenationFor(c, life, 0) is { } both)
        {
            return c.Now - c.Timers.LastRejuvenation < _options.RejuvenationShows
                ? SurvivalDecision.Continue
                : new SurvivalDecision(SurvivalAction.DrinkRejuvenation, "no mana potion left") { BeltPotion = both, Emergency = true, Need = PotionType.Mana };
        }

        // Some in the bag: the belt is filled from it (BeltRunsDry in a fight, the upkeep on the way), nothing to wait or leave for.
        if (Items.BeltNeeds.RefillsFrom(c.Belt, c.Carried, PotionType.Mana))
            return SurvivalDecision.Continue;
        // Nothing to drink for it and no monster near: mana comes back on its own (wait for it). With monsters near, on: want
        // of mana alone is nothing to leave for; their life is, by its own controller.
        // (Not while the character is being hit, nor with a monster within 20: Death Maulers reach further than 10, and the character stood
        // in this wait 24 s among them, 55% to dead, no potion drunk.)
        // (Not one whose weapon fights on here: a Warlock of level 3 stood 25 s in the Den of Evil for mana, run3608 19
        // December 2026, whose dagger killed a Fallen a round.)
        // (Nor with a boss shot at from beyond that: every bolt their mana pays for is life off it.)
        if (c.OutOfMana && !c.Retreating && !c.SwingsWithoutMana && !c.EnemiesWithin(20).Any() && !BossShotAt(c))
            return new SurvivalDecision(SurvivalAction.WaitForMana, $"Mana is at {c.Mana}% and no mana potion is left: waiting for it to come back.") { Need = PotionType.Mana };
        // Among them with none to cast and nothing to drink for it, one whose weapon does not fight on here: to town by portal
        // for mana potions, what was killed staying dead, not stood among them unable to fight back. Not twice within a minute,
        // as the flight to heal. (Run3815, 19:00:21-19:00:54, 21 December 2026: Kessra, a Trap Assassin of level 14, at 0 to
        // 3 mana of 71 for 33 s in Radament's Sewers, "no shot" at Radament with 10 monsters about, their life 77% to 35%, then
        // the game left and the Sewers came back whole, five tries in 15 minutes.)
        // (A weapon that fights on fights one at a time: a build from afar does not walk into a pack to swing. Run3816,
        // 19:47:20-19:47:26: at 1 mana among 5 to 9 Burning Dead in Tal Rasha's Tomb, "not walking into them", no swing.)
        // (Out of mana is one cast of their cheapest attack or none, not only under 5%: Thornwyn, a Druid of level 6 with 30
        // mana, stood at 3 and 4 (13%, one Firestorm) among 7 in the Dark Wood, five shooting from beyond their reach, life
        // 96% to 26% in five seconds, and the game was left, run3847 08:45:03-12, 22 December 2026.)
        // (Nor does it swing at a boss: the Grand Vizier of Chaos fought for 80 s at 6% mana, their portal standing; run3874, 21:21:57.)
        // (Never on Arreat Summit: the Ancients stand whole again once it is left, so a trip there only loses what was
        // done, and between two casts the character bashes; their life is watched as ever. Brakka left with one Ancient dead, one at 7 % and 75 % life;
        // run4151 08:08:54, 26 December 2026. A caster neither, who keeps away from them while the mana comes back: Ysmira left with two of them dead, Korlic alone at 23 %
        // and 42 % life; run4279 21:22:17, 27 December 2026.)
        if (c.OutOfMana && (!c.SwingsWithoutMana || c.Fights is not CombatKind.Melee
                && (c.EnemiesWithin(DryAmong).Count() >= DryAmongPack || c.EnemiesWithin(DryAmong).Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique)))
            && c.EnemiesWithin(DryAmong).Any() && ToTownForMana(c))
            return new SurvivalDecision(SurvivalAction.Retreat, $"Mana is at {c.Mana}%, no mana potion left and {c.EnemiesWithin(20).Count()} monsters about: to town for mana, by portal (what was killed stays dead).") { FleeToTown = true, ForMana = true };
        return SurvivalDecision.Continue;
    }

    // Whether a trip to town for mana may be made: a portal near or one to open, not twice within a minute, and never where the fight begins anew.
    private static bool ToTownForMana(SurvivalContext c) => !c.Retreating && !c.Area.BeginsAnew()
        && (PortalClose(c) || c.TownPortals > 0 && c.Now - c.Timers.LastFleeToTown > TimeSpan.FromMinutes(1));

    // The share of their mana under which it is as good as gone among those that drain it.
    private const int DrainedBelow = 50;

    // A fight that mana is drunk for: monsters within 25, or a boss as far off as it is shot at. (Mephisto, kept across the moat, stands
    // 26 to 32 away: the last mana potion stayed in the belt for two and a half minutes at 0 to 5 % mana, a Fire Bolt every 1.3 s, and was
    // drunk the moment it came to 25; run3994 11:01:42-11:04:13, 24 December 2026.)
    private static bool InAFight(SurvivalContext c) => c.EnemiesWithin(25).Any() || BossShotAt(c);

    private static bool BossShotAt(SurvivalContext c) =>
        c.EnemiesWithin(BossShotFrom).Any(m => m.Type is MonsterType.SuperUnique || ActBosses.Contains(m.Class));

    /// <summary>How far off a boss is fought from: a bolt's flight, across Mephisto's moat with room to spare.</summary>
    public const int BossShotFrom = 35;

    /// <summary>How near the monsters are among which a character out of mana does not stand.</summary>
    public const int DryAmong = 20;

    /// <summary>The monsters within 20 among which a caster's weapon no longer stands in for their mana.</summary>
    public const int DryAmongPack = 3;

    // Struck by a boss, one is at work all along from early on: the fight goes on until the boss is dead, its blows come in bursts no potion answers, and what is healed between them is what
    // the next one is lived through with.
    // (The Ancients took 1,675 life in 24 s, 70 a second; two potions of 47 a second were drunk, the first at 68 %, and the game was left with Korlic dead, Talic at 5 % and twelve
    // potions in the bag; run4677 13:15:10-13:15:34, 2 January 2027.)
    private SurvivalDecision? KeptAtWork(SurvivalContext c, VitalDemand life)
    {
        if (life.Percent >= SteadyBelow || life.Hardest < life.Max * StruckByABoss || life.Working.Seconds > Seconds(_options.Life.Onset) || NamedBosses(c.Enemies, c.Position).Count == 0
            || c.Belt.Items.Concat(c.Carried).Count(i => i.IsHealingPotion) < EnoughToKeepOneAtWork)
            return null;
        return InBelt(c, PotionType.Healing).OrderByDescending(p => p.Effect.Amount / Math.Max(1, p.Effect.Seconds)).Select(p => p.Potion).FirstOrDefault() is { } strongest
            ? new SurvivalDecision(SurvivalAction.DrinkHealing, $"{NameOf(strongest)}, struck by a boss and none at work") { Need = PotionType.Healing, BeltPotion = strongest }
            : null;
    }

    // The life (percent) below which one is kept at work against a boss, the share of it a second of its blows takes at the least, and how many healing potions, belt and bag, make it
    // no want later: one lasts some ten seconds, a boss up to a minute.
    private const double SteadyBelow = 90, StruckByABoss = 0.05;
    private const int EnoughToKeepOneAtWork = 4;

    // The weakest potion of the belt that, with those at work, gives what is needed; the strongest when none does; null when
    // what works already will do, or nothing the character has gives more.
    private SurvivalDecision? Choose(SurvivalContext c, VitalController controller, PotionType kind, VitalDemand v)
    {
        var settings = controller.Settings;
        var running = v.Working.Rate;
        if (v.Needed <= running || v.Percent >= settings.Wanted)
            return null;
        // (One that is nearly over is followed by the next; else another has to heal faster, not longer.)
        var nearlyOver = v.Working.Seconds <= Seconds(settings.Onset);
        var missing = v.Max - v.Points - v.Working.Amount;
        var choices = InBelt(c, kind)
            .Select(p => (p.Potion, p.Effect, v.Working.With(p.Effect).Rate))
            .Where(p => nearlyOver || p.Rate >= running * (1 + settings.WorthMore))
            // (None wasted: what it gives has room, the loss while it works with it, unless the character is low already.)
            .Where(p => v.Percent < settings.DrinkBelow || p.Effect.Amount <= missing + v.Loss * p.Effect.Seconds / 2)
            .OrderBy(p => p.Rate).ToList();
        if (choices.Count == 0)
            return null;
        var enough = choices.FindIndex(p => p.Rate >= v.Needed);
        var (potion, _, rate) = choices[enough < 0 ? ^1 : enough];
        // One from a column the layout plans for another kind first (the mana columns filled with picked-up healing potions),
        // when it does as well: that column empties, and its own kind goes back in at the next refill.
        if (kind == PotionType.Healing && c.HealingSurplus() is { } surplus && choices.Any(p => p.Potion.Class == surplus.Class && p.Rate >= rate))
            potion = surplus;
        var of = kind == PotionType.Mana ? "mana" : "life";
        var strength = enough < 0 ? $"the strongest in the belt, gives {rate:F0}" : choices.Count - enough > 1 ? $"the weakest that keeps up, gives {rate:F0}" : $"it gives {rate:F0}";
        return new SurvivalDecision(kind == PotionType.Mana ? SurvivalAction.DrinkMana : SurvivalAction.DrinkHealing,
            $"{NameOf(potion)}, losing {v.Loss:F0} {of} a second, needs {v.Needed:F0}: {strength}") { Need = kind, BeltPotion = potion };
    }

    // The potions of a kind the character can drink with a key now, and what each gives them.
    // On a way out: the rejuvenations in the belt, none in reach of a key told (one left there at 33 % in the Chaos Sanctuary,
    // run2735 05:34:51, is to be explained). Empty with none in the belt.
    private string Rejuvenations(SurvivalContext c)
    {
        var all = c.Belt.Items.Where(i => i.IsPotionOf(PotionType.Rejuvenation)).ToList();
        return all.Count == 0 ? "" : $" ({all.Count} rejuvenations in the belt, {InBelt(c, PotionType.Rejuvenation).Count()} at hand; at {string.Join(", ", all.Select(i => $"{i.Position.X},{i.Position.Y}"))})";
    }

    // Every rejuvenation the character has: all the belt's rows, and the bag's, which fill the belt as its own are drunk.
    // (Not those at hand, one a column: a belt keeps its four in one column, which counted as one, never more than the two kept. No
    // rejuvenation was ever drunk for mana, and Osmund left Tal Rasha's Tomb at 9 % mana with four in the belt and three in the
    // bag; run4110 19:06:36, 25 December 2026.)
    private static int RejuvenationsHeld(SurvivalContext c) => c.Belt.Items.Concat(c.Carried).Count(i => i.IsPotionOf(PotionType.Rejuvenation));

    // The potions of a kind at hand: the belt's lowest row, which the keys drink from.
    private IEnumerable<(Item Potion, PotionEffect Effect)> InBelt(SurvivalContext c, PotionType kind)
    {
        foreach (var item in c.Belt.Items)
        {
            if (item.IsPotionOf(kind) && item.Position is { Y: 0, X: >= 0 and <= 3 } && _effects.Of(item.Class, c.Class) is { } effect)
                yield return (item, effect);
        }
    }

    // ----------------------------------------------------------------------------------------------- poison and cold

    // Poisoned again within the half minute of the last antidote, by enough to matter: another from the belt, which ends the poison there and then.
    // (Andariel's in Hell, 64 s of it at 37 a second after one antidote: four of six visits ended in a way home to be cured, at 52 to 81 % of
    // their life; run4193 23:17:53-23:20:23, 26 December 2026. What it does: "cures poison", +50 % resistance for 30 s, Maxroll "Potions".)
    private SurvivalDecision? CureOfALongPoison(SurvivalContext c, VitalDemand v) =>
        c.Belt.FindPotion(PotionType.Antidote) is { } antidote && c.Now - c.Timers.LastAntidote > CureShows
        && PoisonDrain(c) * PoisonLeft(c) >= v.Max * LongPoison
        && !c.BurstKills && v.Points - Math.Max(v.Loss, v.Burst) > 0
            ? new SurvivalDecision(SurvivalAction.DrinkAntidote, $"poisoned for up to {PoisonLeft(c):F0} s more at {PoisonDrain(c):F0} a second") { BeltPotion = antidote }
            : null;

    // The least a poison still takes, of all their life, to be worth an antidote, and how long one is waited for to show in what is read:
    // what poisons them again meanwhile is not told from what it has not cured yet.
    private const double LongPoison = 0.25;
    private static readonly TimeSpan CureShows = TimeSpan.FromSeconds(2);

    private SurvivalDecision? AgainstPoisonOrCold(SurvivalContext c)
    {
        // Poisoned and hurt (Andariel's breath, a spider's bite): an antidote from the inventory, which cures it and
        // resists poison for 30 seconds; one at a time.
        // Also, whatever the states read, when a boss whose hits poison (Andariel) is near and the character is hurt: the
        // antidote's resistance takes most of the poison before it lands.
        var poisoned = c.States.Contains(StateId.Poison);
        var poisonBoss = c.Life < 90 && c.EnemiesWithin(12).Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique && _poisons(m.Class));
        // (For poison alone, one in the inventory only with nothing near: the panel opened for it, the character stands still for over a
        // second. Run 2636: 71% beside ten monsters in the Sewers, the panel opened, dead before it closed; in 742 runs' logs
        // 32 of 148 antidotes were followed by a death or a flight from the game within 8 s. The belt's healing goes on.)
        var antidoteAtHand = c.Belt.FindPotion(PotionType.Antidote) is not null || !c.EnemiesWithin(AntidoteClearOf).Any();
        if ((poisoned && c.Life < 85 && antidoteAtHand || poisonBoss) && c.Now - c.Timers.LastAntidote > TimeSpan.FromSeconds(30) && HasPotion(c, PotionType.Antidote))
            return new SurvivalDecision(SurvivalAction.DrinkAntidote, poisoned ? "poisoned" : "a poisoning boss near") { BeltPotion = c.Belt.FindPotion(PotionType.Antidote) };

        // (Mephisto's freezing bolt at 17 % cold resistance: 72 % of Kessra's life in one, 45 % and 44 % in two more; run4098 15:41:15-15:42:16,
        // 25 December 2026. The potion: +50 cold resistance, +10 to its cap, for 30 s; Fextralife's "Thawing Potion".)
        // Duriel, Mephisto (a boss with a cold aura or cold blows) close: a thawing potion, which resists cold for a while
        // (half their Holy Freeze's and their blows' cold), drunk again once its state is gone.
        if (Wanted(c, StateId.Thawing, c.Timers.LastThawing)
            && c.EnemiesWithin(20).FirstOrDefault(m => m.Class is MonsterId.Duriel or MonsterId.Mephisto) is { } cold && HasPotion(c, PotionType.Thawing))
            return new SurvivalDecision(SurvivalAction.DrinkThawing, $"{cold.Class} near") { BeltPotion = c.Belt.FindPotion(PotionType.Thawing) };
        // (Before the first of it where cold does more to them than the game means it to: at -37 % one Blizzard of a Heirophant's at Travincal in Hell
        // took 94 % to 62 % of Ysmira's life and the next the rest, run4218 04:36:56-04:37:01, 27 December 2026. From the belt, as below.)
        if (Wanted(c, StateId.Thawing, c.Timers.LastThawing)
            && c.ColdResist - (c.States.Contains(StateId.Thawing) ? PotionResists : 0) - GearValue.ResistPenalty(c.Difficulty ?? Difficulty.Normal) < ColdBites
            && c.Belt.FindPotion(PotionType.Thawing) is { } ahead && c.EnemiesWithin(ColdFrom).FirstOrDefault(m => CastsCold(m.Class)) is { } caster)
            return new SurvivalDecision(SurvivalAction.DrinkThawing, $"{caster.Class} casts cold") { BeltPotion = ahead };
        // (Chilled and losing, whoever shoots: Bone Mages took 62 % of Kessra's life in 7 s at 17 % cold resistance, run4102 16:56:36-16:56:43,
        // 25 December 2026. From the belt only: a key, not a panel opened under fire.)
        if (c.States.Contains(StateId.Cold) && Wanted(c, StateId.Thawing, c.Timers.LastThawing)
            && c.Belt.FindPotion(PotionType.Thawing) is { } warm
            && c.LifeSeen.Where(l => c.Now - l.At <= ColdOver).Select(l => l.Life).DefaultIfEmpty(c.Life).Max() - c.Life >= ColdLoss)
            return new SurvivalDecision(SurvivalAction.DrinkThawing, "chilled and losing life") { BeltPotion = warm };
        return null;
    }

    // Nearly out of stamina, nothing near to strike them while the bag is open: a stamina potion, before they can only walk.
    // (Across the Spider Forest in Hell Kessra ran 501 of it down to nothing: 7 of 13 steps back after 15:41 were made at a walk, with 0 or 1 left, and two of the flights out of the
    // game followed; run4440 15:46:17 and 15:48:06, 29 December 2026. The potion: all of it back, and none lost for 750 frames, misc.txt's vps.)
    private static SurvivalDecision? AgainstWeariness(SurvivalContext c) =>
        c.Stamina < Weary && !c.Retreating && !c.EnemiesWithin(c.States.Contains(StateId.CloakOfShadows) ? BesideThem : AntidoteClearOf).Any() && HasPotion(c, PotionType.Stamina)
            ? new SurvivalDecision(SurvivalAction.DrinkStamina, $"{c.Stamina}% stamina")
            : null;

    // As near as one stands who strikes the character though blinded. (The Suckers' bites took 467 of 502 stamina in 4 s of a fight under Cloak of Shadows, and the steps back after it were
    // made at a walk with a potion of it in the bag; run4443 16:43:30-16:43:49, 29 December 2026.)
    private const int BesideThem = 5;

    // The percent of their stamina under which a potion of it is drunk: little of it is wasted, and some is left to run on till nothing is near.
    private const int Weary = 25;

    // ----------------------------------------------------------------------------------------------- gold farming

    // Gold farming with no healing potion left in the belt: to town to be healed for nothing once half their life is gone (close
    // to dying the ways out above have it already).
    // (Out of mana alone is no reason to leave: a mana potion carried is drunk, and with no monster near the mana comes
    // back on its own in less time than a new game takes. Before, the character left at 87% life with nothing in sight to flee, 600
    // games in two days of it.)
    private SurvivalDecision FarmWithoutHealing(SurvivalContext c)
    {
        if (c.Retreating)
            return SurvivalDecision.Continue;
        // (Sooner between two fights, where the monsters strike harder: Ysmira hopped on at 65 % with nothing to drink, and eight Bone Archers left 22 % of it
        // within 2 s; run4228 06:58:54-06:59:03, 27 December 2026.)
        if (c.Life >= FarmHomeBelow && c.Life < _options.FarmHomeBetweenFights.For(c.Difficulty) && c.TownPortals > 0 && !c.EnemiesWithin(NearAFarmer).Any())
            return new SurvivalDecision(SurvivalAction.Retreat, $"Life {c.Life}%, nothing near: no potions while gold farming, to town to heal before the next fight.");
        if (c.Life < FarmHomeBelow)
            return c.TownPortals == 0
                ? new SurvivalDecision(SurvivalAction.LeaveGame, $"Life {c.Life}%, mana {c.Mana}%, no potions while gold farming and no town portal.")
                : new SurvivalDecision(SurvivalAction.Retreat, $"Life {c.Life}%, mana {c.Mana}%: no potions while gold farming, to town to heal.");
        if (InAFight(c) && Choose(c, _mana, PotionType.Mana, ManaDemand(c)) is { } mana)
            return mana;
        return c.Mana < 10 && UsesMana(c) && !c.SwingsWithoutMana && !c.EnemiesWithin(20).Any()
            ? new SurvivalDecision(SurvivalAction.WaitForMana, $"Mana is at {c.Mana}% and nothing is near: waiting for it to come back.") { Need = PotionType.Mana }
            : SurvivalDecision.Continue;
    }

    // ----------------------------------------------------------------------------------------------- what is read

    private static VitalDemand Demand(SurvivalContext c, VitalController controller, Func<LifeReading, VitalReading?> points, Func<LifeReading, double> percent)
    {
        // (Where only the percent is known, of an unremarkable life. A reading of another whole, gear changed or a level gained,
        // is no loss: dropped.)
        VitalReading Read(LifeReading reading) => points(reading) ?? new VitalReading(reading.At, percent(reading) / 100 * UnknownMax, UnknownMax, null);
        var now = Read(c.Vitals ?? new LifeReading(c.Now, c.Life));
        List<VitalReading> readings = [.. c.LifeSeen.Where(r => r.At < now.At).Select(Read).Where(r => r.Max == now.Max), now];
        return controller.Follow(readings, c.Drunk, c.Class);
    }

    private static double Seconds(TimeSpan time) => time.TotalSeconds;

    private static string NameOf(Item potion) => potion.Info is { Name.Length: > 0 } info ? info.Name : potion.Class.ToString();

    private static bool UsesMana(SurvivalContext c) => c.UsesMana ?? CharacterProfileProvider.Default.For(c.Class).UsesMana;

    // A build that keeps away from the monsters it fights (the kinds the fight's keeping away is for).
    private static bool FightsFromAfar(SurvivalContext c) =>
        ForCombatKinds.RangedKinds.Contains(c.Fights ?? CharacterProfileProvider.Default.For(c.Class).Style.Kind);

    // A potion of the kind: in the belt's bottom row (a key), else in the inventory (the antidotes and the thawing potions).
    private static bool HasPotion(SurvivalContext c, PotionType type) =>
        c.Belt.FindPotion(type) is not null || c.Carried.Any(i => i.Location == ItemLocation.Inventory && i.IsPotionOf(type));

    // How far off what shoots at them may be, and what share of their life lost a second says that something does.
    // (The context's enemies are read that far out: the SurvivalContextReader.)
    internal const int ShotFrom = 45;
    private const double ShotAtLoss = 0.05;

    // The monsters that near can strike them within the second.
    private const int AboutCharacter = 15;

    // So many about take what a rejuvenation gives as fast as it gives it.
    private const int Horde = 10;

    // Chilled, and this many points of life lost within that time: the cold is worth a thawing potion.
    private const int ColdLoss = 10;

    // One more of a potion that resists for a while: none at work and none just drunk, or the one at work about to end.
    // (Thirty seconds after the first, among Baal's cold mages in Hell at -13 % without it, 78 % to 19 % life within the 2 s before the next was drunk: out of the game in the
    // second wave; run4294 01:40:36-01:40:39, 28 December 2026.)
    private static bool Wanted(SurvivalContext c, StateId potion, DateTime last) =>
        c.Now - last is var since && (c.States.Contains(potion) ? since >= Lasts - RenewedBefore && since <= Lasts : since > TimeSpan.FromSeconds(10));

    // How long a thawing potion or an antidote works (misc.txt's len for both: 750 frames, 25 a second), how much it resists (its calc1), and how long before its end the
    // next is drunk: a look, a key and the drink.
    private static readonly TimeSpan Lasts = TimeSpan.FromSeconds(750 / 25.0), RenewedBefore = TimeSpan.FromSeconds(2);
    private const int PotionResists = 50;

    // Under this much cold resistance a thawing potion is drunk as soon as one that casts cold is within that many steps.
    private const int ColdBites = 0, ColdFrom = 30;
    private static readonly TimeSpan ColdOver = TimeSpan.FromSeconds(3);

    // How near a boss counts for the hit and run.
    private const int BossReach = 30;

    // How many that near are too many to fight or hop out of.
    private const int HemmedInBy = 6, HemmedInWithin = 5;

    // Their own portal a few steps off.
    private const int StepsToOwnPortal = 40;

    // From here down half a rejuvenation (35% at the least) or more is not wasted.
    private const double FitsARejuvenation = 82;

    // Below half their life a rejuvenation (35% at the least) fits whole.
    private const double RejuvenateBelow = 50;

    // Whether they have been too low on mana to fight for the last second, every reading of it.
    private static bool StaysDry(SurvivalContext c)
    {
        var from = c.Now - DryFor;
        return c.OutOfMana && c.LifeSeen.Any(r => r.At <= from)
            && c.LifeSeen.Where(r => r.At >= from).All(r => r.ManaPoints is { } mana && mana.Points * 100 < mana.Max * ManaFirstBelow);
    }

    // How long a mana potion is given to bring a cast, and how near the monsters are that will not wait for it.
    private static readonly TimeSpan DryFor = TimeSpan.FromSeconds(1);
    private const int BurnedAmong = 10;

    // The rejuvenations never drunk for mana alone, nor given to the mercenary.
    internal const int KeptForOwnLife = 2;

    // A caster with less mana than this cannot fight.
    private const int ManaFirstBelow = 15;

    // Gold farming with nothing to drink: to the healer below this.
    private const int FarmHomeBelow = 50;

    // No monster nearer than this: between two fights.
    private const int NearAFarmer = 20;

    // No enemy nearer than this while an antidote is taken from the inventory (an archer's shot reaches that far).
    private const int AntidoteClearOf = 25;

    // Their life (and mana) in points where only the percent is known.
    private const double UnknownMax = 700;
}
