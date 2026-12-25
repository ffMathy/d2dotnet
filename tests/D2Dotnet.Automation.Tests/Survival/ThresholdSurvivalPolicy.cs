using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Data;
using D2Dotnet.Game;

using D2Dotnet.Automation.Survival;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>
/// The survival rules until 2026-12-14, as they were (the SampleBot's DrinkIfNeeded tree of fixed life levels): what the
/// potion controllers are measured against (<see cref="SurvivalSimulationTests"/>). Not used by the bot.
/// </summary>
/// <param name="options">The thresholds.</param>
/// <param name="poisons">Whether a monster class's hits poison (monstats' elements: Andariel).</param>
public sealed class ThresholdSurvivalPolicy(ThresholdOptions options, Func<MonsterId, bool> poisons) : ISurvivalPolicy
{
    /// <summary>The policy with the game's monster table telling which monsters poison.</summary>
    public ThresholdSurvivalPolicy(ThresholdOptions options, GameDatabase data)
        : this(options, id => data.Monsters.Find(id)?.Poisons == true)
    {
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

    /// <summary>The thresholds.</summary>
    public ThresholdOptions Options => options;

    /// <inheritdoc/>
    public SurvivalDecision Evaluate(SurvivalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var c = context;
        var now = c.Now;
        var belt = c.Belt;
        var isTown = c.Area.IsTown();

        // Gold farming drinks the cheap potions it bought too; with none left in the belt it leaves to heal instead.
        if (c.NoPotions && belt.FindPotion(PotionType.Healing) is null && belt.FindPotion(PotionType.Rejuvenation) is null)
            return FleeWithoutPotions(c);

        var life = c.Life;
        var mana = c.Mana;
        var leaveBelowHere = options.LeaveBelow.For(c.Difficulty);

        // Close to dying with monsters about: out of the game (see GameSessionManager.ExitAndRetryAsync), which is at once, so only at a
        // quarter of the life.
        // On the way to town by portal (fleeing a pack): out of the game if it gets that close all the same.
        // (On the way to their own portal standing in a boss's level, a few steps: on down to a tenth, since leaving the
        // game gives the boss all their life back.)
        var leaveBelow = c.InHitAndRunLevel && c.OwnPortalDistance <= 40 ? options.LeaveBelowBesideOwnPortal : leaveBelowHere;
        // Falling fast: 20 or more in the last 2 seconds (Infector of Souls took them from 51% to dead in 2 seconds while
        // the character opened a portal beside them, a healing potion drunk at 35%).
        var fall = c.LifeSeen.Where(l => now - l.At < options.FallingFastWithin).Select(l => l.Life).DefaultIfEmpty(life).Max() - life;
        var fallingFast = fall >= options.FallingFastBy;
        // Beset, nothing is drunk from the inventory: its panel holds them still for over a second, under their blows. (2665
        // runs' logs: within 8 s the character was dead or out of the game after 39% of the rejuvenations taken from it, 15% of the
        // healing and 8% of the mana potions.)
        var beset = fall >= ShotAtFallBy && c.EnemiesWithin(ShotFrom).Any()
            || c.EnemiesWithin(BesetWithin).ToList() is var close && (close.Count >= BesetBy || close.Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Champion || ActBosses.Contains(m.Class)));
        // A rejuvenation before any way out: it heals at once (the character left the game at 24% before Diablo, one in their pack).
        bool CanRejuvenate() => now - c.Timers.LastRejuvenation > TimeSpan.FromSeconds(3) && (belt.FindPotion(PotionType.Rejuvenation) is not null || Carries(c, PotionType.Rejuvenation) && !beset);
        SurvivalDecision Rejuvenate(string why) =>
            new(SurvivalAction.DrinkRejuvenation, why) { BeltPotion = belt.FindPotion(PotionType.Rejuvenation), Emergency = true };

        if ((c.Retreating && (life < leaveBelow || fallingFast && life < 60)) && !isTown && c.EnemiesWithin(15).Any() && CanRejuvenate())
            return Rejuvenate(fallingFast ? "falling fast on the way to town" : "instead of leaving the game on the way to town");
        if (c.Retreating && life < leaveBelow && !isTown && c.EnemiesWithin(15).Any())
            return new SurvivalDecision(SurvivalAction.LeaveGame, $"Life is at {life}% on the way to town.");
        // Their portal standing in a hit-and-run level with a boss close: out at 60% already (the High Council took
        // them from 50% to dead in 3 seconds), at 70% with an act boss (Mephisto's lightning: 65% to dead in 4 seconds,
        // short of a portal 9 steps off); it costs a walk, and the boss keeps what they lost.
        var nearBosses = !c.Retreating && life < options.ActBossRetreatBelow && CanHitAndRun(c)
            ? c.EnemiesWithin(30).Where(m => m.Type is MonsterType.SuperUnique || ActBosses.Contains(m.Class)).ToList()
            : [];
        var bossNear = nearBosses.Any(m => ActBosses.Contains(m.Class)) || (life < options.SuperUniqueRetreatBelow && nearBosses.Count > 0);
        if (bossNear && (life < 50 || fallingFast) && CanRejuvenate())
            return Rejuvenate("a boss near, instead of the way to town");
        if (bossNear)
            return new SurvivalDecision(SurvivalAction.Retreat, $"Life is at {life}% with a boss near; to town through their standing portal.");
        // (Hit from further off, life falling: the Burning Souls' lightning reaches from off the screen. In the Plains of
        // Despair the character was at 2% with none within 15, hopped on, and died 10 s later.)
        var around = c.EnemiesWithin(15).ToList();
        if (around.Count == 0 && fall >= ShotAtFallBy)
            around = c.EnemiesWithin(ShotFrom).ToList();
        if (!c.Retreating && !isTown && around is { Count: > 0 } about)
        {
            var bossClose = about.Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Champion && c.Position.DistanceTo(m.Position) <= 5);
            // Dry: no healing potion in the belt, and fewer than two in the inventory to drink from.
            var beltDry = belt.FindPotion(PotionType.Healing) is null && belt.FindPotion(PotionType.Rejuvenation) is null
                && c.Carried.Count(i => i.Location == ItemLocation.Inventory && (i.IsHealingPotion || i.IsRejuvenationPotion)) < 2;
            // Cursed with one that multiplies what the character takes (Amplify Damage, Decrepify, Lower Resist) and a monster
            // close: 20 more (a cursed unique Afflicted took them from 55% to 1% in a second in Nightmare's Catacombs), less
            // with few plain ones about.
            var cursedClose = c.States.Any(DangerousCurses.Contains) && about.Any(m => c.Position.DistanceTo(m.Position) <= 10);
            var leaveAt = leaveBelowHere + (cursedClose ? CurseMarginFor(about) : 0);
            if (life < leaveAt && CanRejuvenate())
                return Rejuvenate($"{about.Count} monsters about, instead of leaving");
            if (life < leaveAt)
            {
                // Their portal standing in a boss's level: into it (the boss stays hurt), not out of the game (they heal).
                // Only with their own portal a few steps off: a new one takes two seconds to open, too long this low (at
                // 24% among nine in Andariel's level, the character was at 3% before it stood).
                if (c.InHitAndRunLevel && c.OwnPortalDistance <= 15)
                    return new SurvivalDecision(SurvivalAction.Retreat, $"Life is at {life}% with {about.Count} monsters about; to town through a portal (the boss stays hurt).");
                return new SurvivalDecision(SurvivalAction.LeaveGame,
                    $"Life is at {life}% with {about.Count} monsters about{(cursedClose ? ", cursed" : "")}{(bossClose ? ", a boss close" : "")}{(beltDry ? ", the belt dry" : "")}.");
            }

            // Hemmed in, six or more on them and their life going: the next two seconds take the rest, and their blows break
            // off a cast that would get them out. (Nightmare's Plains of Despair: 69% with twelve on them, dead 3 s later.)
            // A rejuvenation first: it heals at once. With their portal a few steps off in a boss's level, into it, as above.
            // For a build that fights from afar only: the others stand in the pack they fight.
            if (life < HemmedInBelow && c.Difficulty is (Difficulty.Nightmare or Difficulty.Hell) && FightsFromAfar(c) && c.EnemiesWithin(HemmedInWithin).Count() >= HemmedInBy)
                return CanRejuvenate() ? Rejuvenate($"hemmed in by {about.Count} monsters")
                    : c.InHitAndRunLevel && c.OwnPortalDistance <= 15 ? new SurvivalDecision(SurvivalAction.Retreat, $"Hemmed in: life is at {life}% with {about.Count} monsters about; to town through their portal (the boss stays hurt).")
                    : new SurvivalDecision(SurvivalAction.LeaveGame, $"Hemmed in: life is at {life}% with {about.Count} monsters about.");

            // Falling fast (a lightning enchanted monster's bolts, a pack's blows): the next second would be too late.
            if (life < 50 && fallingFast)
            {
                // A rejuvenation heals at once (a healing potion only over seconds, too slow for this): one first, and the
                // fight goes on; only without one, or still falling after it, away.
                if (CanRejuvenate())
                    return Rejuvenate($"falling fast with {about.Count} monsters about");

                // With a third of the life left: a town portal, healed in town and back through it, so what was killed
                // stays dead (leaving the game brings the whole level back, and the next try meets the same pack). Not
                // twice within a minute: then out of the game.
                // (With their own portal standing in an act boss's level, any time: a walk into it, and back through it to
                // wear the boss down.)
                var standing = c.InHitAndRunLevel && c.OwnPortalDistance <= 40;
                if (standing || life >= 30 && c.TownPortals > 0 && now - c.Timers.LastFleeToTown > TimeSpan.FromMinutes(1))
                    return new SurvivalDecision(SurvivalAction.Retreat, $"Life is falling fast: {life}% with {about.Count} monsters about; to town to heal.") { FleeToTown = true };

                return new SurvivalDecision(SurvivalAction.LeaveGame, $"Life is falling fast: {life}% with {about.Count} monsters about.");
            }
        }

        // One potion a second at most (the leaving above is checked every time). None in town: the healer heals.
        if (now - c.Timers.LastPotion < TimeSpan.FromSeconds(1) || isTown)
            return SurvivalDecision.Continue;

        // Poisoned and hurt (Andariel's breath, a spider's bite): an antidote from the inventory, which cures it and
        // resists poison for 30 seconds; one at a time.
        // Also, whatever the states read, when a boss whose hits poison (Andariel) is near and the character is hurt: the
        // antidote's resistance takes most of the poison before it lands.
        var poisoned = c.States.Contains(StateId.Poison);
        var poisonBoss = life < 90 && c.EnemiesWithin(12).Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique && poisons(m.Class));
        // (For poison alone, one in the inventory only with nothing near: the panel opened for it, the character stands still for over a
        // second. Run 2636: 71% beside ten monsters in the Sewers, the panel opened, dead before it closed; in 742 runs' logs
        // 32 of 148 antidotes were followed by a death or a flight from the game within 8 s. The belt's healing goes on.)
        var antidoteAtHand = belt.FindPotion(PotionType.Antidote) is not null || !c.EnemiesWithin(AntidoteClearOf).Any();
        if ((poisoned && life < 85 && antidoteAtHand || poisonBoss) && now - c.Timers.LastAntidote > TimeSpan.FromSeconds(30) && HasPotion(c, PotionType.Antidote))
            return new SurvivalDecision(SurvivalAction.DrinkAntidote, poisoned ? "poisoned" : "a poisoning boss near") { BeltPotion = belt.FindPotion(PotionType.Antidote) };

        // Duriel (or another boss with a cold aura or cold blows) close: a thawing potion, which resists cold for a while
        // (half their Holy Freeze's and their blows' cold), drunk again once its state is gone.
        if (!c.States.Contains(StateId.Thawing) && now - c.Timers.LastThawing > TimeSpan.FromSeconds(10)
            && c.EnemiesWithin(20).FirstOrDefault(m => m.Class is MonsterId.Duriel or MonsterId.Mephisto) is { } cold && HasPotion(c, PotionType.Thawing))
            return new SurvivalDecision(SurvivalAction.DrinkThawing, $"{cold.Class} near") { BeltPotion = belt.FindPotion(PotionType.Thawing) };

        // A healing potion heals at a fixed rate for a few seconds (misc.txt: hpregen over len frames); while one works
        // the game holds its rate as stat 74 (ReplenishLife) in the base stats, and another one only makes the healing
        // last longer, not faster (wasted when the first would have done). So: a healing potion below 70% while none
        // works (and not in the moment before its stat shows, 1.5 s). Rejuvenations heal at once and are kept for the act
        // bosses: below 50% with one near when the healing does not keep up (one works already, or none is left), and
        // elsewhere only below 30%, the last way out before leaving the game. Mana below 30%.
        var healingWorks = c.Vitals?.LifePoints?.Forecast is not null || now - c.Timers.LastHealing < TimeSpan.FromSeconds(1.5);
        var actBoss = c.EnemiesWithin(25).Any(m => ActBosses.Contains(m.Class));
        var noHealing = belt.FindPotion(PotionType.Healing) is null
            && !c.Carried.Any(i => i.Location == ItemLocation.Inventory && i.IsHealingPotion);
        // A caster nearly out of mana cannot fight back at all: mana before healing while life holds (at 1% mana with
        // life near 70% the character drank healing, walked up to the High Council without a spell, and died).
        // (Stage 42 of the architecture's migration: a build that lives on mana, their profile's UsesMana, the class's built-in
        // profile when the context does not say; was a Sorceress, a Necromancer or a Warlock.)
        var caster = c.UsesMana ?? CharacterProfileProvider.Default.For(c.Class).UsesMana;
        // A mana potion fills over a few seconds too: not another in the first 3. (Not its ManaPotion state: that stays
        // on long after, and with it no mana potion was drunk at 1% before the High Council.)
        var manaWorks = now - c.Timers.LastMana < TimeSpan.FromSeconds(3);
        // Mana potions only with monsters within 25 (for the spells of a fight): mana spent teleporting comes back on
        // its own, and a potion is not drunk just to teleport on.
        var fighting = c.EnemiesWithin(25).Any();
        PotionType? need = life < (actBoss ? 50 : 30) && (healingWorks || noHealing || life < 30) ? PotionType.Rejuvenation
            : caster && mana < 15 && life >= 50 && !manaWorks && fighting ? PotionType.Mana
            : life < options.HealBelow && !healingWorks ? PotionType.Healing
            : mana < options.ManaBelow && !manaWorks && fighting ? PotionType.Mana
            : null;
        if (need is null)
            return SurvivalDecision.Continue;
        // Out of mana with nothing to drink for it: a caster cannot fight. With no monster near, mana comes back on its
        // own (wait for it); with monsters within 10 subtiles, back to town (the healer restores mana).
        if (need == PotionType.Mana && belt.FindPotion(PotionType.Mana) is null && belt.FindPotion(PotionType.Rejuvenation) is null
            // (Stage 41 of the architecture's migration: a build that lives on mana, their profile's UsesMana; was a Sorceress only.)
            && mana < 5 && !c.Retreating && !isTown && caster
            // (One in the inventory is drunk below instead, unless the character is beset.)
            && !(!beset && c.Carried.Any(i => i.Location == ItemLocation.Inventory && (i.IsManaPotion || i.IsRejuvenationPotion))))
        {
            // Life still good: through a town portal (the level's progress kept, the portal back to it); else out.
            var carried = Carries(c, PotionType.Mana) || Carries(c, PotionType.Rejuvenation);
            if (c.EnemiesWithin(20).Any())
                return life >= 60 && c.TownPortals > 0
                    ? new SurvivalDecision(SurvivalAction.Retreat, $"Mana is at {mana}% with monsters near, and {(carried ? "they leave no time for a potion from the inventory: to town" : "no mana potion is left: to town for more")}.") { Need = need }
                    : new SurvivalDecision(SurvivalAction.LeaveGame, $"Mana is at {mana}% with monsters near, and the belt has no mana potion left.") { Need = need };
            // Not while the character is being hit, nor with a monster within 20: Death Maulers reach further than 10, and the character stood
            // in this wait 24 s among them, 55% to dead, no potion drunk.
            return new SurvivalDecision(SurvivalAction.WaitForMana, $"Mana is at {mana}% and no mana potion is left: waiting for it to come back.") { Need = need };
        }
        // No rejuvenation: a healing potion instead, unless one works already (it would only make that one last longer).
        var healingInstead = need == PotionType.Rejuvenation && !healingWorks;
        // The smallest potion of the kind (minor ones cost next to nothing); the largest only when it is urgent: life
        // below 45%, mana below 15%, or a rejuvenation's place taken by healing.
        var urgent = need == PotionType.Rejuvenation || (need == PotionType.Healing && life < 45) || (need == PotionType.Mana && mana < 15);
        var potion = belt.FindPotion(need.Value, urgent) ?? (healingInstead ? belt.FindPotion(PotionType.Healing, largest: true) : null);
        // A healing potion from a column the layout plans for another kind first (the mana columns filled with picked-up
        // healing potions): that column empties, and its own kind goes back in at the next refill.
        if ((need == PotionType.Healing || healingInstead && potion?.IsHealingPotion != false) && c.HealingSurplus() is { } surplus)
            potion = surplus;
        // None in the belt: one from the inventory (potions picked up while the belt was full wait there).
        if (potion is null && !beset && Carries(c, need.Value))
            return new SurvivalDecision(ActionOf(need.Value)) { Need = need };
        if (potion is null && !beset && healingInstead && Carries(c, PotionType.Healing))
            return new SurvivalDecision(SurvivalAction.DrinkHealing) { Need = need };

        // No mana potion left at all: a caster at under 15% cannot fight, so a rejuvenation (it fills mana too).
        if (potion is null && need == PotionType.Mana && mana < 15 && CanRejuvenate())
            return Rejuvenate("no mana potion left") with { Need = need };
        if (potion is null)
        {
            // In town there is nothing to flee: the healer is the way out.
            if (life < leaveBelowHere && !c.Retreating && !isTown)
                return new SurvivalDecision(SurvivalAction.LeaveGame, $"Life is at {life}% and the belt has no healing potion left.") { Need = need };
            return SurvivalDecision.Continue with { Need = need };
        }

        return new SurvivalDecision(ActionOf(potion)) { Need = need, BeltPotion = potion };
    }

    // Gold farming with no healing potion left in the belt (Bot.FleeWithoutPotions): out to heal.
    // (Out of mana alone is no reason to leave: a mana potion carried is drunk, and with no monster near the mana comes
    // back on its own in less time than a new game takes. Before, the character left at 87% life with nothing in sight to flee, 600
    // games in two days of it.)
    private SurvivalDecision FleeWithoutPotions(SurvivalContext c)
    {
        if (c.Retreating || c.Area.IsTown())
            return SurvivalDecision.Continue;
        var life = c.Life;
        var mana = c.Mana;
        var belt = c.Belt;
        if (life < options.LeaveBelow.For(c.Difficulty) && c.EnemiesWithin(15).Any())
            return new SurvivalDecision(SurvivalAction.LeaveGame, $"Life is at {life}% (no potions while gold farming).");
        if (life >= 50)
        {
            // A mana potion carried (cheap ones are bought for the farming): drunk in a fight, as in the usual tree.
            if (mana < options.ManaBelow && c.EnemiesWithin(25).Any() && HasPotion(c, PotionType.Mana))
                return c.Now - c.Timers.LastMana < TimeSpan.FromSeconds(3) || c.Now - c.Timers.LastPotion < TimeSpan.FromSeconds(1)
                    ? SurvivalDecision.Continue
                    : new SurvivalDecision(SurvivalAction.DrinkMana) { Need = PotionType.Mana, BeltPotion = belt.FindPotion(PotionType.Mana, largest: mana < 15) };
            if (mana >= 10 || !(c.UsesMana ?? CharacterProfileProvider.Default.For(c.Class).UsesMana))
                return SurvivalDecision.Continue;
            if (!c.EnemiesWithin(20).Any())
                return new SurvivalDecision(SurvivalAction.WaitForMana, $"Mana is at {mana}% and nothing is near: waiting for it to come back.") { Need = PotionType.Mana };
            // (With a little left the cheapest spell fights on: a few points of mana a bolt, and some come back each second.)
            if (mana >= 5)
                return SurvivalDecision.Continue;
        }

        if (life < 50 || mana < 5)
        {
            if (c.TownPortals == 0)
                return new SurvivalDecision(SurvivalAction.LeaveGame, $"Life {life}%, mana {mana}%, no potions while gold farming and no town portal.");
            return new SurvivalDecision(SurvivalAction.Retreat, $"Life {life}%, mana {mana}%: no potions while gold farming, to town to heal.");
        }

        return SurvivalDecision.Continue;
    }

    // How much higher the character leaves while cursed: by how many there are to hit them through it, and whether one hits hard alone.
    private int CurseMarginFor(IReadOnlyCollection<Monster> about) =>
        about.Count >= options.CurseCrowd || about.Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Champion) ? options.CurseMargin
        : about.Count * 2 >= options.CurseCrowd ? options.CurseMargin / 2
        : 0;

    // In a hit-and-run level with their portal standing (anywhere in it) or a scroll for a new one: out by portal, not
    // out of the game (a new game gives the boss their life back: Mephisto had been down to 20%).
    private static bool CanHitAndRun(SurvivalContext c) =>
        c.InHitAndRunLevel && (c.OwnPortalDistance <= 400 || c.TownPortals > 0);

    // A build that keeps away from the monsters it fights (the kinds the fight's keeping away is for).
    private static bool FightsFromAfar(SurvivalContext c) =>
        ForCombatKinds.RangedKinds.Contains(c.Fights ?? CharacterProfileProvider.Default.For(c.Class).Style.Kind);

    // How far off what shoots at them may be, and how much life (percent) lost in two seconds says that something does.
    // (The context's enemies are read that far out: the SurvivalContextReader.)
    internal const int ShotFrom = 45;
    private const int ShotAtFallBy = 10;

    // How many that near, and below which life, are too many to fight or hop out of.
    private const int HemmedInBy = 6, HemmedInWithin = 5, HemmedInBelow = 65;

    // No enemy nearer than this while an antidote is taken from the inventory (an archer's shot reaches that far).
    private const int AntidoteClearOf = 25;

    // How many that near (or one that hits hard) leave no second for the inventory.
    private const int BesetBy = 3, BesetWithin = 12;

    // A potion of the kind: in the belt's bottom row (a key), else in the inventory.
    private static bool HasPotion(SurvivalContext c, PotionType type) => c.Belt.FindPotion(type) is not null || Carries(c, type);

    // A potion of the kind in the inventory.
    private static bool Carries(SurvivalContext c, PotionType type) =>
        c.Carried.Any(i => i.Location == ItemLocation.Inventory && i.IsPotionOf(type));

    private static SurvivalAction ActionOf(PotionType type) => type switch
    {
        PotionType.Rejuvenation => SurvivalAction.DrinkRejuvenation,
        PotionType.Mana => SurvivalAction.DrinkMana,
        PotionType.Antidote => SurvivalAction.DrinkAntidote,
        PotionType.Thawing => SurvivalAction.DrinkThawing,
        _ => SurvivalAction.DrinkHealing,
    };

    // What a belt potion is: a surplus taken for a healing need may be a rejuvenation in a healing column.
    private static SurvivalAction ActionOf(Item potion) =>
        potion.IsRejuvenationPotion ? SurvivalAction.DrinkRejuvenation
        : potion.IsManaPotion ? SurvivalAction.DrinkMana
        : potion.IsAntidotePotion ? SurvivalAction.DrinkAntidote
        : potion.IsThawingPotion ? SurvivalAction.DrinkThawing
        : SurvivalAction.DrinkHealing;
}

/// <summary>The levels of <see cref="ThresholdSurvivalPolicy"/>.</summary>
public sealed record ThresholdOptions
{
    /// <summary>
    /// The life below which the character leaves with monsters about, by difficulty: a quarter in Normal; more beyond, where
    /// the blows are harder (in Nightmare the Smith took them from 26% to dead before the next read, the Tower's archers
    /// from 48% to 2% in 5 s).
    /// </summary>
    public LifeByDifficulty LeaveBelow { get; init; } = new(Normal: 25, Nightmare: 40, Hell: 50);

    /// <summary>
    /// On the way to their own portal standing in a boss's level, a few steps (within 40): on down to a tenth, since
    /// leaving the game gives the boss all their life back.
    /// </summary>
    public int LeaveBelowBesideOwnPortal { get; init; } = 10;

    /// <summary>
    /// Their portal standing in a hit-and-run level with an act boss within 30: out below 70% (Mephisto's lightning: 65%
    /// to dead in 4 seconds, short of a portal 9 steps off); it costs a walk, and the boss keeps what they lost.
    /// </summary>
    public int ActBossRetreatBelow { get; init; } = 70;

    /// <summary>The same with a super unique within 30: out below 60% (the High Council took them from 50% to dead in 3 seconds).</summary>
    public int SuperUniqueRetreatBelow { get; init; } = 60;

    /// <summary>
    /// Falling fast: this much life or more lost within <see cref="FallingFastWithin"/> (Infector of Souls took them from
    /// 51% to dead in 2 seconds while the character opened a portal beside them, a healing potion drunk at 35%).
    /// </summary>
    public int FallingFastBy { get; init; } = 20;

    /// <summary>The time over which <see cref="FallingFastBy"/> is measured: 2 seconds.</summary>
    public TimeSpan FallingFastWithin { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Cursed with one that multiplies what the character takes (Amplify Damage, Decrepify, Lower Resist) and a monster within 10:
    /// the character leaves this much higher with a unique or a champion about (a cursed unique Afflicted took them from 55% to 1% in
    /// a second in Nightmare's Catacombs) or <see cref="CurseCrowd"/> of them; half as much with half as many, and no
    /// higher for fewer.
    /// </summary>
    public int CurseMargin { get; init; } = 20;

    /// <summary>How many monsters within 15 make the whole <see cref="CurseMargin"/> count.</summary>
    // (Nightmare, run 2659 at 04:34:27: out of the game at 59% life, cursed, with one plain monster near.)
    public int CurseCrowd { get; init; } = 6;

    /// <summary>A healing potion below this life while none works.</summary>
    public int HealBelow { get; init; } = 70;

    /// <summary>A mana potion below this mana while fighting (monsters within 25).</summary>
    public int ManaBelow { get; init; } = 30;
}
