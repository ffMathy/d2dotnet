using D2Dotnet;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    /// <summary>
    /// Dead: Esc pressed every 1.5 seconds (the death screen takes it only once the fall is over) until she is alive
    /// again in town, up to 30 seconds. True when she is alive.
    /// </summary>
    public bool ComeBackFromDeath()
    {
        CorpseGuard.Died(this, reader.ReadMainPlayer()?.Area ?? AreaId.None);
        Heart.Death.Suspended = true;
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline && reader.ReadMainPlayer() is { } p && (p.GetStat(StatId.Life) ?? 0) == 0)
            {
                input.PressKey(Interop.VkEscape);
                Clock.Sleep(TimeSpan.FromMilliseconds(1500), "ComeBackFromDeath");
            }
        }
        finally
        {
            Heart.Death.Suspended = false;
        }

        return reader.ReadMainPlayer() is { } back && (back.GetStat(StatId.Life) ?? 0) > 0;
    }

    /// <summary>
    /// After a death: presses Esc to come back to life in the act's town, heals, and goes back for the corpse (clicking
    /// it gives the character's items back).
    /// </summary>
    public void Respawn(Died death)
    {
        Screenshot($"died in {death.Area}");
        Log($"Died in {death.Area}. Pressing Esc to come back in town.");
        // What was round her (a death from 68% in two seconds in the Flayer Jungle, beside big beasts, said nothing).
        try
        {
            Log($"Round her at her death: {Surroundings(death.Position)}");
        }
        catch (Exception)
        {
            // (Read while the game shows the death: nothing this time.)
        }
        if (!ComeBackFromDeath() || reader.ReadMainPlayer() is not { } back)
            throw new BotStopped("Pressing Esc did not bring the character back.");
        WaitForArea(back.Area, seconds: 10);

        // In a single player game a new game brings the corpse, with all its gear, to town (only the gold dropped is
        // lost): quicker and safer than going back through what killed the character.
        Log("A new game, for the corpse to come to town.");
        GameSession.NewGame(this);
        PickUpCorpse();
        HealInTown(below: 100);
    }

    /// <summary>Picks up the character's corpse when one lies near (in town after a new game).</summary>
    public void PickUpCorpse()
    {
        var grid = GridHere();
        for (var attempt = 0; attempt < 7; attempt++)
        {
            if (reader.ReadPlayers().FirstOrDefault(p => p.IsCorpse) is not { } corpse)
            {
                if (attempt > 0)
                {
                    Log("The corpse is picked up.");
                    CorpseGuard.PickedUp(this);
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
                WalkTo(grid, way[^1], arriveWithin: 1, fight: true);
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
                    MoveTo(off);
                    Clock.Sleep(TimeSpan.FromMilliseconds(600), "PickUpCorpse");
                }
            }

            // (From the third try, found on the screen: the hooked click left it lying under her five times over, two
            // runs in a row, and the bot stopped.)
            Log($"Corpse: try {attempt + 1}, {Player().Position.DistanceTo(corpse.Position):F1} away{(attempt == 4 ? ", searched for on the screen" : "")}.; skills: left {Player().LeftSkill}, right {Player().RightSkill}.");
            if (attempt == 0)
                Log($"Corpse: players {string.Join("; ", reader.ReadPlayers().Select(p => $"{p.Name} {p.Id} at {p.Position} corpse {p.IsCorpse} mode {p.Mode}"))}; she wears {reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Equipped)} items.");
            if (Clicks.Click("Corpse", UnitType.Player, corpse.Id, corpse.Position, null, (0, -15), onScreen: attempt == 4))
                Clock.Sleep(TimeSpan.FromMilliseconds(1000), "PickUpCorpse");
        }

        if (reader.ReadPlayers().Any(p => p.IsCorpse))
            Failure("Could not pick up the corpse.");
        else
        {
            Log("The corpse is picked up.");
            CorpseGuard.PickedUp(this);
        }
    }

    private DateTime _lastRefill = DateTime.MinValue;
    private DateTime _nextRepairTrip = DateTime.MinValue;

    // Moves potions from the inventory to the belt when the belt has room and no monster is near (every 20 s at most).
    private void RefillBeltWhenQuiet()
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
        InventoryPanel.RefillBelt(this, Ui);
    }

    /// <summary>
    /// The curses that multiply the damage she takes: Lower Resist (resistances down, below zero), Amplify Damage
    /// (physical damage doubled), Decrepify (half as fast, more damage taken). Act 4's Oblivion Knights cast them; seen on
    /// her 24 times in the runs of 2026-12-01 (Weaken and Life Tap too, which do not hurt a caster).
    /// </summary>
    // When the dangerous curse on her now first showed (MinValue: none on her).
    private DateTime _cursedSince = DateTime.MinValue;

    // ---- Potions ----

    /// <summary>The life (percent) below which the bot leaves the game when monsters are about.</summary>
    public const int LeaveBelowLife = 25;

    /// <summary>
    /// The life (percent) below which she leaves with monsters about, by difficulty: a quarter in Normal; more beyond, where
    /// the blows are harder (in Nightmare the Smith took her from 26% to dead before the next read, the Tower's archers
    /// from 48% to 2% in 5 s).
    /// </summary>
    public int LeaveBelow => _act?.Difficulty switch { Difficulty.Hell => 50, Difficulty.Nightmare => 40, _ => LeaveBelowLife };

    // The life seen in the last seconds, to see how fast it falls.
    private readonly Queue<(DateTime At, int Life)> _lifeSeen = new();

    public void DrinkIfNeeded(MainPlayer player)
    {
        var outer = Where;
        Where = $"{outer} / repair";
        GoRepairWhenBroken(player);
        Where = $"{outer} / the mercenary";
        TendMercenary(player);
        Where = $"{outer} / her potions";
        // Stage 24: the library's survival policy decides beside the old tree below, which still acts; every disagreement
        // is logged ("Shadow survival: old=..., new=...", Bot.SurvivalShadow).
        var shadow = ShadowSurvival(player);
        try
        {
            DrinkByTheOldTree(player);
        }
        finally
        {
            CompareSurvival(shadow, player);
        }
    }

    // The survival tree as it was before stage 24 (it acts); each decision is noted for the shadow comparison.
    private void DrinkByTheOldTree(MainPlayer player)
    {
        // Gold farming drinks the cheap potions it bought too; with none left in the belt it leaves to heal instead.
        if (NoPotions && reader.ReadInventory().Belt is var farmBelt
            && farmBelt.FindPotion(PotionType.Healing) is null && farmBelt.FindPotion(PotionType.Rejuvenation) is null)
        {
            FleeWithoutPotions(player);
            OldSurvival(SurvivalDecision.Continue);
            return;
        }

        _lifeSeen.Enqueue((DateTime.UtcNow, player.LifePercent ?? 100));
        while (_lifeSeen.Count > 0 && DateTime.UtcNow - _lifeSeen.Peek().At > TimeSpan.FromSeconds(3))
            _lifeSeen.Dequeue();
        var life = player.LifePercent ?? 100;
        var mana = player.ManaPercent ?? 100;
        var belt = reader.ReadInventory().Belt;

        // Close to dying with monsters about: out of the game (see Bot.ExitAndRetry), which is at once, so only at a
        // quarter of the life.
        // On the way to town by portal (fleeing a pack): out of the game if it gets that close all the same.
        // (On the way to her own portal standing in a boss's level, a few steps: on down to a tenth, since leaving the
        // game gives the boss all his life back.)
        var leaveBelow = HitAndRun.Contains(player.Area) && OwnPortalHere(player, 40) is not null ? 10 : LeaveBelow;
        // A rejuvenation before any way out: it heals at once (she left the game at 24% before Diablo, one in her pack).
        bool Rejuvenate(string why)
        {
            if (DateTime.UtcNow - _lastRejuvenation <= TimeSpan.FromSeconds(3) || !DrinkRejuvenation())
                return false;
            Log($"Life {life}%, mana {mana}%: a rejuvenation potion ({why}).");
            (_lastRejuvenation, _lastPotion) = (DateTime.UtcNow, DateTime.UtcNow);
            _lifeSeen.Clear();
            OldSurvival(new SurvivalDecision(SurvivalAction.DrinkRejuvenation, why) { Emergency = true });
            return true;
        }

        // Falling fast: 20 or more in the last 2 seconds (Infector of Souls took her from 51% to dead in 2 seconds while
        // she opened a portal beside him, a healing potion drunk at 35%).
        var fallingFast = _lifeSeen.Where(l => DateTime.UtcNow - l.At < TimeSpan.FromSeconds(2)).Select(l => l.Life).DefaultIfEmpty(life).Max() - life >= 20;
        // A big blow (40 or more in 2 s: 99% to 17% in a second in the Flayer Dungeon, beside an Undead Flayer, what did
        // it not known): what is round her, for finding out.
        if (_lifeSeen.Where(l => DateTime.UtcNow - l.At < TimeSpan.FromSeconds(2)).Select(l => l.Life).DefaultIfEmpty(life).Max() is var high
            && high - life >= 40 && DateTime.UtcNow - _bigBlowLogged > TimeSpan.FromSeconds(5))
        {
            _bigBlowLogged = DateTime.UtcNow;
            Log($"Big blow: life {high}% -> {life}% within 2 s; states [{string.Join(", ", player.States)}]; {Surroundings(player.Position)}");
            Proof("big blow");
        }
        if ((_retreating && (life < leaveBelow || fallingFast && life < 60)) && !player.Area.IsTown() && Enemies(player.Position, 15).Any()
            && Rejuvenate(fallingFast ? "falling fast on the way to town" : "instead of leaving the game on the way to town"))
            return;
        if (_retreating && life < leaveBelow && !player.Area.IsTown() && Enemies(player.Position, 15).Any())
            throw Shadowed(new LowLife($"Life is at {life}% on the way to town."));
        // Her portal standing in a hit-and-run level with a boss close: out at 60% already (the High Council took
        // her from 50% to dead in 3 seconds), at 70% with an act boss (Mephisto's lightning: 65% to dead in 4 seconds,
        // short of a portal 9 steps off); it costs a walk, and the boss keeps what he lost.
        var nearBosses = !_retreating && life < 70 && CanHitAndRun(player)
            ? Enemies(player.Position, 30).Where(m => m.Type is MonsterType.SuperUnique || ActBosses.Contains(m.Class)).ToList()
            : [];
        if ((nearBosses.Any(m => ActBosses.Contains(m.Class)) || (life < 60 && nearBosses.Count > 0)) && (life < 50 || fallingFast)
            && Rejuvenate("a boss near, instead of the way to town"))
            return;
        if (nearBosses.Any(m => ActBosses.Contains(m.Class)) || (life < 60 && nearBosses.Count > 0))
            throw Shadowed(new NeedTown($"Life is at {life}% with a boss near; to town through her standing portal."));
        if (!_retreating && !player.Area.IsTown() && Enemies(player.Position, 15).ToList() is { Count: > 0 } about)
        {
            var crowd = about.Count(m => player.Position.DistanceTo(m.Position) <= 10) >= 5;
            var bossClose = about.Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Champion && player.Position.DistanceTo(m.Position) <= 5);
            // Dry: no healing potion in the belt, and fewer than two in the inventory to drink from.
            var beltDry = belt.FindPotion(PotionType.Healing) is null && belt.FindPotion(PotionType.Rejuvenation) is null
                && reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Inventory && (i.IsHealingPotion || i.IsRejuvenationPotion)) < 2;
            // Cursed with one that multiplies what she takes (Amplify Damage, Decrepify, Lower Resist) and a monster
            // close: 20 more (a cursed unique Afflicted took her from 55% to 1% in a second in Nightmare's Catacombs).
            var cursedClose = player.States.Any(DangerousCurses.Contains) && about.Any(m => player.Position.DistanceTo(m.Position) <= 10);
            var leaveAt = LeaveBelow + (cursedClose ? 20 : 0);
            if (life < leaveAt && Rejuvenate($"{about.Count} monsters about, instead of leaving"))
                return;
            if (life < leaveAt)
            {
                // Her portal standing in a boss's level: into it (the boss stays hurt), not out of the game (he heals).
                // Only with her own portal a few steps off: a new one takes two seconds to open, too long this low (at
                // 24% among nine in Andariel's level, she was at 3% before it stood).
                if (HitAndRun.Contains(player.Area) && OwnPortalHere(player, 15) is not null)
                    throw Shadowed(new NeedTown($"Life is at {life}% with {about.Count} monsters about; to town through a portal (the boss stays hurt)."));
                throw Shadowed(new LowLife($"Life is at {life}% with {about.Count} monsters about{(cursedClose ? ", cursed" : "")}{(bossClose ? ", a boss close" : "")}{(beltDry ? ", the belt dry" : "")}."));
            }
            // Falling fast (a lightning enchanted monster's bolts, a pack's blows): the next second would be too late.
            if (life < 50 && _lifeSeen.Where(l => DateTime.UtcNow - l.At < TimeSpan.FromSeconds(2)).Select(l => l.Life).DefaultIfEmpty(life).Max() - life >= 20)
            {
                // A rejuvenation heals at once (a healing potion only over seconds, too slow for this): one first, and the
                // fight goes on; only without one, or still falling after it, away.
                if (DateTime.UtcNow - _lastRejuvenation > TimeSpan.FromSeconds(3) && DrinkRejuvenation())
                {
                    Log($"Life is falling fast: {life}% with {about.Count} monsters about; a rejuvenation potion instead of fleeing.");
                    (_lastRejuvenation, _lastPotion) = (DateTime.UtcNow, DateTime.UtcNow);
                    _lifeSeen.Clear();
                    OldSurvival(new SurvivalDecision(SurvivalAction.DrinkRejuvenation, $"falling fast with {about.Count} monsters about") { Emergency = true });
                    return;
                }

                // With a third of the life left: a town portal, healed in town and back through it, so what was killed
                // stays dead (leaving the game brings the whole level back, and the next try meets the same pack). Not
                // twice within a minute: then out of the game.
                // (With her own portal standing in an act boss's level, any time: a walk into it, and back through it to
                // wear the boss down.)
                var standing = HitAndRun.Contains(player.Area) && OwnPortalHere(player, 40) is not null;
                if (standing || life >= 30 && TownPortals() > 0 && DateTime.UtcNow - _lastFleeToTown > TimeSpan.FromMinutes(1))
                {
                    _lastFleeToTown = DateTime.UtcNow;
                    throw Shadowed(new NeedTown($"Life is falling fast: {life}% with {about.Count} monsters about; to town to heal."));
                }

                throw Shadowed(new LowLife($"Life is falling fast: {life}% with {about.Count} monsters about."));
            }
        }

        // One potion a second at most (the leaving above is checked every time). None in town: the healer heals.
        if (DateTime.UtcNow - _lastPotion < TimeSpan.FromSeconds(1) || player.Area.IsTown())
        {
            OldSurvival(SurvivalDecision.Continue);
            return;
        }

        // Poisoned and hurt (Andariel's breath, a spider's bite): an antidote from the inventory, which cures it and
        // resists poison for 30 seconds; one at a time.
        // Also, whatever the states read, when a boss whose hits poison (Andariel) is near and she is hurt: the
        // antidote's resistance takes most of the poison before it lands.
        var poisonBoss = life < 90 && Enemies(player.Position, 12).Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique
            && data.Monsters.Find(m.Class)?.Poisons == true);
        if (life < 60 && DateTime.UtcNow - _lastStatesLog > TimeSpan.FromSeconds(10) && Enemies(player.Position, 12).Any())
        {
            _lastStatesLog = DateTime.UtcNow;
            Log($"Life {life}%: states [{string.Join(", ", player.States)}].");
        }

        if ((player.HasState(StateId.Poison) && life < 85 || poisonBoss) && DateTime.UtcNow - _lastAntidote > TimeSpan.FromSeconds(30)
            && DrinkSpecial(PotionType.Antidote))
        {
            Log($"Life {life}%, {(player.HasState(StateId.Poison) ? "poisoned" : "a poisoning boss near")}: drinking an antidote.");
            (_lastAntidote, _lastPotion) = (DateTime.UtcNow, DateTime.UtcNow);
            OldSurvival(new SurvivalDecision(SurvivalAction.DrinkAntidote, player.HasState(StateId.Poison) ? "poisoned" : "a poisoning boss near"));
            return;
        }

        // Duriel (or another boss with a cold aura or cold blows) close: a thawing potion, which resists cold for a while
        // (half his Holy Freeze's and his blows' cold), drunk again once its state is gone.
        if (!player.HasState(StateId.Thawing) && DateTime.UtcNow - _lastThawing > TimeSpan.FromSeconds(10)
            && Enemies(player.Position, 20).Any(m => m.Class is MonsterId.Duriel)
            && DrinkSpecial(PotionType.Thawing))
        {
            Log($"Life {life}%, Duriel near: drinking a thawing potion.");
            (_lastThawing, _lastPotion) = (DateTime.UtcNow, DateTime.UtcNow);
            OldSurvival(new SurvivalDecision(SurvivalAction.DrinkThawing, "Duriel near"));
            return;
        }

        // A healing potion heals at a fixed rate for a few seconds (misc.txt: hpregen over len frames); while one works
        // the game holds its rate as stat 74 (ReplenishLife) in the base stats, and another one only makes the healing
        // last longer, not faster (wasted when the first would have done). So: a healing potion below 70% while none
        // works (and not in the moment before its stat shows, 1.5 s). Rejuvenations heal at once and are kept for the act
        // bosses: below 50% with one near when the healing does not keep up (one works already, or none is left), and
        // elsewhere only below 30%, the last way out before leaving the game. Mana below 30%.
        var healingWorks = player.BaseStats.Contains(StatId.ReplenishLife) || DateTime.UtcNow - _lastHealing < TimeSpan.FromSeconds(1.5);
        var actBoss = Enemies(player.Position, 25).Any(m => ActBosses.Contains(m.Class));
        var noHealing = belt.FindPotion(PotionType.Healing) is null
            && !reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Inventory && i.IsHealingPotion);
        // A caster nearly out of mana cannot fight back at all: mana before healing while life holds (at 1% mana with
        // life near 70% she drank healing, walked up to the High Council without a spell, and died).
        var caster = player.Class is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Warlock;
        // A mana potion fills over a few seconds too: not another in the first 3. (Not its ManaPotion state: that stays
        // on long after, and with it no mana potion was drunk at 1% before the High Council.)
        var manaWorks = DateTime.UtcNow - _lastMana < TimeSpan.FromSeconds(3);
        // Mana potions only with monsters within 25 (for the spells of a fight): mana spent teleporting comes back on
        // its own, and a potion is not drunk just to teleport on.
        var fighting = Enemies(player.Position, 25).Any();
        PotionType? need = life < (actBoss ? 50 : 30) && (healingWorks || noHealing || life < 30) ? PotionType.Rejuvenation
            : caster && mana < 15 && life >= 50 && !manaWorks && fighting ? PotionType.Mana
            : life < 70 && !healingWorks ? PotionType.Healing
            : mana < 30 && !manaWorks && fighting ? PotionType.Mana
            : null;
        if (need is null)
        {
            OldSurvival(SurvivalDecision.Continue);
            return;
        }
        _oldSurvivalNeed = need;
        if (need == PotionType.Healing)
            (_lastHealing, _lifeAtHealing) = (DateTime.UtcNow, life);
        else if (need == PotionType.Mana)
            _lastMana = DateTime.UtcNow;
        // Out of mana with nothing to drink for it: a caster cannot fight. With no monster near, mana comes back on its
        // own (wait for it); with monsters within 10 subtiles, back to town (the healer restores mana).
        if (need == PotionType.Mana && belt.FindPotion(PotionType.Mana) is null && belt.FindPotion(PotionType.Rejuvenation) is null
            && mana < 5 && !_retreating && !player.Area.IsTown() && player.Class == CharacterClass.Sorceress
            // (One in the inventory is drunk below instead.)
            && !reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Inventory && (i.IsManaPotion || i.IsRejuvenationPotion)))
        {
            // Life still good: through a town portal (the level's progress kept, the portal back to it); else out.
            if (Enemies(player.Position, 20).Any())
                throw life >= 60 && TownPortals() > 0
                    ? Shadowed<Exception>(new NeedTown($"Mana is at {mana}% with monsters near, and no mana potion is left: to town for more."))
                    : Shadowed<Exception>(new LowLife($"Mana is at {mana}% with monsters near, and the belt has no mana potion left."));
            // Not while she is being hit, nor with a monster within 20: Death Maulers reach further than 10, and she stood
            // in this wait 24 s among them, 55% to dead, no potion drunk.
            var deadline = DateTime.UtcNow.AddSeconds(25);
            Log($"Mana is at {mana}% and no mana potion is left: waiting for it to come back.");
            OldSurvival(new SurvivalDecision(SurvivalAction.WaitForMana, $"Mana is at {mana}% and no mana potion is left: waiting for it to come back."));
            while (DateTime.UtcNow < deadline && Player() is var now && (now.ManaPercent ?? 100) < 50
                   && (now.LifePercent ?? 100) >= life && !Enemies(now.Position, 20).Any())
                Clock.Sleep(TimeSpan.FromMilliseconds(250), "DrinkIfNeeded");
            _lastPotion = DateTime.UtcNow;
            return;
        }
        // No rejuvenation: a healing potion instead, unless one works already (it would only make that one last longer).
        var healingInstead = need == PotionType.Rejuvenation && !healingWorks;
        // The smallest potion of the kind (minor ones cost next to nothing); the largest only when it is urgent: life
        // below 45%, mana below 15%, or a rejuvenation's place taken by healing.
        var urgent = need == PotionType.Rejuvenation || (need == PotionType.Healing && life < 45) || (need == PotionType.Mana && mana < 15);
        var potion = belt.FindPotion(need.Value, urgent) ?? (healingInstead ? belt.FindPotion(PotionType.Healing, largest: true) : null);
        // A healing potion from a column the layout plans for another kind first (the mana columns filled with picked-up
        // healing potions): that column empties, and its own kind goes back in at the next refill.
        if ((need == PotionType.Healing || healingInstead && potion?.IsHealingPotion != false) && Shop.Surplus(this, belt, PotionType.Healing) is { } surplus)
            potion = surplus;
        // None in the belt: one from the inventory (potions picked up while the belt was full wait there).
        // (Which kind was drunk, for the shadow: the need's, else healing in a rejuvenation's place.)
        if (potion is null && (InventoryPanel.Drink(this, Ui, need.Value) ? need : healingInstead && InventoryPanel.Drink(this, Ui, PotionType.Healing) ? PotionType.Healing : null) is { } drunk)
        {
            Log($"Life {life}%, mana {mana}%: drinking a {need} potion from the inventory.");
            _lastPotion = DateTime.UtcNow;
            OldSurvival(new SurvivalDecision(DrinkOf(drunk)));
            return;
        }

        // No mana potion left at all: a caster at under 15% cannot fight, so a rejuvenation (it fills mana too).
        if (potion is null && need == PotionType.Mana && mana < 15 && Rejuvenate("no mana potion left"))
            return;
        if (potion is null)
        {
            // In town there is nothing to flee: the healer is the way out.
            if (life < LeaveBelow && !_retreating && !player.Area.IsTown())
                throw Shadowed(new LowLife($"Life is at {life}% and the belt has no healing potion left."));
            OldSurvival(SurvivalDecision.Continue);
            return;
        }

        Log($"Life {life}%, mana {mana}%: drinking from belt column {potion.Position.X + 1}.");
        Press(Keys.UseBelt[potion.Position.X]);
        _lastPotion = DateTime.UtcNow;
        OldSurvival(new SurvivalDecision(DrinkOf(potion)) { BeltPotion = potion });
    }

    private DateTime _lastRejuvenation = DateTime.MinValue;

    // In a hit-and-run level with her portal standing (anywhere in it) or a scroll for a new one: out by portal, not
    // out of the game (a new game gives the boss his life back: Mephisto had been down to 20%).
    private bool CanHitAndRun(MainPlayer player) =>
        HitAndRun.Contains(player.Area) && (OwnPortalHere(player, 400) is not null || TownPortals() > 0);

    /// <summary>
    /// Mana up to <paramref name="percent"/> before something that needs a lot of it (the teleports of Mephisto's moat
    /// trick): mana potions drunk 3 seconds apart (belt, else inventory), else waited for while no monster is within 15;
    /// up to 30 seconds. True when it got there.
    /// </summary>
    public bool TopUpMana(int percent)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline && (Player().ManaPercent ?? 100) < percent)
        {
            var player = Player();
            DrinkIfNeeded(player);
            if (Enemies(player.Position, 15).Any())
                FightNearby(15);
            else if (DateTime.UtcNow - _lastMana >= TimeSpan.FromSeconds(3))
            {
                _lastMana = DateTime.UtcNow;
                if (reader.ReadInventory().Belt.FindPotion(PotionType.Mana) is { } potion)
                {
                    Log($"Mana {player.ManaPercent}%: a mana potion from belt column {potion.Position.X + 1}, for what comes.");
                    Press(Keys.UseBelt[potion.Position.X]);
                }
                else if (InventoryPanel.Drink(this, Ui, PotionType.Mana))
                    Log($"Mana {player.ManaPercent}%: a mana potion from the inventory, for what comes.");
            }

            Clock.Sleep(TimeSpan.FromMilliseconds(300), "TopUpMana");
        }

        return (Player().ManaPercent ?? 100) >= percent;
    }

    // A rejuvenation potion: from the belt (a key) when one is there, else from the inventory; false with none.
    private bool DrinkRejuvenation()
    {
        if (reader.ReadInventory().Belt.FindPotion(PotionType.Rejuvenation) is { } potion)
        {
            Press(Keys.UseBelt[potion.Position.X]);
            return true;
        }

        return InventoryPanel.Drink(this, Ui, PotionType.Rejuvenation);
    }

    // An antidote or a thawing potion: from its belt column (a key) when it has one, else from the inventory.
    private bool DrinkSpecial(PotionType type)
    {
        if (reader.ReadInventory().Belt.FindPotion(type) is { } potion)
        {
            Press(Keys.UseBelt[potion.Position.X]);
            return true;
        }

        return InventoryPanel.Drink(this, Ui, type);
    }

    /// <summary>
    /// In town, talks to the healer when life or mana is below <paramref name="below"/> percent: walks up to them, clicks
    /// them (talking heals), and closes the dialog with Esc.
    /// </summary>
    public void HealInTown(int below = 90)
    {
        var player = Player();
        if (!Healers.TryGetValue(player.Area, out var healer) || (player.LifePercent >= below && player.ManaPercent >= below))
            return;
        if (TalkTo(healer, speech: 0))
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
            TownChores.MercenaryDead = true;
            Proof("the mercenary died");
        }

        if (life > 0)
            TownChores.MercenaryDead = false;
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
