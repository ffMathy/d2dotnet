using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // The area the last town portal was opened in: the portal stays in town, a way back there.
    private AreaId? _portalArea;

    /// <summary>Forgets the way back through the town portal (it leads somewhere too dangerous).</summary>
    public void ForgetPortal() => _portalArea = null;

    /// <summary>
    /// From town, goes back through the town portal the character came home by, when its area is the destination or
    /// on the way to it (fewer levels from there than from town). False when there is no such portal.
    /// </summary>
    private bool TakePortalBack(AreaId destination)
    {
        if (_portalArea is not { } there || Player().Area != Town || IsAvoided(there))
            return false;
        var fromThere = there == destination ? 0 : Act.FindRoute(there, destination)?.Count ?? int.MaxValue;
        var fromTown = Act.FindRoute(Town, destination)?.Count ?? int.MaxValue;
        // (Into a boss's lair only to go there: levelling in the Worldstone Keep, back through the Throne of Destruction
        // each time, into Baal's fifth wave waiting at the portal.)
        if (fromThere >= fromTown || (there != destination && HitAndRun.Contains(there)) || !reader.ReadObjects().Any(o => o.Class == ObjectId.TownPortal))
        {
            _portalArea = null;
            return false;
        }

        Log($"Back to {there} through the town portal.");
        _portalArea = null;
        if (!UseObject(ObjectId.TownPortal, until: () => reader.ReadMainPlayer() is { } p && p.Area == there))
        {
            Failure("Could not take the town portal back.");
            return false;
        }

        WaitWhileLoading();
        // Out among a pack that waits at the portal (it followed her to it: Baal's fifth wave, dead 3 s after coming
        // back, her Teleport cast going nowhere): straight back through it, and the way on foot from the waypoint.
        var arrived = Player();
        var waiting = Enemies(arrived.Position, 10).ToList();
        if ((waiting.Count >= 5 || waiting.Any(m => m.Type is MonsterType.SuperUnique || ActBosses.Contains(m.Class)))
            && HitAndRun.Contains(there))
        {
            Log($"Back through the portal into {waiting.Count} monsters waiting at it: to town again, and the way on foot.");
            Proof("a pack at the portal");
            // (The portal's object can lag the arrival: read again for up to a second.)
            for (var look = 0; look < 4 && !reader.ReadObjects().Any(o => o.Class == ObjectId.TownPortal && Player().Position.DistanceTo(o.Position) < 12); look++)
                Clock.Sleep(TimeSpan.FromMilliseconds(250), "TakePortalBack");
            if (EnterTownPortal(there, reach: 12))
            {
                WaitWhileLoading();
                return false;
            }

            Log($"The portal did not take her back (portals: {string.Join(", ", reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal).Select(o => $"{o.Position} mode {o.Mode} owner '{o.Owner}'"))}): away from them instead.");
        }

        ClearOfPortalArrival();
        return true;
    }

    /// <summary>The keys carried (the stacks' quantities).</summary>
    // (Counted by D2Dotnet.Game.InventoryExtensions.KeyCount, stage 11.)
    public int KeysCarried() => reader.ReadInventory().KeyCount();

    /// <summary>The town portal scrolls carried: the Tome of Town Portal's charges and loose scrolls.</summary>
    // (Counted by D2Dotnet.Game.InventoryExtensions.TownPortalCharges, stage 11.)
    public int TownPortals() => reader.ReadInventory().TownPortalCharges();

    /// <summary>
    /// Opens a town portal (a right click on the Tome of Town Portal, else a scroll) and steps through it: false when
    /// there is no scroll, or the portal did not take the player to town.
    /// </summary>
    public bool TownPortalHome(string why)
    {
        using var reason = Because(why);
        var items = reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        var book = items.FirstOrDefault(i => i.Class == ItemId.TomeOfTownPortal && (i.GetStat(StatId.Quantity) ?? 0) > 0)
            ?? items.FirstOrDefault(i => i.Class == ItemId.ScrollOfTownPortal);
        // Her own portal standing near (opened on meeting an act boss): into it, no cast under the blows. Farther off a
        // new one here is quicker (26 steps to the old one under Mephisto's lightning, and she died on the way).
        var here = Player();
        if (OwnPortalHere(here, 12) is { } standing)
        {
            Step = "into her standing town portal";
            Log($"To her town portal standing at {standing.Position} ({here.Position.DistanceTo(standing.Position):F0} away).");
            if (here.Position.DistanceTo(standing.Position) > 8)
                TeleportTo(standing.Position);
            if (EnterTownPortal(here.Area, reach: 45))
            {
                _portalArea = here.Area;
                return true;
            }

            Log("Her standing town portal did not take her: opening another.");
        }

        if (book is null)
            return false;

        Step = "opening a town portal";
        var from = Player().Area;
        DrinkIfNeeded(Player());
        ClearCursor();
        // Twice: a cast can be lost to a blow (stunned by a champion in Tal Rasha's tomb); the second time from the
        // inventory, whatever the key did.
        var opened = false;
        for (var attempt = 0; attempt < 2 && !opened; attempt++)
        {
            if (attempt > 0 || !CastTownPortal(book))
            {
                // No key for the tome (or a loose scroll only, or the key's cast lost): a right click on it in the inventory.
                book = reader.ReadInventory().Items.FirstOrDefault(i => i.Id == book.Id) ?? book;
                InventoryPanel.Open(this);
                Ui.ClickRightPanel(InventoryPanel.CentreOf(book), right: true);
                Clock.Sleep(TimeSpan.FromMilliseconds(300), "TownPortalHome");
                InventoryPanel.Close(this);
                ClosePanels();
            }

            // The portal rises in front of the player within a second or so.
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline && !(opened = reader.ReadObjects().Any(o => o.Class == ObjectId.TownPortal && Player().Position.DistanceTo(o.Position) < 8)))
            {
                DrinkIfNeeded(Player()); // the blows go on while the portal rises
                Clock.Sleep(TimeSpan.FromMilliseconds(150), "TownPortalHome");
            }

            if (!opened)
                Failure($"The town portal did not open{(attempt == 0 ? "; trying again" : "")}.");
            else
                Log($"The town portal is up after {(DateTime.UtcNow - deadline.AddSeconds(-3)).TotalSeconds:F1} s.");
        }

        if (!opened)
            return false;

        if (!EnterTownPortal(from))
        {
            Failure("Could not go through the town portal.");
            return false;
        }

        WaitWhileLoading();
        if (Player().Area == Town)
            _portalArea = from;
        return Player().Area == Town;
    }

    // Into the portal she just opened: clicked through the game's memory (it walks her there), and clicked again every
    // 0.7 s until she has left the level: a click while the portal still rises is lost, and the general object click
    // then waited 4 s and came at it from another side (5 to 9 s from the cast to town). A second click on a portal is
    // harmless. Logs how long each part took, and the portal's modes.
    private bool EnterTownPortal(AreaId from, int reach = 12)
    {
        var started = DateTime.UtcNow;
        var deadline = started.AddSeconds(8);
        var clicks = 0;
        var fights = 0;
        var lastDistance = double.MaxValue;
        var modes = new List<uint>();
        // Gone from the level: three reads in a row (one read with no player, or a flicker of the loading screen, said
        // she was in with no click made, and she stood 10 s under the High Council's fire waiting for town).
        bool Left()
        {
            for (var read = 0; read < 3; read++)
            {
                if (read > 0)
                    Clock.Sleep(TimeSpan.FromMilliseconds(100), "Left");
                if (reader.ReadMainPlayer() is { } p && p.Area == from && !reader.ReadMenus().LoadingScreen)
                    return false;
            }

            return true;
        }

        while (DateTime.UtcNow < deadline)
        {
            if (Left())
                break;
            if (reader.ReadMainPlayer() is not { } me || me.Area != from)
                continue;
            if (reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal && me.Position.DistanceTo(o.Position) < reach
                        && (o.Owner.Length == 0 || o.Owner == me.Name))
                    .MinBy(o => me.Position.DistanceTo(o.Position)) is not { } portal)
                return false;
            if (modes.Count == 0 || modes[^1] != portal.Mode)
                modes.Add(portal.Mode);
            DrinkIfNeeded(me);
            // Still rising (mode 1): a click now is lost; clicked the moment it is open (mode 2).
            if (portal.Mode == 1)
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(50), "EnterTownPortal");
                continue;
            }

            // Clicked twice and no nearer (monsters between her and it, or round her): they are fought off first, and
            // the portal gets more time (up to 20 s in all).
            var distance = me.Position.DistanceTo(portal.Position);
            if (clicks >= 2 && distance > 3 && distance >= lastDistance - 1 && fights < 3 && Enemies(me.Position, 12).Any())
            {
                fights++;
                Log($"The town portal is {distance:F0} away and monsters keep her from it: clearing the way.");
                FightNearby(12);
                deadline = new DateTime(Math.Min(deadline.AddSeconds(5).Ticks, started.AddSeconds(20).Ticks), DateTimeKind.Utc);
                clicks = 0;
                lastDistance = double.MaxValue;
                continue;
            }

            lastDistance = distance;

            Clicks.Interact(UnitType.Object, portal.Id, portal.Position);
            clicks++;
            var next = DateTime.UtcNow.AddMilliseconds(350);
            while (DateTime.UtcNow < next && reader.ReadMainPlayer() is { } p && p.Area == from && !reader.ReadMenus().LoadingScreen)
                Clock.Sleep(TimeSpan.FromMilliseconds(50), "EnterTownPortal");
        }

        var left = Left();
        Log($"Into the town portal: {(left ? "in" : "not in")} after {(DateTime.UtcNow - started).TotalSeconds:F1} s, {clicks} clicks, portal modes [{string.Join(", ", modes)}].");
        if (!left)
            return false;
        WaitWhileLoading();
        return WaitForArea(Town, seconds: 10);
    }

    // Her own town portal in this level within reach, if one stands.
    private GameObject? OwnPortalHere(MainPlayer player, int reach) =>
        reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal && o.Owner == player.Name && player.Position.DistanceTo(o.Position) <= reach)
            .MinBy(o => player.Position.DistanceTo(o.Position));

    /// <summary>
    /// Opens a town portal where she stands and leaves it standing (not taken): a way out ready for a boss fight, to walk
    /// into instead of casting one under the blows, and back through from town with the boss still hurt (a level with
    /// no player in it stands still: its monsters do not heal). False when none could be opened.
    /// </summary>
    public bool OpenPortalHere()
    {
        var player = Player();
        if (OwnPortalHere(player, 60) is not null)
            return true;
        var items = reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        var book = items.FirstOrDefault(i => i.Class == ItemId.TomeOfTownPortal && (i.GetStat(StatId.Quantity) ?? 0) > 0)
            ?? items.FirstOrDefault(i => i.Class == ItemId.ScrollOfTownPortal);
        if (book is null)
            return false;
        if (!CastTownPortal(book))
        {
            InventoryPanel.Open(this);
            Ui.ClickRightPanel(InventoryPanel.CentreOf(book), right: true);
            Clock.Sleep(TimeSpan.FromMilliseconds(300), "OpenPortalHere");
            InventoryPanel.Close(this);
            ClosePanels();
        }

        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && OwnPortalHere(Player(), 12) is null)
            Clock.Sleep(TimeSpan.FromMilliseconds(100), "OpenPortalHere");
        var opened = OwnPortalHere(Player(), 12) is not null;
        Log(opened ? $"A town portal opened in {player.Area}, left standing as the way out." : "The town portal to leave standing did not open.");
        return opened;
    }

    /// <summary>In town with her portal to <paramref name="area"/> standing: through it (true once there).</summary>
    public bool ReturnThroughPortal(AreaId area)
    {
        if (Player().Area != Town || _portalArea != area || !reader.ReadObjects().Any(o => o.Class == ObjectId.TownPortal))
            return false;
        Log($"Back to {area} through her town portal.");
        if (!UseObject(ObjectId.TownPortal, until: () => reader.ReadMainPlayer() is { } p && p.Area == area))
            return false;
        WaitWhileLoading();
        ClearOfPortalArrival();
        return Player().Area == area;
    }

    /// <summary>
    /// Just through a town portal into danger (the portal she left beside a boss, the boss waiting on it): away at
    /// once, before anything else. A boss within 15 or 4 monsters within 8: a teleport 18 or more from them, out of
    /// fire, with a clear line back (else away anyway), else a walk. (Back through the portal beside Diablo, she
    /// stood in his lightning at 8% the next second and died.)
    /// </summary>
    private void ClearOfPortalArrival()
    {
        var player = Player();
        var bosses = Enemies(player.Position, 15).Where(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique).ToList();
        var pack = Enemies(player.Position, 8).ToList();
        if (bosses.Count == 0 && pack.Count < 4)
            return;
        var threats = Enemies(player.Position, 30).ToList();
        var grid = GridHere();
        var fire = GroundFire();
        var keep = bosses.Count > 0 ? 18 : 12;
        bool Safe(Point p) => threats.All(m => p.DistanceTo(m.Position) >= (bosses.Any(b => b.Id == m.Id) ? keep : 8)) && !InFire(p, fire);
        var to = grid.FindPathTo(player.Position, p => Safe(p) && p.DistanceTo(player.Position) <= 24
                     && grid.IsLineClear(p, (bosses.FirstOrDefault() ?? pack[0]).Position, MissileHalfWidth), maxLength: 40)
                 ?? grid.FindPathTo(player.Position, Safe, maxLength: 40);
        if (to is not { Count: > 1 })
        {
            Log($"Out of the portal beside {(bosses.Count > 0 ? bosses[0].Class.ToString() : $"{pack.Count} monsters")}: no safe spot found.");
            return;
        }

        Step = "away from the portal";
        var teleported = CanCast(player, SkillId.Teleport) && TeleportTo(to[^1], quick: true);
        if (!teleported)
            MoveTo(to[Math.Min(to.Count - 1, 12)]);
        Log($"Out of the portal beside {(bosses.Count > 0 ? $"{bosses[0].Class} ({player.Position.DistanceTo(bosses[0].Position):0.#} away)" : $"{pack.Count} monsters")}: {(teleported ? "teleported" : "walked")} clear to {to[^1]}.");
        Proof("away from the portal");
    }

    // The Tome of Town Portal cast from its skill key (bound in the skill selection like the attack skills), with no
    // inventory to open and close. Spammed: the key again while the right skill is not the tome, a right click every
    // 40 ms (a click during a cast or a stun is ignored, so none is wasted) until the tome loses a charge, then only
    // the wait for the portal. (One key press, a wait for the switch and one click lost the click to a stun, and the
    // portal came seconds later.) True once the portal stands by her; false when the tome has no key or none opened.
    private bool CastTownPortal(Item book)
    {
        if (book.Class != ItemId.TomeOfTownPortal
            || Keys.Skills.FirstOrDefault(b => b.Skill == SkillId.TomeOfTownPortal) is not { Skill: SkillId.TomeOfTownPortal } binding
            || KeyOf(binding.Keys) is not { } key)
            return false;
        ClosePanels();
        int Charges() => reader.ReadInventory().Items.FirstOrDefault(i => i.Id == book.Id)?.GetStat(StatId.Quantity) ?? 0;
        var before = Charges();
        var cast = false;
        var started = DateTime.UtcNow;
        var deadline = started.AddSeconds(4);
        while (DateTime.UtcNow < deadline)
        {
            var me = Player();
            if (reader.ReadObjects().Any(o => o.Class == ObjectId.TownPortal && me.Position.DistanceTo(o.Position) < 8))
            {
                Log($"Town portal open {(DateTime.UtcNow - started).TotalMilliseconds:F0} ms after the first key.");
                return true;
            }

            DrinkIfNeeded(me);
            if (!cast && Charges() < before)
                cast = true;
            if (cast)
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(40), "CastTownPortal");
                continue;
            }

            if (me.RightSkill != SkillId.TomeOfTownPortal)
            {
                input.PressKey(key);
                Clock.Sleep(TimeSpan.FromMilliseconds(20), "CastTownPortal");
                continue;
            }

            Aim(me.Position, me.Position, aimHeight: 0);
            input.RightClick();
            Clock.Sleep(TimeSpan.FromMilliseconds(40), "CastTownPortal");
        }

        Log($"Town portal: none opened from the skill key in 4 s (cast {cast}).");
        return false;
    }
}
