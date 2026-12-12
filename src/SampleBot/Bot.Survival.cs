using D2Dotnet;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.DependencyInjection;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    /// <summary>
    /// Dead: Esc pressed every 1.5 seconds until she is alive again in town, up to 30 seconds. True when she is alive
    /// (stage 26: the library's <see cref="D2Dotnet.Automation.Survival.DeathRecovery"/>).
    /// </summary>
    public Task<bool> ComeBackFromDeathAsync(CancellationToken cancellationToken = default) => Death.ComeBackAsync(cancellationToken: cancellationToken);

    /// <summary>
    /// After a death: Esc to come back to life in the act's town, a new game for the corpse to come to town, the corpse
    /// picked up, and healed (stage 26: <see cref="D2Dotnet.Automation.Survival.DeathRecovery"/>).
    /// </summary>
    public Task RespawnAsync(Died death, CancellationToken cancellationToken = default) => Death.RespawnAsync(death, cancellationToken: cancellationToken);

    // Stage 69 (step 5) of docs/architecture.md: PickUpCorpseAsync moved verbatim to the library's Survival.CorpsePickup
    // (SkillBinder.MakeLeftAttack to D2Dotnet.Automation.Windows' SkillSelection, behind Steps.ISkillSelection).

    /// <summary>
    /// Her corpse picked up when one lies near (stage 69: the library's CorpsePickup, hand-built: it takes the bot's walker
    /// and walk, which still take seams).
    /// </summary>
    public D2Dotnet.Automation.Survival.CorpsePickup CorpsePickup => field ??= new(reader, Grid, Player,
        _services.GetRequiredService<ISkillSelection>(), Walker, Walking, Clock, Clicks, Corpses, Failure,
        new BotLogger<D2Dotnet.Automation.Survival.CorpsePickup>());

    /// <summary>Picks up the character's corpse when one lies near (in town after a new game).</summary>
    // (Stage 69: the CorpsePickup's; a forwarder while the seams and the SampleBot's files call it.)
    public Task PickUpCorpseAsync(CancellationToken cancellationToken = default) => CorpsePickup.PickUpCorpseAsync(cancellationToken);

    // Stage 69 (step 4) of docs/architecture.md: RefillBeltWhenQuietAsync with its _lastRefill, and the town chores'
    // InventoryPanel.RefillBeltAsync, moved verbatim to the library's Survival.BeltRefiller.

    /// <summary>
    /// Potions moved from the inventory into the belt, on the way when no monster is near and in town (stage 69: the
    /// library's BeltRefiller, hand-built: it takes the restock plan and the monster queries, still the bot's).
    /// </summary>
    public D2Dotnet.Automation.Survival.BeltRefiller BeltRefiller => field ??= new(reader, input, () => Keys, Clock, InventoryUi, Ui, RestockPlan,
        Player, MonsterQueries, Failure, new BotLogger<D2Dotnet.Automation.Survival.BeltRefiller>());

    // The curses that multiply the damage she takes: Lower Resist (resistances down, below zero), Amplify Damage
    // (physical damage doubled), Decrepify (half as fast, more damage taken). Act 4's Oblivion Knights cast them; seen on
    // her 24 times in the runs of 2026-12-01 (Weaken and Life Tap too, which do not hurt a caster).
    // (Stage 35 of docs/architecture.md: when the dangerous curse on her first showed, _cursedSince, is the library's
    // Combat.CurseEvasion's.)

    // ---- Potions ----

    // Stage 69 (step 5) of docs/architecture.md: DrinkIfNeededAsync (with its Where labels), TendMercenary and its five
    // fields, TopUpManaAsync, LeaveBelowLife and LeaveBelow moved verbatim to the library's Survival.FieldUpkeep;
    // HealInTownAsync to Town.TownHealer.

    /// <summary>
    /// The upkeep at each step (the repairs, the mercenary, the survival check) and the mana top-up (stage 69: the library's
    /// FieldUpkeep, hand-built: the repairs trip, the survival check and the fight take seams).
    /// </summary>
    public D2Dotnet.Automation.Survival.FieldUpkeep Upkeep => field ??= new(reader, Clock, BotDiagnostics.Reporter, TownTrips, MercenaryTender,
        MonsterQueries, SurvivalCheck, Drinker, () => Clearer, Player, ActMap, new BotLogger<D2Dotnet.Automation.Survival.FieldUpkeep>());

    /// <summary>The mercenary kept alive with her belt's potions (stage 69: the library's, the FieldUpkeep's part).</summary>
    public D2Dotnet.Automation.Survival.MercenaryTender MercenaryTender => field ??= new(reader, input, () => Keys, Clock, TownRoutine.State,
        MonsterQueries, moment => Proof(moment), RestockPlan, new BotLogger<D2Dotnet.Automation.Survival.MercenaryTender>());

    /// <summary>
    /// The healer talked to in town (stage 69: the library's TownHealer, hand-built: the NpcInteractor takes seams).
    /// </summary>
    public D2Dotnet.Automation.Town.TownHealer Healer => field ??= new(Player, Npcs, Failure, new BotLogger<D2Dotnet.Automation.Town.TownHealer>());

    /// <summary>The life (percent) below which she leaves with monsters about, by difficulty (stage 69: the FieldUpkeep's).</summary>
    public int LeaveBelow => Upkeep.LeaveBelow;

    /// <summary>The repairs, the mercenary and the survival check, the check awaited (stage 69: the FieldUpkeep's).</summary>
    public Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default) => Upkeep.DrinkIfNeededAsync(player, cancellationToken);

    /// <summary>In town, talks to the healer when life or mana is below <paramref name="below"/> percent (stage 69: the TownHealer's).</summary>
    public Task HealInTownAsync(int below = 90, CancellationToken cancellationToken = default) => Healer.HealInTownAsync(below, cancellationToken);
}
