using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    /// <summary>Force-moves towards a nearby point; true when the player got close to it.</summary>
    // A closed door on the next stretch of the path (the map counts its doorway as open: the Monastery Gate's): opened
    // with a click first.
    private void OpenDoorInWay(IReadOnlyList<Point> path)
    {
        // (Opening it walks up to it: that walk must not open it again.)
        if (_openingDoor)
            return;
        var me = Player().Position;
        var ahead = path.Take(StepLength + 6).ToList();
        var area = Player().Area;
        if (reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable && Distance(me, o.Position) <= 15
                && !_stuckDoors.Contains((area, o.Position))
                && ahead.Any(p => Distance(p, o.Position) <= 3)).MinBy(o => Distance(me, o.Position)) is not { } door)
            return;
        Log($"Opening a {door.Class} at {door.Position}.");
        _openingDoor = true;
        try
        {
            if (!UseObject(door.Class, until: () => !reader.ReadObjects().Any(o => o.Id == door.Id && o.IsSelectable), only: door.Id))
            {
                // Not opened: a wall from now on in this level, and the way goes round it.
                Log($"The {door.Class} at {door.Position} does not open: going round it.");
                _stuckDoors.Add((area, door.Position));
                GridHere().Block(door.Position, radius: 2);
                throw new Stuck($"The {door.Class} at {door.Position} does not open.");
            }
        }
        finally
        {
            _openingDoor = false;
        }
    }

    private bool _openingDoor;
    private bool _hitWhileWalking;

    /// <summary>The doors (in any mode) within 2 subtiles of the line from a to b.</summary>
    private IEnumerable<GameObject> DoorsOnLine(Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        return reader.ReadObjects().Where(o => o.IsDoor).Where(o =>
        {
            var t = length == 0 ? 0 : Math.Clamp(((o.Position.X - a.X) * dx + (o.Position.Y - a.Y) * dy) / length, 0, 1);
            double px = a.X + t * dx - o.Position.X, py = a.Y + t * dy - o.Position.Y;
            return px * px + py * py <= 4;
        }).ToList();
    }

    /// <summary>A closed door (one that can still be clicked) within 2 subtiles of the line from a to b, if any.</summary>
    private GameObject? ClosedDoorOnLine(Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        return reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable).FirstOrDefault(o =>
        {
            var t = length == 0 ? 0 : Math.Clamp(((o.Position.X - a.X) * dx + (o.Position.Y - a.Y) * dy) / length, 0, 1);
            double px = a.X + t * dx - o.Position.X, py = a.Y + t * dy - o.Position.Y;
            return px * px + py * py <= 4;
        });
    }

    // Doors that would not open, by level (the same game's layout; a new game keeps the same map).
    private readonly HashSet<(AreaId, Point)> _stuckDoors = [];

    // ---- Objects and NPCs ----

    /// <summary>Where the player's level places an object (its first preset of that class), in world subtiles; null when it has none.</summary>
    public Point? PresetPosition(ObjectId objectClass, AreaId? area = null)
    {
        var level = Act[area ?? Player().Area];
        return level.Presets.FirstOrDefault(p => p.Kind == PresetKind.Object && p.ClassId == (int)objectClass) is { } preset && preset != default
            ? level.ToWorld(preset.Position)
            : null;
    }

    /// <summary>
    /// Walks up to the nearest object of the class (it must be in sight), and clicks it once the game says it is under
    /// the cursor; then waits up to 3 seconds for <paramref name="until"/>. False when there is no such object or it
    /// could not be clicked.
    /// </summary>
    public bool UseObject(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var player = Player();
            DrinkIfNeeded(player);
            // (That one object when asked: of two doors of a kind, the far one must not get the near one's clicks.)
            if (reader.ReadObjects().Where(o => o.Class == objectClass && (only is null || o.Id == only)).MinBy(o => Distance(player.Position, o.Position)) is not { } target)
            {
                // Not in sight yet: walk to where the level places it, then look again.
                if (attempt == 0 && PresetPosition(objectClass) is { } preset)
                {
                    WalkTo(GridHere(), preset, arriveWithin: 6, fight: !_retreating,
                        until: () => reader.ReadObjects().Any(o => o.Class == objectClass && Distance(Player().Position, o.Position) < 15));
                    continue;
                }

                Failure($"No {objectClass} in sight.");
                return false;
            }
            if (attempt > 0)
            {
                // Something (an NPC, a monster) stood in front of it: come at it from another side.
                var grid = GridHere();
                var sides = new[] { new Point(4, 0), new Point(0, 4), new Point(-4, 0), new Point(0, -4) };
                var side = sides[(attempt - 1) % sides.Length];
                var spot = grid.NearestWalkable(new Point(target.Position.X + side.X, target.Position.Y + side.Y)) ?? target.Position;
                WalkTo(grid, spot, arriveWithin: 1, fight: !_retreating);
            }
            else if (Distance(player.Position, target.Position) > 5)
            {
                // Up to a walkable spot near it (a door's own spot counts as solid: a walk to it finds no path).
                var grid = GridHere();
                if (grid.FindPathTo(player.Position, p => Distance(p, target.Position) <= 4, maxLength: 300) is { Count: > 1 } way)
                    WalkTo(grid, way[^1], arriveWithin: 1, fight: !_retreating);
                else if (Distance(player.Position, target.Position) > 10)
                    WalkTo(grid, target.Position, arriveWithin: 4, fight: !_retreating);
            }

            // The object clicked through the game's memory (see ClickTargets): no point on screen to find.
            var box = data.Objects.Find(target.Class)?.Selection;
            if (Clicks.Click($"Object:{(int)target.Class}", UnitType.Object, target.Id, target.Position, box is { IsEmpty: false } b ? b.Centre : null, (0, -30)))
            {
                var deadline = DateTime.UtcNow.AddSeconds(4);
                while (until is not null && !until() && DateTime.UtcNow < deadline)
                    Thread.Sleep(150);
                if (until is null || until())
                    return true;
            }
            else
            {
                Log($"The {target.Class} at {target.Position} was never under the cursor (try {attempt + 1}).");
            }
        }

        return false;
    }

    /// <summary>
    /// Walks up to the NPC and talks to them: opens their dialog, lets any quest speech run for up to
    /// <paramref name="speech"/> seconds, and closes it with Esc. False when the NPC is not in sight or the dialog did
    /// not open.
    /// </summary>
    public bool TalkTo(MonsterId npc, int speech = 2)
    {
        // (A quest speech, the click starting it, is enough: Tyrael has no menu, and Jerhyn after Duriel was clicked
        // three times through his speech, each click cutting it, and the Seven Tombs were never done.)
        if (!OpenDialog(npc, speechIsEnough: speech > 2))
            return false;
        Thread.Sleep(speech * 1000);
        CloseDialog();
        return true;
    }

    /// <summary>Walks up to the NPC and clicks them, leaving their dialog open; false when it did not open.</summary>
    public bool OpenDialog(MonsterId npc, bool speechIsEnough = false)
    {
        // An NPC of another act's town: there first. (After Countess runs the new game began in the Rogue Encampment,
        // and the Golden Bird's Meshif and Alkor were looked for there, between the stash and the town's middle, twenty
        // times over.)
        if (NpcTowns.TryGetValue(npc, out var npcTown) && Player().Area != npcTown)
        {
            Log($"{npc} lives in {npcTown}: going there first.");
            TravelTo(npcTown);
        }

        var level = Act[Player().Area];
        // A click that started the NPC's quest speech instead of the menu (a text box at the top, no menu: Akara after
        // the Forgotten Tower, Cain after Tristram): the next click, from where she stands, opens the menu.
        var spoke = false;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            Step = $"opening {npc}'s dialog, attempt {attempt}";
            if (reader.ReadMonsters().FirstOrDefault(m => m.Class == npc) is not { } who)
            {
                // Out of sight (units are in memory only near the player): walk to where the level places the NPC, else
                // towards the town's centre, where the NPCs stand.
                // Some NPCs have no preset of their own but stand at an object placed for them (Hratli's start and end
                // positions): try each in turn, the end one first.
                var homes = level.Presets.Where(p => p.Kind == PresetKind.Npc && p.ClassId == (int)npc)
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Object
                        && Enum.GetName((ObjectId)p.ClassId) is { } name && name.StartsWith(npc.ToString(), StringComparison.Ordinal)
                        && name.Contains("Position", StringComparison.Ordinal))
                        .OrderBy(p => Enum.GetName((ObjectId)p.ClassId)!.Contains("End", StringComparison.Ordinal) ? 0 : 1))
                    .Select(p => level.ToWorld(p.Position))
                    .Append(level.ToWorld(new Point(level.Collision!.Width / 2, level.Collision.Height / 2)))
                    .ToList();
                var home = homes[attempt % homes.Count];
                Log($"{npc} is not in sight: walking to {home}.");
                // Until the NPC is in sight close by: one seen at the edge of the loaded units (Fara 17 away) drops out
                // again, and the next attempt walked to the town's centre and back, round and round.
                WalkTo(GridHere(), home, arriveWithin: 5, fight: false,
                    until: () => reader.ReadMonsters().FirstOrDefault(m => m.Class == npc) is { } seen && Distance(Player().Position, seen.Position) <= 12, what: npc.ToString());
                continue;
            }

            Log($"{npc}: attempt {attempt}, at {who.Position}, {Distance(Player().Position, who.Position):F1} away, line {(GridHere().IsLineClear(Player().Position, who.Position) ? "clear" : "blocked")}.");
            // Up to the NPC on a side with nothing between (not behind a tent wall): the nearest such spot, another
            // one after a failed try.
            var grid = GridHere();
            var here = Player().Position;
            if (!spoke && (Distance(here, who.Position) > 5 || !grid.IsLineClear(here, who.Position) || attempt > 0))
            {
                var tried = attempt;
                var way = grid.FindPathTo(here, p =>
                    Distance(p, who.Position) is var d && d <= 4 && d >= 2 && grid.IsLineClear(p, who.Position)
                    && (tried == 0 || Distance(p, here) >= 3), maxLength: 250);
                if (way is { Count: > 0 })
                    WalkTo(grid, way[^1], arriveWithin: 1, fight: false, what: npc.ToString());
                else
                    WalkTo(grid, who.Position, arriveWithin: 4, fight: false, what: npc.ToString());
            }

            // NPCs wander: aim at where they are now, at heights up their body, and click once the game says the NPC
            // is under the cursor (a click on the ground beside them walks instead).
            var npcNow = reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who;
            if (Clicks.Click($"Npc:{(int)npc}", UnitType.Monster, who.Id, npcNow.Position, null, (0, -50)))
            {
                var clickedAt = DateTime.UtcNow;
                var deadline = clickedAt.AddSeconds(4);
                spoke = false;
                while (DateTime.UtcNow < deadline && !reader.ReadMenus().NpcInteract)
                {
                    // Standing beside the NPC with no menu after a second: the click began their speech (or missed);
                    // clicked again at once rather than after 4 s and a walk to another side (24 s at Cain).
                    if (DateTime.UtcNow - clickedAt > TimeSpan.FromSeconds(1.2) && Player() is { Mode: 1 or 5 } still
                        && Distance(still.Position, (reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who).Position) <= 4)
                    {
                        spoke = true;
                        break;
                    }

                    Thread.Sleep(150);
                }

                if (reader.ReadMenus().NpcInteract)
                    return true;
                if (spoke && speechIsEnough)
                {
                    Log($"{npc}: the click began their speech; it is let run, not clicked through.");
                    return true;
                }

                // (Cain in Nightmare's camp took four tries at 2,2 away with the line clear, 24 s: why each failed.)
                Log($"{npc}: clicked, but no dialog in 4 s; menus {reader.ReadMenus()}, now {Distance(Player().Position, (reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who).Position):F1} away, her mode {Player().Mode}.");
                Proof($"{npc}-no-dialog");
            }
            else
                Log($"{npc}: the click did not land on them (at {npcNow.Position}).");
        }

        Failure($"Could not open {npc}'s dialog.");
        return false;
    }

    /// <summary>Closes an NPC dialog and anything it opened (a speech, a shop) with Esc.</summary>
    public void CloseDialog()
    {
        for (var i = 0; i < 3 && (reader.ReadMenus() is { NpcInteract: true } or { NpcShop: true }); i++)
        {
            input.PressKey(Native.VkEscape);
            Thread.Sleep(300);
        }
    }

    // ---- Chests and shrines ----

    private readonly HashSet<UnitId> _usedObjects = [];

    /// <summary>
    /// Opens the chests within <see cref="ObjectReach"/> when no monster is within 15, and uses the shrines within
    /// <see cref="ShrineReach"/> that help now when no monster is within 8 (with <paramref name="shrinesOnly"/>, the
    /// shrines alone: travelling by teleport still takes them). A shrine's blessing (experience, skill, armor, combat,
    /// resistances, mana regeneration) only when none is on her (a new one replaces the old), but an experience shrine
    /// replaces any other; health, mana and refill when life or mana is low; never the harmful ones (fire, monster,
    /// exploding, poison) or the exchange and portal ones. What a chest drops is picked up after.
    /// </summary>
    public void UseNearbyObjects(bool shrinesOnly = false)
    {
        var player = Player();
        // (Not from within another's walk: the walk to a chest ran this again, and four chests were clicked in one
        // second, none waited for, their gold left lying.)
        if (_usingObject || _retreating || Healers.ContainsKey(player.Area) || Enemies(player.Position, 8).Any())
            return;
        var chests = !shrinesOnly && !Enemies(player.Position, 15).Any();
        var life = player.LifePercent ?? 100;
        var mana = player.ManaPercent ?? 100;
        var blessings = player.States.Where(s => s is >= StateId.ShrineArmor and <= StateId.ShrineExperience).ToList();
        bool Helps(ShrineType shrine) => shrine switch
        {
            ShrineType.ExperienceShrine => !blessings.Contains(StateId.ShrineExperience),
            ShrineType.SkillShrine or ShrineType.ArmorShrine or ShrineType.CombatShrine
                or ShrineType.ResistFireShrine or ShrineType.ResistColdShrine or ShrineType.ResistLightningShrine
                or ShrineType.ResistPoisonShrine => blessings.Count == 0,
            ShrineType.ManaRegenShrine => blessings.Count == 0 || (mana < 75 && !blessings.Contains(StateId.ShrineExperience)),
            ShrineType.GemShrine => true,
            ShrineType.HealthShrine => life < 75,
            ShrineType.ManaShrine => mana < 75,
            ShrineType.RefillShrine => life < 75 || mana < 75,
            _ => false,
        };

        // A locked chest only with a key carried (the click uses it); without one it stays for later, not marked used.
        var hasKey = KeysCarried() > 0;
        // Only in the level she stands in: the game shows the objects of the level beyond a seam too, and a chest just
        // over it (the Black Marsh's, a step into the Tamoe Highland) drew her back across, after which the way on to
        // the next warp was looked for in the level she had left ("Could not find the entrance to PitLevel1", a town
        // portal and the waypoint, three times over in one run).
        var level = Act[player.Area];
        bool InLevel(Point p) => level.ToLocal(p) is var local && level.Collision?.IsCovered(local.X, local.Y) != false;
        var target = reader.ReadObjects()
            .Where(o => o.IsSelectable && !_usedObjects.Contains(o.Id) && InLevel(o.Position)
                        && (o.Shrine is { } shrine
                            ? Distance(player.Position, o.Position) <= ShrineReach && Helps(shrine)
                            : chests && (o.IsChest || o.IsSuperChest) && Distance(player.Position, o.Position) <= ObjectReach
                              && (hasKey || (o.InteractType & InteractType.Locked) == 0)))
            // An experience shrine before anything else.
            .OrderBy(o => o.Shrine == ShrineType.ExperienceShrine ? 0 : 1).ThenBy(o => Distance(player.Position, o.Position))
            .FirstOrDefault();
        if (target is null)
            return;
        _usedObjects.Add(target.Id);
        Log(target.Shrine is { } kind ? $"Using a {kind.GetName() ?? kind.ToString()}."
            : $"Opening a {((target.InteractType & InteractType.Locked) != 0 ? "locked " : "")}{target.Class}.");
        _usingObject = true;
        try
        {
            // That one object (not the nearest of its class), and for a chest the drop waited for (it falls a moment
            // after the lid opens: picked up at once, nothing was there yet).
            var groundBefore = reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Ground).Select(i => i.Id).ToHashSet();
            if (!UseObject(target.Class, only: target.Id))
                return;
            if (target.IsChest || target.IsSuperChest)
            {
                var deadline = DateTime.UtcNow.AddMilliseconds(900);
                while (DateTime.UtcNow < deadline && !reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Ground
                           && !groundBefore.Contains(i.Id) && Distance(i.Position, target.Position) <= 8))
                    Thread.Sleep(30);
                Thread.Sleep(150); // the rest of the drop
            }

            PickUpNearby();
        }
        finally
        {
            _usingObject = false;
        }
    }

    private bool _usingObject;
}
