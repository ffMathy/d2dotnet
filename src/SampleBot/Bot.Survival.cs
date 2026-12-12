using D2Dotnet;
using D2Dotnet.Automation.World;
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

    /// <summary>Picks up the character's corpse when one lies near (in town after a new game).</summary>
    public async Task PickUpCorpseAsync(CancellationToken cancellationToken = default)
    {
        var grid = GridHere();
        for (var attempt = 0; attempt < 7; attempt++)
        {
            if (reader.ReadPlayers().FirstOrDefault(p => p.IsCorpse) is not { } corpse)
            {
                if (attempt > 0)
                {
                    Log("The corpse is picked up.");
                    await Corpses.PickedUpAsync(cancellationToken: cancellationToken);
                }

                return;
            }

            // A click on the corpse uses the left skill on it: Attack, else she throws or casts ("Not in town").
            if (attempt == 0 && Player().LeftSkill is not SkillId.AttackSkill)
                SkillBinder.MakeLeftAttack(this);

            // A few steps from it, not on it: a new game puts the character on the corpse, and the cursor then finds
            // the character instead (another side each try).
            var here = Player().Position;
            if (here.DistanceTo(corpse.Position) is < 3 or > 5
                && grid.FindPathTo(here, p => p.DistanceTo(corpse.Position) is >= 3 and <= 5 && (attempt == 0 || p.DistanceTo(here) >= 2), maxLength: 200) is { Count: > 1 } way)
                await Walker.WalkToAsync(grid, way[^1], arriveWithin: 1, fight: true, cancellationToken: cancellationToken);
            // Still on it (no path found off it: 1.4 away for seven tries, the bot stopped twice): a plain step off, to a
            // walkable spot 4 to 6 away, another side each try.
            if (Player().Position.DistanceTo(corpse.Position) < 3)
            {
                var off = new[] { (5, 0), (0, 5), (-5, 0), (0, -5), (4, 4), (-4, -4), (4, -4), (-4, 4) }
                    .Skip(attempt).Concat(new[] { (5, 0), (0, 5), (-5, 0), (0, -5) })
                    .Select(d => new Point(corpse.Position.X + d.Item1, corpse.Position.Y + d.Item2))
                    .FirstOrDefault(grid.IsWalkable);
                if (off != default)
                {
                    Log($"Standing on her corpse: stepping off to {off}.");
                    await Walking.MoveToAsync(off, cancellationToken: cancellationToken);
                    await Clock.DelayAsync(TimeSpan.FromMilliseconds(600), "PickUpCorpse", cancellationToken);
                }
            }

            // (From the third try, found on the screen: the hooked click left it lying under her five times over, two
            // runs in a row, and the bot stopped.)
            Log($"Corpse: try {attempt + 1}, {Player().Position.DistanceTo(corpse.Position):F1} away{(attempt == 4 ? ", searched for on the screen" : "")}.; skills: left {Player().LeftSkill}, right {Player().RightSkill}.");
            if (attempt == 0)
                Log($"Corpse: players {string.Join("; ", reader.ReadPlayers().Select(p => $"{p.Name} {p.Id} at {p.Position} corpse {p.IsCorpse} mode {p.Mode}"))}; she wears {reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Equipped)} items.");
            if (await Clicks.ClickAsync(new UnitRef(UnitType.Player, corpse.Id, corpse.Position, "Corpse", null, (0, -15)), onScreen: attempt == 4, cancellationToken: cancellationToken))
                await Clock.DelayAsync(TimeSpan.FromMilliseconds(1000), "PickUpCorpse", cancellationToken);
        }

        if (reader.ReadPlayers().Any(p => p.IsCorpse))
            Failure("Could not pick up the corpse.");
        else
        {
            Log("The corpse is picked up.");
            await Corpses.PickedUpAsync(cancellationToken: cancellationToken);
        }
    }

    private DateTime _lastRefill = DateTime.MinValue;

    // Moves potions from the inventory to the belt when the belt has room and no monster is near (every 20 s at most).
    private async Task RefillBeltWhenQuietAsync(CancellationToken cancellationToken)
    {
        if (DateTime.UtcNow - _lastRefill < TimeSpan.FromSeconds(8))
            return;
        _lastRefill = DateTime.UtcNow;
        var inventory = reader.ReadInventory();
        if (inventory.Belt.Items.Count >= inventory.Belt.Rows * 4
            || !inventory.Items.Any(i => i.Location == ItemLocation.Inventory && (i.IsPotion || i.IsAntidotePotion || i.IsThawingPotion)))
            return;
        // No healing potion left in the belt (and some in the inventory): with nothing within 12, not 25.
        var noHealing = !inventory.Belt.Items.Any(i => i.IsHealingPotion || i.IsRejuvenationPotion)
            && inventory.Items.Any(i => i.Location == ItemLocation.Inventory && (i.IsHealingPotion || i.IsRejuvenationPotion));
        // (A potion at a time cost 1.5 s standing with the inventory open, every 8 s: a row's worth of room at once.)
        if (!noHealing && inventory.Belt.Rows * 4 - inventory.Belt.Items.Count < 4)
            return;
        if (Enemies(Player().Position, noHealing ? 12 : 25).Any())
            return;
        await InventoryPanel.RefillBeltAsync(this, Ui, cancellationToken: cancellationToken);
    }

    // The curses that multiply the damage she takes: Lower Resist (resistances down, below zero), Amplify Damage
    // (physical damage doubled), Decrepify (half as fast, more damage taken). Act 4's Oblivion Knights cast them; seen on
    // her 24 times in the runs of 2026-12-01 (Weaken and Life Tap too, which do not hurt a caster).
    // (Stage 35 of docs/architecture.md: when the dangerous curse on her first showed, _cursedSince, is the library's
    // Combat.CurseEvasion's.)

    // ---- Potions ----

    /// <summary>The life (percent) below which the bot leaves the game when monsters are about.</summary>
    public const int LeaveBelowLife = 25;

    /// <summary>
    /// The life (percent) below which she leaves with monsters about, by difficulty: a quarter in Normal; more beyond, where
    /// the blows are harder (in Nightmare the Smith took her from 26% to dead before the next read, the Tower's archers
    /// from 48% to 2% in 5 s).
    /// </summary>
    public int LeaveBelow => ActMap.KnownAct?.Difficulty switch { Difficulty.Hell => 50, Difficulty.Nightmare => 40, _ => LeaveBelowLife };

    /// <summary>The repairs, the mercenary and the survival check, the check awaited.</summary>
    public async Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        var outer = Where;
        Where = $"{outer} / repair";
        TownTrips.RepairWhenBroken(player);
        Where = $"{outer} / the mercenary";
        TendMercenary(player);
        Where = $"{outer} / her potions";
        // Stage 25: the library's survival check decides (the policy, DrinkIfNeeded's old tree) and acts: a potion through
        // the PotionDrinker, a wait for mana, LowLife or NeedTown thrown (Bot.SurvivalCheck).
        await SurvivalCheck.CheckAsync(player, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Mana up to <paramref name="percent"/> before something that needs a lot of it (the teleports of Mephisto's moat
    /// trick): mana potions drunk 3 seconds apart (belt, else inventory), else waited for while no monster is within 15;
    /// up to 30 seconds. True when it got there.
    /// </summary>
    public async Task<bool> TopUpManaAsync(int percent, CancellationToken cancellationToken = default)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline && (Player().ManaPercent ?? 100) < percent)
        {
            var player = Player();
            await DrinkIfNeededAsync(player, cancellationToken: cancellationToken);
            if (Enemies(player.Position, 15).Any())
                await FightNearbyAsync(15, cancellationToken: cancellationToken);
            else if (DateTime.UtcNow - Drinker.LastMana >= TimeSpan.FromSeconds(3))
            {
                Drinker.ManaAsked(DateTime.UtcNow);
                if (reader.ReadInventory().Belt.FindPotion(PotionType.Mana) is { } potion)
                {
                    Log($"Mana {player.ManaPercent}%: a mana potion from belt column {potion.Position.X + 1}, for what comes.");
                    Drinker.DrinkFromBelt(potion);
                }
                else if (await Drinker.DrinkFromInventoryAsync(PotionType.Mana, cancellationToken: cancellationToken))
                    Log($"Mana {player.ManaPercent}%: a mana potion from the inventory, for what comes.");
            }

            await Clock.DelayAsync(TimeSpan.FromMilliseconds(300), "TopUpMana", cancellationToken);
        }

        return (Player().ManaPercent ?? 100) >= percent;
    }

    /// <summary>
    /// In town, talks to the healer when life or mana is below <paramref name="below"/> percent: walks up to them, clicks
    /// them (talking heals), and closes the dialog with Esc.
    /// </summary>
    public async Task HealInTownAsync(int below = 90, CancellationToken cancellationToken = default)
    {
        var player = Player();
        if (!Healers.TryGetValue(player.Area, out var healer) || (player.LifePercent >= below && player.ManaPercent >= below))
            return;
        if (await TalkToAsync(healer, speech: 0, cancellationToken: cancellationToken))
            Log($"Talked to {healer}: life {Player().LifePercent}%, mana {Player().ManaPercent}%.");
        else
            Failure($"Could not talk to {healer}; going on with life {Player().LifePercent}%.");
    }

    /// <summary>Presses a binding's first usable key.</summary>
    private DateTime _mercenaryFedAt = DateTime.MinValue;
    private (UnitId Id, int Life)? _mercenarySeen;

    // His life as read when a potion was given (to see that it took), the units whose life read 50% or more (a reading
    // that moves: a new one read 24% in town, never changing, and was given four rejuvenations), and a pause.
    private (UnitId Id, int Life, DateTime At)? _mercenaryFed;
    private readonly HashSet<UnitId> _mercenaryReadsLife = [];
    private DateTime _mercenaryFeedingPausedUntil = DateTime.MinValue;

    /// <summary>
    /// The mercenary kept alive: below half his life, a healing potion from her belt (Shift and the belt key give it to
    /// him), a rejuvenation below a quarter; at most one every 2.5 s, and not her last two healing potions unless he is
    /// below a quarter. His death is logged with a screenshot. (Nothing healed him before: he died again and again in
    /// the Chaos Sanctuary under Amplify Damage and Decrepify, and every new one cost gold.)
    /// </summary>
    private void TendMercenary(MainPlayer player)
    {
        var mercenary = reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary);
        var life = mercenary?.LifePercent ?? 0;
        if (_mercenarySeen is { } seen && (mercenary is null || mercenary.Id == seen.Id) && life == 0 && seen.Life > 0
            && !player.Area.IsTown() && (mercenary is not null || reader.ReadCorpses().Any(c => c.Id == seen.Id)))
        {
            Log($"The mercenary died in {player.Area} (his life was {seen.Life}% a moment before; {Enemies(player.Position, 15).Count()} monsters near her).");
            TownRoutine.State.MercenaryDead = true;
            Proof("the mercenary died");
        }

        if (life > 0)
            TownRoutine.State.MercenaryDead = false;
        _mercenarySeen = mercenary is null ? _mercenarySeen is { } last && reader.ReadCorpses().Any(c => c.Id == last.Id) ? (last.Id, 0) : null : (mercenary.Id, life);
        if (mercenary is not null && life >= 50)
            _mercenaryReadsLife.Add(mercenary.Id);

        // The last potion did not raise his life (as read): his reading is not to be trusted; none for two minutes.
        if (_mercenaryFed is { } fed && DateTime.UtcNow - fed.At > TimeSpan.FromSeconds(1.5))
        {
            if (mercenary?.Id == fed.Id && life <= fed.Life)
            {
                _mercenaryFeedingPausedUntil = DateTime.UtcNow.AddMinutes(2);
                Log($"The mercenary's life still reads {life}% after a potion: no more potions for him for two minutes.");
            }

            _mercenaryFed = null;
        }

        if (mercenary is null || life is 0 or >= 50 || player.Area.IsTown() || !_mercenaryReadsLife.Contains(mercenary.Id)
            || DateTime.UtcNow < _mercenaryFeedingPausedUntil || DateTime.UtcNow - _mercenaryFedAt < TimeSpan.FromSeconds(2.5))
            return;
        var belt = reader.ReadInventory().Belt;
        var healing = belt.Items.Count(i => i.IsHealingPotion);
        var potion = life < 25
            ? belt.FindPotion(PotionType.Rejuvenation) ?? belt.FindPotion(PotionType.Healing)
            : healing > 2 ? Shop.Surplus(this, belt, PotionType.Healing) ?? belt.FindPotion(PotionType.Healing) : null;
        if (potion is null || KeyOf(Keys.UseBelt[potion.Position.X]) is not { } key)
            return;
        input.ShiftPressKey(key);
        _mercenaryFedAt = DateTime.UtcNow;
        _mercenaryFed = (mercenary.Id, life, DateTime.UtcNow);
        Log($"The mercenary's life is {life}%: gave him a {potion.Class} from belt column {potion.Position.X + 1}.");
    }
}
