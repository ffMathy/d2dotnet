using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

/// <summary>
/// What every task of the bot uses: reading the game, aiming, walking, travelling between levels, fighting with the
/// class's combat, drinking potions and exploring a level.
/// </summary>
/// <remarks>
/// It only reads the game's memory and sends the mouse and keys a player would: as window messages (the game can be in
/// the background; the real cursor is borrowed for about 80 ms per click or key, as the game aims at it) or synthesized
/// (the game must be in front, and the bot pauses while it is not). It stops when End is pressed, when life is low with
/// no potion left, or when it is stuck.
/// </remarks>
internal sealed class Bot(GameReader reader, GameDatabase data, MapGenerator maps, GameWindow window, IGameInput input)
{
    /// <summary>When she was last seen flinching from a hit (mode 4, get hit): a hit-locked caster casts nothing.</summary>
    public DateTime LastFlinch = DateTime.MinValue;

    private bool FlinchedLately(MainPlayer player)
    {
        if (player.Mode == 4)
            LastFlinch = DateTime.UtcNow;
        return DateTime.UtcNow - LastFlinch < TimeSpan.FromSeconds(2);
    }

    public const int FightRange = 18; // subtiles: monsters nearer than this are fought
    public const int StepLength = 10; // subtiles between the points the bot moves to

    private DateTime _lastPotion = DateTime.MinValue;
    // The last healing (or mana) potion and the life (mana) then: a potion heals over several seconds, so another waits.
    private DateTime _lastThawing = DateTime.MinValue;
    private DateTime _lastHealing = DateTime.MinValue, _lastMana = DateTime.MinValue, _lastAntidote = DateTime.MinValue, _lastStatesLog = DateTime.MinValue;
    private int _lifeAtHealing;
    private bool _retreating;
    private GeneratedAct? _act;
    private KeyBindings? _keys;

    public GameReader Reader => reader;

    public GameDatabase Data => data;

    public GameWindow Window => window;

    public IGameInput Input => input;

    public ICombat Combat { get; set; } = new ClassCombat();

    /// <summary>What the bot thinks of items.</summary>
    public ItemRules Items { get; } = new(data);

    /// <summary>The key bindings, read once.</summary>
    public KeyBindings Keys => _keys ??= reader.ReadKeyBindings();

    /// <summary>Reads the key bindings again (after binding skills).</summary>
    public void RefreshKeys() => _keys = null;

    /// <summary>
    /// Reads the game's skill hotkeys again and binds the skills the bot casts (the class's attack skills, Teleport and
    /// the town portal tome) where one has lost its key: a new game loads the character's saved hotkeys (IceBolt on F1,
    /// FireBolt on F2), undoing the bot's bindings, and a key read before then pressed something else (Teleport's F5
    /// selected nothing for a day and a half: 13,000 "teleports" that never moved her). Returns how many were bound.
    /// </summary>
    public int BindSkillKeys()
    {
        RefreshKeys();
        var bound = SkillBinder.Bind(this, ClassCombat.AttackSkillsOf(Player().Class).Append(SkillId.Teleport).Append(SkillId.TomeOfTownPortal));
        RefreshKeys();
        return bound;
    }

    private DateTime _keysCheckedAt = DateTime.MinValue;

    // A skill key that did not select its skill: the bindings are read again and bound anew, at most every 10 s.
    internal void SkillKeyFailed(SkillId skill)
    {
        if (DateTime.UtcNow - _keysCheckedAt < TimeSpan.FromSeconds(10))
            return;
        _keysCheckedAt = DateTime.UtcNow;
        var bound = BindSkillKeys();
        Log($"{skill}'s key did not select it: the game's hotkeys read again, {bound} skills bound anew.");
    }

    /// <summary>The generated map of the act the player is in, generated again when the act or the game changes.</summary>
    public GeneratedAct Act
    {
        get
        {
            var context = reader.ReadMapContext() ?? throw new BotStopped("Not in a game any more.");
            var act = data.Levels.Find(context.Area)?.Act ?? throw new BotStopped($"{context.Area} is in no act.");
            if (_act is null || _act.Act != act || _act.Seed != context.Seed || _act.Difficulty != context.Difficulty)
                _act = maps.Generate(context.Seed, context.Difficulty, act);
                Items.Difficulty = context.Difficulty;
                Items.IsRunewordBase ??= item => Runewords.IsWorthyBase(item);
            return _act;
        }
    }

    // ---- Reading ----

    /// <summary>The main player; stops the bot when End is pressed or the game is gone.</summary>
    // When the player came into the level (for how long the first move takes after it).
    private DateTime? _arrivedAt;

    public MainPlayer Player()
    {
        if (Native.IsKeyDown(Native.VkEnd))
            throw new BotStopped("End pressed.");
        var player = reader.ReadMainPlayer() ?? throw new BotStopped("Not in a game any more.");
        if (!_respawning && (player.GetStat(StatId.Life) ?? 0) == 0) // a dead character has no life stat left, or 0
        {
            Proof("died");
            throw new Died(player.Area, player.Position);
        }

        if (player.Area != _lastArea)
        {
            _lastArea = player.Area;
            _arrivedAt = DateTime.UtcNow;
            Proof($"arrived in {player.Area}");
        }

        WatchForStuck(player);
        return player;
    }

    /// <summary>How long she may stay within the same 10 by 10 tiles (50 by 50 subtiles) before the bot stops.</summary>
    public static readonly TimeSpan StuckLimit = TimeSpan.FromMinutes(5);

    private const int StuckBox = 25; // subtiles either way from where she settled: 10 tiles across
    private (AreaId Area, Point At) _settled;
    private DateTime _settledSince = DateTime.UtcNow;
    private DateTime _lastSeen = DateTime.UtcNow;

    // Stuck detection: within the same 10 by 10 tiles of one level for more than five minutes (a door that will not
    // open, a warp that does not take her, a fight that goes nowhere), a screenshot and the bot stops, so the cause is
    // fixed rather than retried for hours. Time out of a game (a new game being made) does not count.
    private void WatchForStuck(MainPlayer player)
    {
        var now = DateTime.UtcNow;
        var away = now - _lastSeen > TimeSpan.FromSeconds(30);
        _lastSeen = now;
        if (away || player.Area != _settled.Area
            || Math.Abs(player.Position.X - _settled.At.X) > StuckBox || Math.Abs(player.Position.Y - _settled.At.Y) > StuckBox)
        {
            _settled = (player.Area, player.Position);
            _settledSince = now;
            return;
        }

        if (now - _settledSince <= StuckLimit)
            return;
        var message = $"Stuck: within 10 tiles of {_settled.At} in {player.Area} for {(now - _settledSince).TotalMinutes:F0} minutes (doing: {Step}).";
        _settledSince = now; // (the screenshot below reads the player again)
        Failure(message);
        throw new BotStopped(message);
    }

    private bool _respawning;

    /// <summary>
    /// Dead: Esc pressed every 1.5 seconds (the death screen takes it only once the fall is over) until she is alive
    /// again in town, up to 30 seconds. True when she is alive.
    /// </summary>
    public bool ComeBackFromDeath()
    {
        CorpseGuard.Died(this, reader.ReadMainPlayer()?.Area ?? AreaId.None);
        _respawning = true;
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline && reader.ReadMainPlayer() is { } p && (p.GetStat(StatId.Life) ?? 0) == 0)
            {
                input.PressKey(Native.VkEscape);
                Thread.Sleep(1500);
            }
        }
        finally
        {
            _respawning = false;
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

    /// <summary>
    /// Leaves the danger by leaving the game: Save and Exit (the single player menu stops the game at once), and a new
    /// game, where the character starts again in town with the monsters back; quicker and safer than a portal, and the
    /// next try is more experience.
    /// </summary>
    public void ExitAndRetry(string reason)
    {
        Log($"{reason} Leaving the game to try again.");
        Proof("leaving the game");
        _portalArea = null;
        ClosePanels();
        GameSession.NewGame(this);
        HealInTown();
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
            if (Distance(here, corpse.Position) is < 3 or > 5
                && grid.FindPathTo(here, p => Distance(p, corpse.Position) is >= 3 and <= 5 && (attempt == 0 || Distance(p, here) >= 2), maxLength: 200) is { Count: > 1 } way)
                WalkTo(grid, way[^1], arriveWithin: 1, fight: true);
            // Still on it (no path found off it: 1.4 away for seven tries, the bot stopped twice): a plain step off, to a
            // walkable spot 4 to 6 away, another side each try.
            if (Distance(Player().Position, corpse.Position) < 3)
            {
                var off = new[] { (5, 0), (0, 5), (-5, 0), (0, -5), (4, 4), (-4, -4), (4, -4), (-4, 4) }
                    .Skip(attempt).Concat(new[] { (5, 0), (0, 5), (-5, 0), (0, -5) })
                    .Select(d => new Point(corpse.Position.X + d.Item1, corpse.Position.Y + d.Item2))
                    .FirstOrDefault(grid.IsWalkable);
                if (off != default)
                {
                    Log($"Standing on her corpse: stepping off to {off}.");
                    MoveTo(off);
                    Thread.Sleep(600);
                }
            }

            // (From the third try, found on the screen: the hooked click left it lying under her five times over, two
            // runs in a row, and the bot stopped.)
            Log($"Corpse: try {attempt + 1}, {Distance(Player().Position, corpse.Position):F1} away{(attempt == 4 ? ", searched for on the screen" : "")}.; skills: left {Player().LeftSkill}, right {Player().RightSkill}.");
            if (attempt == 0)
                Log($"Corpse: players {string.Join("; ", reader.ReadPlayers().Select(p => $"{p.Name} {p.Id} at {p.Position} corpse {p.IsCorpse} mode {p.Mode}"))}; she wears {reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Equipped)} items.");
            if (Clicks.Click("Corpse", UnitType.Player, corpse.Id, corpse.Position, null, (0, -15), onScreen: attempt == 4))
                Thread.Sleep(1000);
        }

        if (reader.ReadPlayers().Any(p => p.IsCorpse))
            Failure("Could not pick up the corpse.");
        else
        {
            Log("The corpse is picked up.");
            CorpseGuard.PickedUp(this);
        }
    }

    public IEnumerable<Monster> Enemies(Point from, int range) =>
        // (Not the barbarians freed from their cages in the Frigid Highlands, POW: she stepped back from one as from a monster.)
        reader.ReadMonsters().Where(m => m.IsEnemy && m.Class != MonsterId.POW && Distance(from, m.Position) <= range).OrderBy(m => Distance(from, m.Position));

    // ---- Travel ----

    /// <summary>Goes to <paramref name="area"/> through the act's exits, fighting what comes near on the way when asked.</summary>
    public void TravelTo(AreaId area, bool fight = true)
    {
        var outer = _travelling;
        _travelling = true;
        try
        {
            Travel(area, fight);
        }
        finally
        {
            _travelling = outer;
        }
    }

    // On the way somewhere (not clearing a level): monsters too low to give good experience are run past.
    private bool _travelling;

    /// <summary>
    /// Monster levels this far below the character's give little experience (the game cuts it once the character is
    /// more than five levels above the monster), so a travelling character runs past them.
    /// </summary>
    public const int LowExperienceGap = 5;

    /// <summary>True when the monster's level (its area's, +2 for a champion, +3 for a unique) is worth fighting for.</summary>
    /// <summary>True when the monster's hits drain mana: a Ghost or another of its kind, a will-o'-wisp, or a unique with Mana Burn.</summary>
    public bool DrainsMana(Monster monster) =>
        data.Monsters.Find(monster.Class)?.DrainsMana == true || monster.Mods.Contains(ManaBurnMod);

    // monumod.txt: manahit (a unique's Mana Burn).
    private const int ManaBurnMod = 25;

    /// <summary>True when the character's attack costs mana (a spell on the right button, not Attack).</summary>
    public static bool AttackUsesMana(MainPlayer player) => player.RightSkill != SkillId.AttackSkill;

    public bool GivesExperience(MainPlayer player, Monster monster)
    {
        if (data.Levels.Find(player.Area)?.MonsterLevelIn(Act.Difficulty) is not { } level || level <= 0)
            return true;
        level += monster.Type switch { MonsterType.Champion => 2, MonsterType.Unique or MonsterType.SuperUnique => 3, _ => 0 };
        return level >= player.Level - LowExperienceGap;
    }

    private void Travel(AreaId area, bool fight = true)
    {
        var hops = 0;
        while (Player().Area != area)
        {
            if (++hops > 40)
                throw new BotStopped($"Travelling to {area} takes too many steps.");
            var here = Player().Area;
            var entry = Player().Position; // where the player came into the level (the way back is there)
            // In another act: to this act's town, and the waypoint there to that act's town (a town's is always active).
            if (data.Levels.Find(area)?.Act is { } targetAct && targetAct != Act.Act)
            {
                if (here != Town)
                {
                    Travel(Town, fight);
                    continue;
                }

                var town = data.Levels.Where(l => l.Act == targetAct).Select(l => l.Id).First(Healers.ContainsKey);
                Log($"{here} -> {town} by waypoint (on to {area}, in {targetAct}).");
                if (!UseWaypoint(town))
                    throw new BotStopped($"The waypoint did not take her to {town}.");
                WaitWhileLoading();
                continue;
            }

            // The Arcane Sanctuary is a portal's, in the Palace Cellar's third level.
            if (area == AreaId.ArcaneSanctuary && here != AreaId.PalaceCellarLevel3 && Act.FindRoute(here, area) is null)
            {
                Travel(AreaId.PalaceCellarLevel3, fight);
                continue;
            }

            if (area == AreaId.ArcaneSanctuary && here == AreaId.PalaceCellarLevel3)
            {
                if (PresetPosition(ObjectId.ArcaneSanctuaryPortal) is { } portalSpot)
                    WalkTo(GridHere(), portalSpot, arriveWithin: 6, fight: fight);
                if (!UseObject(ObjectId.ArcaneSanctuaryPortal, until: () => Player().Area == AreaId.ArcaneSanctuary))
                    throw new Stuck("Could not take the portal to the Arcane Sanctuary.");
                WaitForArea(AreaId.ArcaneSanctuary, seconds: 10);
                continue;
            }

            ActivateWaypointHere();
            // To town from more than a level away: a town portal is quicker than any walk (a few scrolls kept for flight).
            if (area == Town && !_retreating && (Act.FindRoute(here, area)?.Count ?? int.MaxValue) > 1 && TownPortals() >= 3)
            {
                Log($"{here} -> {area} by town portal.");
                if (TownPortalHome($"to town from {here}: a portal is quicker than the walk"))
                    continue;
            }
            if (TakePortalBack(area))
                continue;
            if (TakeWaypointTowards(area))
                continue;
            // Only over seams a walk crosses: the map joins the Spider Forest and the Flayer Jungle, but no walkable way
            // leads from one into the other, and each run began with that walk, a portal home and the way round.
            var route = Act.FindRoute(here, area, _failedSeams.Where(f => f.Seed == Act.Seed).Select(f => (f.From, f.To)).ToHashSet());
            while (route?.Where(s => s.Exits[0].Kind != ExitKind.Warp && !SeamWalkable(s)).Select(s => (RouteStep?)s).FirstOrDefault() is { } closed)
            {
                Log($"The map joins {closed.From.Id} and {closed.To.Id}, but no walkable way leads from one into the other: round it.");
                _failedSeams.Add((Act.Seed, closed.From.Id, closed.To.Id));
                route = Act.FindRoute(here, area, _failedSeams.Where(f => f.Seed == Act.Seed).Select(f => (f.From, f.To)).ToHashSet());
            }

            if (route is null)
            {
                // Tristram and other levels a portal leads to have no exits: take the red portal back.
                if (reader.ReadObjects().FirstOrDefault(o => o.IsRedPortal) is { } portal)
                {
                    Log($"No way from {here} to {area} on foot: taking the red portal.");
                    UseObject(portal.Class, until: () => Player().Area != here);
                    WaitForArea(Player().Area, seconds: 8);
                    continue;
                }

                // No way on foot from here (the Lost City to the Canyon of the Magi, past the Arcane Sanctuary): to town,
                // where the waypoints are, and on from there.
                if (here != Town && area != Town && TownPortals() > 0)
                {
                    Log($"No way from {here} to {area} on foot: to town by town portal first.");
                    if (TownPortalHome($"no way from {here} to {area} on foot: to the waypoints in town"))
                        continue;
                }

                // No portal either (the Lost City with no scrolls: the bot stopped at each of 23 restarts): the waypoint
                // home, else a new game, which starts in town.
                if (here != Town && TakeWaypointTowards(Town))
                    continue;
                if (here != Town && !_newGameForRoute)
                {
                    _newGameForRoute = true;
                    Log($"No way from {here} to {area}, no portal and no waypoint: a new game, in town.");
                    GameSession.NewGame(this);
                    continue;
                }

                throw new BotStopped($"No route from {here} to {area}.");
            }

            var step = route[0];
            Log($"{here} -> {step.To.Id}{(route.Count > 1 ? $" (then {string.Join(", ", route.Skip(1).Select(s => s.To.Id))})" : "")}.");
            try
            {
                if (step.Exits[0].Kind == ExitKind.Warp)
                    TakeWarp(step, fight, entry);
                else
                    CrossSeam(step, fight);
            }
            catch (Stuck stuck) when (here != Town && !_portalAfterStuck && TownPortals() > 0)
            {
                // No way to the next level on foot (the Durance of Hate's first level: the map puts its stairs back to
                // Travincal where no path leads, and a new game followed, again and again): home by portal, and on by
                // waypoint from there.
                Log($"{stuck.Message} To town by town portal, and on by waypoint.");
                // Not by a waypoint that leads to the same warp again (Catacombs 2's stairs up, never under the cursor:
                // the waypoint back to them and the same failure, twenty minutes round).
                if (step.Exits[0].Kind == ExitKind.Warp)
                    _stuckWarps.Add((Act.Seed, here, step.To.Id));
                // A seam that found no way through (the Spider Forest into the Flayer Jungle: the map joins them, but no
                // path led there, and the portal home and the walk back failed the same, 40 times, until the bot stopped):
                // another way round next time (by the Great Marsh).
                else
                    _failedSeams.Add((Act.Seed, here, step.To.Id));
                _portalAfterStuck = true;
                try
                {
                    if (!TownPortalHome($"stuck on the way from {here}: to town, to go round another way"))
                        throw;
                    // Not back through it: it leads to where she was stuck (at 09:44 the portal took her straight back
                    // into the Durance, and the same no-path ended the game).
                    ForgetPortal();
                }
                finally
                {
                    _portalAfterStuck = false;
                }
            }
        }
    }

    // True while a stuck walk is being left by portal (not again from inside it).
    private bool _portalAfterStuck;

    // ---- Waypoints ----

    // The waypoint panel (waypointspaneloriginalhd.json and its expansion version, a left panel): five act tabs from
    // (148, 201), 174 by 70 with -1 between; the act's waypoints from (152, 264), 123 apart.
    private const int WaypointTabX = 148, WaypointTabY = 201, WaypointTabWidth = 173, WaypointTabHeight = 70;
    private const int WaypointRowX = 152, WaypointRowY = 264, WaypointRowStep = 123;

    /// <summary>
    /// Activates the waypoint of the level the player is in when it is not activated yet and close by (40 subtiles):
    /// a click on it opens the waypoint menu, which is closed again.
    /// </summary>
    public void ActivateWaypointHere()
    {
        // A level with a waypoint the character lacks: that first, before going on (it saves the walk next time).
        ActivateWaypoint(force: false);
    }

    /// <summary>
    /// Activates the waypoint of the level she stands in (walking to it and clicking it): unless forced, only one not on
    /// record yet. True when it is on record afterwards.
    /// </summary>
    public bool ActivateWaypoint(bool force)
    {
        var player = Player();
        if (force && !Healers.ContainsKey(player.Area) && data.Levels.Find(player.Area) is { Waypoint: < 255 } && PresetWaypoint() is { } at)
        {
            Log($"Activating the {player.Area} waypoint.");
            WalkTo(GridHere(), at, arriveWithin: 6, fight: true);
            if (reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class is { } wp && UseObject(wp, until: () => reader.ReadMenus().Waypoint))
            {
                RememberWaypoint(player.Area);
                Thread.Sleep(400);
                ClosePanels();
                return true;
            }

            Failure($"Could not activate the {player.Area} waypoint.");
            return false;
        }

        ActivateWaypointHereOnce(player);
        return HasWaypoint(Player(), player.Area);
    }

    private void ActivateWaypointHereOnce(MainPlayer player)
    {
        if (_retreating || Healers.ContainsKey(player.Area) || HasWaypoint(player, player.Area)
            || data.Levels.Find(player.Area) is not { Waypoint: < 255 } || PresetWaypoint() is not { } spot)
            return;
        Log($"Activating the {player.Area} waypoint.");
        WalkTo(GridHere(), spot, arriveWithin: 6, fight: true);
        if (reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class is { } waypoint
            && UseObject(waypoint, until: () => reader.ReadMenus().Waypoint))
        {
            RememberWaypoint(player.Area);
            Thread.Sleep(400);
            ClosePanels();
        }
        else
        {
            Failure($"Could not activate the {player.Area} waypoint.");
        }
    }

    // ---- The waypoints the character has: what memory says (it can miss them), and what the bot saw ----

    private HashSet<AreaId>? _knownWaypoints;
    private Difficulty? _knownWaypointsOf;
    private readonly HashSet<AreaId> _failedWaypoints = [];

    private string WaypointsFile(string character) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D2Dotnet", $"waypoints-{character}{(reader.ReadMapContext()?.Difficulty is { } d and not Difficulty.Normal ? $"-{d}" : "")}.txt");

    private HashSet<AreaId> KnownWaypoints(MainPlayer player)
    {
        // (Per difficulty: Nightmare's waypoints are not Normal's.)
        var difficulty = reader.ReadMapContext()?.Difficulty;
        if (_knownWaypoints is not null && _knownWaypointsOf == difficulty)
            return _knownWaypoints;
        _knownWaypointsOf = difficulty;
        _knownWaypoints = [];
        try
        {
            foreach (var line in File.Exists(WaypointsFile(player.Name)) ? File.ReadAllLines(WaypointsFile(player.Name)) : [])
            {
                if (Enum.TryParse<AreaId>(line, out var area))
                    _knownWaypoints.Add(area);
            }
        }
        catch (IOException)
        {
        }

        return _knownWaypoints;
    }

    /// <summary>True when the character has the waypoint: in memory's list, or activated or used by the bot before.</summary>
    public bool HasWaypoint(MainPlayer player, AreaId area) =>
        Healers.ContainsKey(area) || player.AvailableWaypoints.Contains(area) || KnownWaypoints(player).Contains(area);

    /// <summary>
    /// True once she has been in the act: she stands in it or a later one, or the bot has a waypoint of it on record
    /// (towns are recorded on every visit). The way on to an act is not taken again to come back to it.
    /// </summary>
    public bool HasBeenInAct(ActId act) =>
        Act.Act >= act || KnownWaypoints(Player()).Any(w => data.Levels.Find(w)?.Act is { } a && a >= act);

    /// <summary>The waypoint areas of the act, its town's left out.</summary>
    public IReadOnlyList<AreaId> WaypointsOf(ActId act) =>
        data.Levels.Where(l => l.Act == act && l.Waypoint < 255 && !Healers.ContainsKey(l.Id)).Select(l => l.Id).ToList();

    /// <summary>Records the town she stands in (a town's waypoint is always active): she has been in its act.</summary>
    public void RememberTown()
    {
        if (Player().Area is var area && Healers.ContainsKey(area))
            RememberWaypoint(area);
    }

    public void RememberWaypoint(AreaId area)
    {
        var player = Player();
        if (!KnownWaypoints(player).Add(area))
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(WaypointsFile(player.Name))!);
            File.WriteAllLines(WaypointsFile(player.Name), KnownWaypoints(player).Select(a => a.ToString()));
        }
        catch (IOException)
        {
        }
    }

    // Warps that could not be entered (the map's seed, from, to): no waypoint that leads straight back to one.
    private readonly HashSet<(uint Seed, AreaId From, AreaId To)> _stuckWarps = [];

    /// <summary>
    /// Takes a waypoint towards <paramref name="area"/> when the player's level has one, the player has the waypoint
    /// that leaves the fewest levels to walk, and it saves at least two of them. True when it took one.
    /// </summary>
    private bool TakeWaypointTowards(AreaId area)
    {
        var player = Player();
        var act = Act;
        if (_retreating || act[player.Area].Waypoints.Count == 0 || act.Find(area) is null)
            return false;
        if (PresetWaypoint() is not { } waypoint)
            return false;
        var toWaypoint = Distance(player.Position, waypoint);
        // The activated waypoints are not in memory's list (Reign of the Warlock): the bot's own record of them counts.
        var walking = act.FindRoute(player.Area, area)?.Count ?? int.MaxValue;
        var best = player.AvailableWaypoints.Concat(KnownWaypoints(player)).Distinct()
            .Where(w => w != player.Area && act.Find(w) is not null && !_failedWaypoints.Contains(w)
                && !(act.FindRoute(w, area) is { Count: > 0 } way && _stuckWarps.Contains((act.Seed, w, way[0].To.Id))))
            .Select(w => (Area: w, Left: act.FindRoute(w, area)?.Count ?? int.MaxValue))
            .Where(w => w.Left != int.MaxValue)
            .OrderBy(w => w.Left)
            .FirstOrDefault();
        if (best.Area == default || best.Left > walking - 2)
            return false;
        // Only a waypoint close enough for what it saves: 60 subtiles, and 60 more for each level saved past two (a
        // walk across a level to one, through its monsters, is no shortcut for one level). In town, any.
        if (!Healers.ContainsKey(player.Area) && toWaypoint > 60 + 60 * Math.Max(0, walking - best.Left - 2))
            return false;

        Log($"Taking the waypoint to {best.Area} ({best.Left} levels from {area}, instead of {walking} on foot).");
        return UseWaypoint(best.Area);
    }

    /// <summary>Uses the level's waypoint to go to <paramref name="destination"/>, which the player must have.</summary>
    public bool UseWaypoint(AreaId destination)
    {
        if (data.Levels.Find(destination) is not { Waypoint: < 255 } info)
            return false;
        var first = data.Levels.Where(l => l.Act == info.Act && l.Waypoint < 255).Min(l => l.Waypoint);
        var row = info.Waypoint - first;
        var tab = (int)info.Act;

        var waypoint = reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class;
        if (waypoint is null)
        {
            if (PresetWaypoint() is { } spot)
                WalkTo(GridHere(), spot, arriveWithin: 6, fight: true);
            waypoint = reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class;
        }

        if (waypoint is null || !UseObject(waypoint.Value, until: () => reader.ReadMenus().Waypoint))
        {
            Failure("Could not open the waypoint.");
            return false;
        }

        Thread.Sleep(400);
        Ui.ClickLeftPanel((WaypointTabX + WaypointTabWidth * tab + WaypointTabWidth / 2, WaypointTabY + WaypointTabHeight / 2));
        Thread.Sleep(300);
        Ui.ClickLeftPanel((WaypointRowX + 300, WaypointRowY + WaypointRowStep * row + WaypointRowStep / 2));
        if (WaitForArea(destination, seconds: 10))
        {
            RememberWaypoint(destination);
            return true;
        }

        Log($"The waypoint did not take the player to {destination}.");
        _failedWaypoints.Add(destination); // not activated after all: not tried again
        if (_knownWaypoints?.Remove(destination) == true)
        {
            Log($"Forgetting the {destination} waypoint.");
            try
            {
                File.WriteAllLines(WaypointsFile(Player().Name), _knownWaypoints.Select(a => a.ToString()));
            }
            catch (IOException)
            {
            }
        }
        CloseDialog();
        if (reader.ReadMenus().Waypoint)
        {
            input.PressKey(Native.VkEscape);
            Thread.Sleep(300);
        }

        return false;
    }

    private GameUi? _ui;

    /// <summary>Where units are clicked (see <see cref="ClickTargets"/>).</summary>
    public ClickTargets Clicks => _clicks ??= new ClickTargets(this);

    private HoverOverride? _hover;

    private Runewords? _runewords;

    /// <summary>The runewords her runes make, and the bases for them.</summary>
    public Runewords Runewords => _runewords ??= new Runewords(this);

    /// <summary>
    /// The game's hovered unit held by the bot (null without the hooks): casts and clicks go at a unit by its id, not by
    /// a pixel inside its selection box.
    /// </summary>
    public HoverOverride? Hover => input.Hook is { } hook
        ? _hover ??= new HoverOverride(hook, unchecked(reader.Process.ModuleBaseAddress + reader.Offsets.Hover))
        : null;

    private ClickTargets? _clicks;

    /// <summary>The game's panels, for the bot's own use (waypoints, the inventory).</summary>
    public GameUi Ui => _ui ??= new GameUi(this);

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

    // Where the player's level places its waypoint, in world subtiles.
    private Point? PresetWaypoint()
    {
        var level = Act[Player().Area];
        return level.Waypoints.Count > 0 ? level.ToWorld(level.Waypoints[0].Position) : null;
    }

    private void TakeWarp(RouteStep step, bool fight, Point? entry = null)
    {
        var grid = new MapGrid(step.From);
        // The nearest way in, but not one that would not take her before (Lut Gholein's trap door by a guard: the other
        // way into the sewers works), while there is another.
        var exits = step.Exits.Where(e => !_failedWarps.Contains((step.From.Id, step.From.ToWorld(e.Position)))).ToList();
        var exit = (exits.Count > 0 ? exits : step.Exits).MinBy(e => Distance(Player().Position, step.From.ToWorld(e.Position)));
        var warp = step.From.ToWorld(exit.Position);
        // Up to the map's spot while the game has not loaded the warp itself (it is read from memory once it has).
        if (!reader.ReadWarps().Any(w => Distance(w.Position, warp) <= 40))
        {
            try
            {
                WalkTo(grid, warp, arriveWithin: 6, fight);
            }
            catch (Stuck) when (reader.ReadWarps().Where(w => Distance(w.Position, Player().Position) <= 15 && !_failedWarps.Contains((step.From.Id, w.Position)))
                                    .MinBy(w => Distance(w.Position, Player().Position)) is { } beside)
            {
                // No way to the map's spot, a warp beside her (she has just come through it): the stairs from the
                // Durance of Hate's first level back to Travincal are where she arrives, but the map placed them 180 away
                // behind walls, and three new games in a row went on it.
                Log($"No way to {step.To.Id}'s warp at {warp}: taking the one beside her at {beside.Position}.");
                EnterWarp(beside.Position, step.To.Id, entry);
                // (One that led elsewhere is not taken again: the Durance's stairs down, five times in a row.)
                if (Player().Area != step.To.Id)
                    _failedWarps.Add((step.From.Id, beside.Position));
                return;
            }
        }

        try
        {
            EnterWarp(warp, step.To.Id, entry);
        }
        catch (Stuck) when (step.Exits.Count > 1)
        {
            _failedWarps.Add((step.From.Id, warp));
            throw;
        }
    }

    // Ways into a level that would not take her (by level and map spot), for the rest of the run.
    private readonly HashSet<(AreaId, Point)> _failedWarps = [];

    // Seams found walkable or not, by act seed, from and to.
    private readonly Dictionary<(uint Seed, AreaId From, AreaId To), bool> _walkableSeams = [];

    /// <summary>True when a walk leads from the main part of the step's level into the main part of the next.</summary>
    private bool SeamWalkable(RouteStep step)
    {
        var key = (Act.Seed, step.From.Id, step.To.Id);
        if (_walkableSeams.TryGetValue(key, out var known))
            return known;
        var (from, to) = (MainRegion(step.From), MainRegion(step.To));
        var grid = new MapGrid(step.From, step.To);
        var walkable = from.Count == 0 || to.Count == 0
                       || grid.FindPathTo(from.First(), p => to.Contains(p)) is not null;
        return _walkableSeams[key] = walkable;
    }

    // The largest walkable part of each level (world subtiles), by act seed and level.
    private readonly Dictionary<(uint Seed, Difficulty Difficulty, AreaId Area), HashSet<Point>> _mainRegions = [];

    /// <summary>
    /// The level's largest walkable part, its subtiles reached from one another on foot (steps as the path search takes
    /// them): small pockets walled off from the rest are left out.
    /// </summary>
    private HashSet<Point> MainRegion(MapLevel level)
    {
        var key = (Act.Seed, Act.Difficulty, level.Id);
        if (_mainRegions.TryGetValue(key, out var known))
            return known;
        var grid = new MapGrid(level);
        var seen = new HashSet<Point>();
        HashSet<Point> best = [];
        int left = level.Bounds.Left * 5, top = level.Bounds.Top * 5, right = level.Bounds.Right * 5, bottom = level.Bounds.Bottom * 5;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var start = new Point(x, y);
                if (!grid.IsWalkable(start) || !seen.Add(start))
                    continue;
                var part = new HashSet<Point> { start };
                var queue = new Queue<Point>([start]);
                while (queue.Count > 0)
                {
                    var c = queue.Dequeue();
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var n = new Point(c.X + dx, c.Y + dy);
                            if ((dx, dy) == (0, 0) || n.X < left || n.Y < top || n.X >= right || n.Y >= bottom || !grid.IsWalkable(n)
                                || (dx != 0 && dy != 0 && (!grid.IsWalkable(new Point(c.X + dx, c.Y)) || !grid.IsWalkable(new Point(c.X, c.Y + dy)))))
                                continue;
                            if (seen.Add(n))
                            {
                                part.Add(n);
                                queue.Enqueue(n);
                            }
                        }
                    }
                }

                if (part.Count > best.Count)
                    best = part;
            }
        }

        return _mainRegions[key] = best;
    }

    // Seams (by act seed, from and to) that found no way through on foot.
    private readonly HashSet<(uint Seed, AreaId From, AreaId To)> _failedSeams = [];

    // Walks into the next level: along the shortest path to the first of its subtiles that is a little way past the
    // border (searched outwards from the player, so a fenced town is entered through its gate), until the game says
    // the player is there.
    private void CrossSeam(RouteStep step, bool fight)
    {
        var grid = new MapGrid(step.From, step.To);
        // Into the level's main walkable part, not the nearest spot past the border: the Great Marsh's nearest is a
        // pocket walled off from the rest (the game's collision the same as the map's), and every walk on from it found
        // no path; three new games in a row on the same seed. The nearest spot only when no way leads into the main part.
        var main = MainRegion(step.To);
        var path = grid.FindPathTo(Player().Position, p => grid.LevelAt(p) == step.To && DistanceToOtherLevel(grid, step.To, p) >= 6 && main.Contains(p))
                   ?? grid.FindPathTo(Player().Position, p => grid.LevelAt(p) == step.To && DistanceToOtherLevel(grid, step.To, p) >= 6);
        // No way into the level from here at all (the Spider Forest into the Flayer Jungle): stuck, not a stop, so the
        // route goes round by another level.

        if (path is null)
            throw new Stuck($"No way from {Player().Position} into {step.To.Id}.");
        var inside = path[^1];
        var from = Player().Area;
        WalkTo(grid, inside, arriveWithin: 4, fight, until: () => Player().Area == step.To.Id);
        if (Player().Area != step.To.Id && !WaitForArea(step.To.Id, seconds: 3))
        {
            // Into another level on the way (back over a border close by: the Monastery Gate's to the Tamoe
            // Highland): the route starts again from there.
            if (Player().Area != from)
            {
                Log($"Crossed into {Player().Area} instead of {step.To.Id}; finding the way from there.");
                return;
            }

            throw new Stuck($"Walked to {inside} but the game does not say the player is in {step.To.Id}.");
        }
    }

    // How far a point is from the nearest subtile that is not in the level (up to 20), along the four axes.
    private static int DistanceToOtherLevel(MapGrid grid, MapLevel level, Point p)
    {
        for (var d = 1; d <= 20; d++)
        {
            foreach (var (dx, dy) in new[] { (d, 0), (-d, 0), (0, d), (0, -d) })
            {
                if (grid.LevelAt(new Point(p.X + dx, p.Y + dy)) != level)
                    return d;
            }
        }

        return 20;
    }

    /// <summary>
    /// Enters a level warp: the warp as the game has it (a tile unit read from memory, where it really is: the map
    /// places some at their room's centre), the loaded one nearest the map's spot <paramref name="around"/> (of two, the
    /// one away from where the player came in, <paramref name="entry"/>: the Forgotten Tower's ladder and stairs),
    /// walked up to and clicked at its selection box (lvlwarp.txt; see <see cref="ClickTargets"/>).
    /// </summary>
    public void EnterWarp(Point around, AreaId destination, Point? entry = null)
    {
        var start = Player().Area;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            ClearAround();
            var grid = GridHere();
            var warps = reader.ReadWarps().Where(w => Distance(w.Position, around) <= 40).ToList();
            if (warps.Count == 0)
            {
                // Not loaded yet: up to the map's spot, where it is.
                if (grid.FindPathTo(Player().Position, p => Distance(p, around) <= 4, maxLength: 400) is { Count: > 1 } toSpot)
                    WalkTo(grid, toSpot[^1], arriveWithin: 1, fight: true);
                continue;
            }

            var warp = entry is { } e && warps.Count > 1
                ? warps.OrderByDescending(w => Distance(w.Position, e)).First()
                : warps.MinBy(w => Distance(w.Position, around));
            // To 5 to 7 of it, not onto it: a click within 3 of a warp took her nowhere (42 first clicks of 139 in a day,
            // every one from 3 or nearer, then 8 s waited; from 4 to 8 away every one took her in).
            if (Distance(Player().Position, warp.Position) > 7
                && (grid.FindPathTo(Player().Position, p => Distance(p, warp.Position) is >= 5 and <= 7, maxLength: 300)
                    ?? grid.FindPathTo(Player().Position, p => Distance(p, warp.Position) <= 3, maxLength: 300)) is { Count: > 1 } way)
            {
                Step = $"walking to the way into {destination}";
                WalkTo(grid, way[^1], arriveWithin: 1, fight: true, what: $"the way into {destination}");
                if (Player().Area != start)
                {
                    if (Player().Area != destination)
                        LogOther(destination);
                    return;
                }
            }

            // A lever that opens the way (the Kurast Sewers' first level: its stairs down stay shut until it is pulled):
            // pulled first, wherever in sight it is.
            if (reader.ReadObjects().FirstOrDefault(o => o.IsWarpLever && o.IsSelectable) is { } lever)
            {
                Log($"Pulling the lever at {lever.Position} that opens the way to {destination}.");
                if (!UseObject(lever.Class, until: () => !reader.ReadObjects().Any(o => o.Id == lever.Id && o.IsSelectable), only: lever.Id))
                    Log($"The lever at {lever.Position} did not move.");
                Thread.Sleep(1500); // the stairs open
            }

            // A trap door or stairs over the warp (the Ancient Tunnels', the sewers'): opened, then clicked again, which
            // takes her down (the warp tile under it takes no click: measured at the Lost City's trap door).
            // (After a click on the warp that took her nowhere: a door on it clicked instead, the Worldstone Keep's,
            // opened, standing on its entrance.)
            if (reader.ReadObjects().Where(o => (o.OpensWarp || attempt > 0 && o.IsDoor && Distance(o.Position, warp.Position) <= 3)
                        && Distance(o.Position, warp.Position) <= 6)
                    .MinBy(o => Distance(o.Position, warp.Position)) is { } cover)
            {
                if (cover.IsSelectable)
                {
                    Log($"Opening the {cover.Class} at {cover.Position} over the warp to {destination}.");
                    if (!UseObject(cover.Class, until: () => !reader.ReadObjects().Any(o => o.Id == cover.Id && o.IsSelectable), only: cover.Id))
                        Log($"The {cover.Class} at {cover.Position} did not open.");
                    Thread.Sleep(500);
                }

                Log($"Entering {destination} through the {cover.Class} at {cover.Position}.");
                var coverBox = data.Objects.Find(cover.Class)?.Selection;
                if (Clicks.Click($"Object:{(int)cover.Class}", UnitType.Object, cover.Id, cover.Position, coverBox is { IsEmpty: false } cb ? cb.Centre : null, (0, -30)))
                {
                    WaitWhileIn(start, seconds: 8);
                    WaitWhileLoading();
                    if (Player().Area != start)
                    {
                        if (Player().Area != destination)
                            LogOther(destination);
                        return;
                    }
                }

                continue;
            }

            // After a click that took her nowhere, standing on the warp: a few steps off it, below it on the screen, so
            // her own figure does not cover it (the sewers' stairs down, Nightmare, two minutes of clicks 2 away, and
            // nothing under the cursor anywhere).
            if (Distance(Player().Position, warp.Position) < 5
                && GridHere() is var offGrid
                && offGrid.FindPathTo(Player().Position, p => Distance(p, warp.Position) is >= 6 and <= 9
                    && p.X + p.Y > warp.Position.X + warp.Position.Y + 4, maxLength: 40) is { Count: > 1 } off)
            {
                Log($"Standing on the warp to {destination}: stepping {off.Count - 1} off it, to {off[^1]}.");
                WalkTo(offGrid, off[^1], arriveWithin: 1, fight: true);
            }

            Log($"Entering {destination} (the warp at {warp.Position}).");
            if (attempt > 0)
                Log($"Warps about: {string.Join(", ", warps.Select(w => $"{w.Class} {w.Id} at {w.Position}"))}; objects by it: "
                    + string.Join(", ", reader.ReadObjects().Where(o => Distance(o.Position, warp.Position) <= 12)
                        .Select(o => $"{o.Class} at {o.Position}{(o.IsSelectable ? "" : " (not selectable)")}")) + ".");
            var box = data.Warps.Find(warp.Class)?.Selection;
            // A town portal standing on the warp (hers, cast there when she was driven out: the Worldstone Keep's way down
            // was never under the cursor for a minute, the portal drawn over it): the warp aimed at on its far side.
            var aimAt = warp.Position;
            if (reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal && Distance(o.Position, warp.Position) <= 3)
                    .MinBy(o => Distance(o.Position, warp.Position)) is { } portal)
            {
                aimAt = new Point(warp.Position.X + 2 * Math.Sign(warp.Position.X - portal.Position.X),
                    warp.Position.Y + 2 * Math.Sign(warp.Position.Y - portal.Position.Y));
                Log($"A town portal at {portal.Position} stands on the warp to {destination}: aiming at {aimAt}, past it.");
            }

            // (After a click that took her nowhere: the warp found on the screen, see ClickTargets.Click.)
            // After a click that took her nowhere: the hooked click again, aimed elsewhere on the warp (the search on the
            // screen never once found a warp under the cursor in 150 runs, and the sewers' stairs down in Nightmare took
            // two minutes of it each time).
            var aims = new (int X, int Y)[] { (0, -20), (0, 15), (0, -70), (-45, -30), (45, -30), (0, -120) };
            var clicked = true;
            if (attempt == 0)
                clicked = Clicks.Click($"Warp:{warp.Class}", UnitType.Tile, warp.Id, aimAt, aimAt == warp.Position && box is { IsEmpty: false } b ? b.Centre : null, (0, -40));
            else
            {
                foreach (var aim in aims.Skip(1 + (attempt - 1) * 3).Take(3))
                {
                    var before = Player().Position;
                    Log($"The warp to {destination}: the hooked click aimed {aim} from its spot.");
                    Clicks.Interact(UnitType.Tile, warp.Id, aimAt, aim: aim);
                    WaitWhileIn(start, seconds: 3);
                    // (What the click did, for the warps never entered: the Flayer Dungeon's stairs up, the Ancient
                    // Tunnels' trapdoor, the Worldstone Keep's ways down.)
                    if (Player().Area == start)
                        Log($"  No way in: she stood at {before} ({Distance(before, warp.Position):F0} from the warp), now at {Player().Position} "
                            + $"({Distance(Player().Position, warp.Position):F0}), mode {Player().Mode}; the warp {(reader.ReadWarps().Any(w => w.Id == warp.Id) ? "still read" : "no longer read")}.");
                    if (Player().Area != start)
                        break;
                }
            }

            if (clicked)
            {
                WaitWhileIn(start, seconds: 8, stillFor: 1.2);
                WaitWhileLoading();
                if (Player().Area != start)
                {
                    if (Player().Area != destination)
                        LogOther(destination);
                    return;
                }
            }
            else
            {
                Log($"The warp to {destination} at {warp.Position} was never under the cursor.");
            }
        }

        Failure($"Could not find the entrance to {destination} near {around}.");
        throw new Stuck($"Could not find the entrance to {destination} near {around}.");
    }

    private bool LogOther(AreaId destination)
    {
        Log($"That warp led to {Player().Area}, not {destination}.");
        return true;
    }

    // While searching the screen for a warp (seconds of cursor moves): a potion when needed (and out of the game when it
    // is too much), and the monsters close by fought.
    private void ClearAround()
    {
        if (_retreating)
            return;
        var me = Player();
        DrinkIfNeeded(me);
        if (Enemies(me.Position, 8).Any())
            FightNearby(10);
    }

    // After a warp's click: until the player is out of the level, a loading screen (however long) not counting as
    // the click having failed (it was taken for one after 8 seconds, and the warp clicked again mid-load).
    // Until she leaves the area (or the time is up). With stillFor: also over once she has stood still, in the same spot,
    // that long with no loading screen: a click that took her nowhere (8 s waited for nothing, each time).
    private void WaitWhileIn(AreaId start, int seconds, double? stillFor = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        var (spot, since) = (reader.ReadMainPlayer()?.Position ?? default, DateTime.UtcNow);
        while (DateTime.UtcNow < deadline && reader.ReadMainPlayer() is var me && (me?.Area ?? start) == start)
        {
            if (reader.ReadMenus().LoadingScreen)
            {
                deadline = new DateTime(Math.Max(deadline.Ticks, DateTime.UtcNow.AddSeconds(3).Ticks), DateTimeKind.Utc);
                since = DateTime.UtcNow;
            }
            else if (me is not null && Distance(me.Position, spot) > 1)
                (spot, since) = (me.Position, DateTime.UtcNow);
            else if (stillFor is { } still && DateTime.UtcNow - since > TimeSpan.FromSeconds(still))
                return;
            Thread.Sleep(100);
        }
    }

    public bool WaitForArea(AreaId area, int seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(150);
            if (reader.ReadMenus().LoadingScreen)
            {
                deadline = new DateTime(Math.Max(deadline.Ticks, DateTime.UtcNow.AddSeconds(3).Ticks), DateTimeKind.Utc);
                continue;
            }

            if (reader.ReadMainPlayer() is { } p && p.Area == area)
            {
                Thread.Sleep(300); // the level's units load
                return true;
            }
        }

        return false;
    }

    // ---- Moving ----

    // What she walks to, for the panel: given by the caller, else what stands at the spot.
    private string _walkingToName = "";

    // The walk in words: "walking to Akara", but "walking on through KurastDocks" when no place has a name there.
    private string WalkingWords => _walkingToName.StartsWith("on through ") ? $"walking {_walkingToName}" : $"walking to {_walkingToName}";

    /// <summary>What is at a spot, by name: an NPC, an object, an item on the ground, a monster; else the spot itself.</summary>
    public string Describe(Point at)
    {
        try
        {
            if (reader.ReadMonsters().Where(m => Distance(m.Position, at) <= 4).MinBy(m => Distance(m.Position, at)) is { } who)
                return who.IsFriendlyNpc ? who.Class.ToString()
                    : who.IsMercenary ? "her mercenary"
                    : $"{(who.Type == MonsterType.Normal ? "" : who.Type + " ")}{who.Class}";
            if (reader.ReadObjects().Where(o => Distance(o.Position, at) <= 4).MinBy(o => Distance(o.Position, at)) is { } thing)
                return $"the {thing.Class}";
            if (reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Ground && Distance(i.Position, at) <= 3)
                    .MinBy(i => Distance(i.Position, at)) is { } item)
                return item.Class == ItemId.Gold ? "gold on the ground" : $"a {item.Quality} {item.Class} on the ground";
            // The map: a way to another level, an NPC's or object's place, near the spot or else the nearest named one.
            var me = reader.ReadMainPlayer();
            if (me is not null && Act.Levels.FirstOrDefault(l => l.Id == me.Area) is { } level)
            {
                var named = level.Exits.Select(e => (Name: $"the way to {e.Destination}", e.Position))
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Npc && Enum.IsDefined((MonsterId)p.ClassId))
                        .Select(p => (Name: ((MonsterId)p.ClassId).ToString(), p.Position)))
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Object && Enum.IsDefined((ObjectId)p.ClassId))
                        .Select(p => (Name: $"the {(ObjectId)p.ClassId}", p.Position)))
                    .MinBy(n => Distance(n.Position, at));
                if (named.Name is { } name)
                    return Distance(named.Position, at) <= 8 ? name
                        : Distance(named.Position, at) <= 30 ? $"a spot near {name}"
                        : $"on through {me.Area}";
            }

            if (me is not null)
                return $"on through {me.Area}";
        }
        catch (Exception e) when (e is not BotStopped)
        {
        }

        return "a spot ahead";
    }

    /// <summary>Walks along a path to <paramref name="target"/>, a few subtiles at a time, fighting on the way when asked.</summary>
    public void WalkTo(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null)
    {
        // (The overlay draws the way while she is on it: teleporting, she never walked a path, and the gold markers
        // were never set; the violet hops went out 3 s after the last, at each fight or pick-up on the way.)
        var outer = WalkingTo;
        var outerName = _walkingToName;
        WalkingTo = target;
        _walkingToName = what ?? Describe(target);
        try
        {
            WalkToCore(grid, target, arriveWithin, fight, until);
        }
        finally
        {
            WalkingTo = outer;
            _walkingToName = outerName;
        }
    }

    /// <summary>Where <see cref="WalkTo"/> is taking her now; null when she is not on her way anywhere.</summary>
    public Point? WalkingTo { get; private set; }

    private void WalkToCore(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until)
    {
        Step = WalkingWords;
        ClearCursor();
        ClosePanels();
        var failures = 0;
        var near = 0;
        var fightThrough = 0;
        // Fights from here at a pack where the next hop lands that thinned it out not at all (monsters out of reach of
        // her bolts): three, then the hop is taken all the same.
        var packsAhead = 0;
        var lastPack = (Landing: default(Point), Count: int.MaxValue);
        // The spots she teleported over a wall the map does not show from: landing on the wrong side of it, the path led
        // round and back to the same spot (the Flayer Jungle: 90 minutes of it).
        var overWalls = new List<Point>();
        IReadOnlyList<Point>? lastPath = null;
        var lastPathAt = DateTime.MinValue;
        var hops = 0;
        var teleportMs = 0.0;
        DateTime? hopsSince = null;
        try
        {
            while (Distance(Player().Position, target) > arriveWithin && until?.Invoke() != true)
            {
                if (_passed is { Count: < 20000 })
                    _passed.Add(Player().Position);
                Step = $"{WalkingWords} (looking round)";
                // A click near an NPC can open their dialog, which then takes the clicks: close it.
                if (reader.ReadMenus().IsAnyPanelOpen)
                    ClosePanels();

                // MoveTo counts 3 subtiles as there: closer than that, a few tries are enough (else this loops for ever).
                if (Distance(Player().Position, target) <= 3 && ++near > 3)
                    return;

                // (With the mana to teleport, nothing on the way is fought: she hops past it; only a pack where a hop
                // lands is, below.)
                if (fight && !TeleportTravel(Player()))
                {
                    // Travelling: only monsters worth their experience, unless a crowd hems the character in or the way is
                    // blocked (then everything close).
                    var me = Player();
                    // (Or being hurt: what is run past still shoots from behind, the skeleton mages of the Jail.)
                    // (Or hit on the way, by whatever it was: one passed over as too low to be worth it hits back all the same.)
                    var hemmed = failures > 0 || Enemies(me.Position, 5).Count() >= 4 || me.LifePercent < 75 || _hitWhileWalking;
                    if (_hitWhileWalking)
                        Log($"Hit while walking (life {me.LifePercent}%): fighting back.");
                    _hitWhileWalking = false;
                    using (new Timed("looking for a fight on the way"))
                    {
                        // Monsters coming at her from where she is going: fought first and at once, whatever their
                        // level, and from further (25), before they reach her (walked or teleported past, they met her
                        // head on: a pack of World Killers in the River of Flame).
                        var oncoming = Oncoming(me.Position, target, lastPath).Where(m => !IsImmune(me, m) && !GivenUp(m.Id) && !Hopeless(me, m)).Select(m => m.Id).ToHashSet();
                        if (oncoming.Count > 0)
                        {
                            Log($"{oncoming.Count} coming at her along the way ahead: fighting them first.");
                            FightNearby(OncomingRange, m => oncoming.Contains(m.Id));
                            me = Player();
                        }

                        if (!_travelling || hemmed)
                            FightNearby(_travelling && me.LifePercent >= 75 ? 8 : FightRange);
                        else if (!TeleportTravel(me))
                            FightNearby(FightRange, m => GivesExperience(me, m));
                    }
                    Step = $"{WalkingWords} (picking up)";
                    using (new Timed("picking up on the way"))
                        PickUpNearby();
                    // (Travelling by teleport: no detours to chests and shrines, no belt refills between the hops;
                    // levelling still takes them.)
                    if (_travelling && TeleportTravel(Player()))
                    {
                        Step = $"{WalkingWords} (shrines)";
                        using (new Timed("shrines on the way"))
                            UseNearbyObjects(shrinesOnly: true);
                    }
                    else
                    {
                        Step = $"{WalkingWords} (chests and shrines)";
                        using (new Timed("chests and shrines on the way"))
                            UseNearbyObjects();
                        Step = $"{WalkingWords} (refilling the belt)";
                        using (new Timed("refilling the belt on the way"))
                            RefillBeltWhenQuiet();
                    }
                }

                // A click can take a portal or stairs on the way (a town portal left standing): the walk is over.
                if (grid.LevelAt(Player().Position) is null)
                    return;
                Step = $"{WalkingWords} (finding the path)";

                // Doors in sight count as passable (the map holds a closed door as solid; it is opened on the way).
                foreach (var door in reader.ReadObjects().Where(o => o.IsDoor))
                {
                    // A door that would not open (the game never takes a click on it: one in Andariel's level) is a wall.
                    if (_stuckDoors.Contains((Player().Area, door.Position)) && door.Mode != 2)
                        grid.Block(door.Position, radius: 2);
                    else
                        grid.Open(door.Position, radius: 2);
                }

                // Not fighting (a retreat): keep away from the monsters where the map leaves room.
                var dangers = fight ? [] : Enemies(Player().Position, 40).Select(m => m.Position).ToList();
                IReadOnlyList<Point>? found = null;
                // The last path while she is still on it (within 2 of one of its next 15 points), for 1.5 s: each step
                // searched it again (0.1 to 0.2 s, standing).
                var at = Player().Position;
                if (dangers.Count == 0 && lastPath is not null && DateTime.UtcNow - lastPathAt < TimeSpan.FromSeconds(1.5)
                    && lastPath.Take(15).Select((p, i) => (p, i)).Where(t => Distance(t.p, at) <= 2).Select(t => t.i).DefaultIfEmpty(-1).Max() is var on and >= 0)
                    found = lastPath.Skip(on).ToList();
                if (found is null)
                {
                    using (new Timed($"finding the path to {target}"))
                        found = dangers.Count > 0 ? grid.FindPath(at, target, p => Danger(p, dangers)) : grid.FindPath(at, target);
                    (lastPath, lastPathAt) = (found, DateTime.UtcNow);
                }
                (_walkTarget, _walkPath) = (target, found);
                var path = found ?? throw new Stuck($"No path from {Player().Position} to {target}.");
                (Route, RouteAt) = (path, DateTime.UtcNow);
                // An unwalkable target (in a wall, past the stairs) gets a path to the nearest walkable subtile: when that
                // ends where the character stands, it is as close as it gets (else this loops for ever, never "stuck").
                if (Distance(path[^1], Player().Position) <= 3)
                    return;
                // Monsters standing on the way ahead: round them when there is a way not much longer; with none (a corridor
                // or doorway full of them), fighting at once instead of walking into them until the moves fail (seconds).
                (int Count, IReadOnlyList<Point>? Around)? walled;
                using (new Timed("monsters on the way"))
                    walled = fight && !TeleportTravel(Player()) && fightThrough < 3 && Enemies(Player().Position, 30).Any() ? MonstersOnWay(grid, path, target) : null;
                if (walled is { } blocked)
                {
                    if (blocked.Around is { } around)
                    {
                        path = around;
                    }
                    else
                    {
                        fightThrough++;
                        Log($"The way to {target} is walled off by {blocked.Count} monsters: fighting through.");
                        FightNearby(12);
                        continue;
                    }
                }

                // Travelling with Teleport and the mana for it: hops along the path past the packs (walking, every pack on the
                // way was fought, and those of the Outer Steppes and the Plains of Despair sent her to town every try).
                Step = $"{WalkingWords} (teleporting)";
                // A pack where the next hop lands: fought from here, not teleported into (in Nightmare's Tower Cellar
                // she landed among the Countess's Dark Stalkers, and died from 89% in 3 s).
                // Where the hop really lands: the teleport path's next landing (over walls and water), not the walking
                // path's, which can lie elsewhere; she hopped into twenty Flayers the walking path did not pass. And on
                // every hop, not the first three of a trip only: after three packs fought, the 31-hop trip through
                // the Flayer Jungle checked none, and she landed in a pack (51% to 26% in two seconds).
                if (fight && TeleportTravel(Player()) && path.Count > 8
                    && (NextTeleport(grid, target) is { } next ? [next] : path.Skip(6).Take(TeleportHop).ToList()) is var reach
                    && Enemies(Player().Position, TeleportHop + 12).Where(m => !IsImmune(Player(), m) && !GivenUp(m.Id))
                        .Count(m => reach.Any(p => Distance(p, m.Position) <= 8)) is var waiting && waiting >= 4
                    && (packsAhead < 3 || reach[^1] != lastPack.Landing))
                {
                    // (The same landing, no fewer there after a fight: one that does nothing; three, and on.)
                    packsAhead = reach[^1] == lastPack.Landing && waiting >= lastPack.Count ? packsAhead + 1 : 0;
                    lastPack = (reach[^1], waiting);
                    // A Meteor into them first, at the pack's middle where the hop lands (they burn before she is there).
                    var hopEnd = reach[^1];
                    var there = Enemies(hopEnd, 8).Where(m => !IsImmune(Player(), m)).ToList();
                    var middle = there.Count > 0
                        ? new Point((int)Math.Round(there.Average(m => m.Position.X)), (int)Math.Round(there.Average(m => m.Position.Y)))
                        : hopEnd;
                    var meteor = Distance(middle, Player().Position) <= 25 && Combat.MeteorAt(this, Player(), middle);
                    Log($"{waiting} monsters where the next teleport lands: {(meteor ? $"a Meteor at {middle}, then " : "")}fighting them from here first.");
                    FightNearby(TeleportHop + 12);
                    continue;
                }

                // Along the teleport path first (over walls, water and the void: the hops a cast reaches); a hop that
                // fails leaves that landing out, and the hop along the walking path is tried.
                if (TeleportTravel(Player()) && path.Count > 8 && NextTeleport(grid, target) is { } landing)
                {
                    if (TimedTeleport(landing, ref teleportMs, raw: true))
                    {
                        failures = 0;
                        hops++;
                        hopsSince ??= DateTime.UtcNow;
                        continue;
                    }

                    _badLandings.Add((Player().Area, landing));
                    _teleportPath = null;
                    Log($"The teleport to {landing} did not move her: that landing is left out of the teleport path.");
                }

                if (TeleportTravel(Player()) && path.Count > 12
                    && path.Take(Math.Min(TeleportHop, path.Count)).Skip(6).Where(grid.IsWalkable).LastOrDefault() is { } hop && hop != default
                    && (TimedTeleport(hop, ref teleportMs) || (path.Take(Math.Min(TeleportHop / 2 + 3, path.Count)).Skip(5).Where(grid.IsWalkable).LastOrDefault() is { } nearer
                    && nearer != default && TimedTeleport(nearer, ref teleportMs))))
                {
                    failures = 0;
                    hops++;
                    hopsSince ??= DateTime.UtcNow;
                    continue;
                }

                var step = path[Math.Min(StepLength, path.Count - 1)];
                using (new Timed("a door on the way"))
                    OpenDoorInWay(path);
                Step = $"{WalkingWords} (moving to {step}, {path.Count} steps left, at {Player().Position})";
                if (FollowPath(path, StepLength, fight && (!_travelling || !TeleportTravel(Player())) ? MonsterToFight : null))
                {
                    failures = 0;
                }
                else if (++failures >= 10)
                {
                    Screenshot("stuck");
                    throw new Stuck($"Stuck at {Player().Position} on the way to {target}.");
                }
                else if (failures % 3 == 0 && !_openingDoor
                         && reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable && Distance(Player().Position, o.Position) <= 6)
                             .MinBy(o => Distance(Player().Position, o.Position)) is { } door)
                {
                    // A closed door is what is in the way.
                    Log($"Blocked by a {door.Class}: opening it.");
                    _openingDoor = true;
                    try
                    {
                        UseObject(door.Class, until: () => !reader.ReadObjects().Any(o => o.Id == door.Id && o.IsSelectable), only: door.Id);
                    }
                    finally
                    {
                        _openingDoor = false;
                    }
                }
                else if (failures % 3 == 0 && CanCast(Player(), SkillId.Teleport)
                         && path.Skip(6).Take(20).Where(grid.IsWalkable).LastOrDefault() is { } beyond && beyond != default
                         && TeleportTo(beyond))
                {
                    // A wall the map does not show (the Durance of Hate's first level: a row the map has open, which she
                    // walked into for five minutes): teleported over it, along the path.
                    failures = 0;
                    var from = Player().Position;
                    var before = overWalls.Count(p => Distance(p, from) <= 6);
                    overWalls.Add(from);
                    Log($"Blocked: teleported over it to {beyond}.");
                    if (before >= 2)
                    {
                        Screenshot("stuck");
                        throw new Stuck($"Blocked at {from} on the way to {target} for the third time, though she teleported over it each time.");
                    }
                    if (before == 1)
                    {
                        // Back at the same wall: the map's way through it is no way; another is looked for.
                        grid.Block(path[Math.Min(4, path.Count - 1)], radius: 2);
                        lastPath = null;
                        Log($"Back at the same hidden wall: blocking it on the map, looking for another way to {target}.");
                    }
                }
                else if (failures % 3 == 0)
                {
                    // Something the map does not show is in the way (a unit, a barrel): step back a little in a free
                    // direction, and go round the spot.
                    var here = Player().Position;
                    var ahead = path[Math.Min(3, path.Count - 1)];
                    // Her own mercenary in the way (in a doorway: he does not step aside): back the way she came, so he
                    // follows her out of it into the open, where she goes round him. Anything else: blocked on the map.
                    var mercenaryInWay = reader.ReadMonsters().Any(m => m.IsMercenary && Distance(m.Position, here) <= 4
                        && Distance(m.Position, ahead) < Distance(here, ahead));
                    if (!mercenaryInWay)
                        grid.Block(ahead, radius: 1);
                    var (ax, ay) = (ahead.X - here.X, ahead.Y - here.Y);
                    var length = Math.Max(1, Math.Sqrt(ax * ax + ay * ay));
                    var straightBack = new Point(here.X - (int)Math.Round(ax / length * 8), here.Y - (int)Math.Round(ay / length * 8));
                    var back = (mercenaryInWay && grid.IsWalkable(straightBack) ? [straightBack] : Array.Empty<Point>())
                        .Concat(new[] { (6, 0), (-6, 0), (0, 6), (0, -6), (5, 5), (-5, -5), (5, -5), (-5, 5) }
                            .Select(d => new Point(here.X + d.Item1, here.Y + d.Item2))
                            .Where(grid.IsWalkable)
                            .OrderBy(p => mercenaryInWay ? -Distance(p, ahead) : Random.Shared.Next()))
                        .FirstOrDefault();
                    if (back != default)
                    {
                        MoveTo(back);
                        if (mercenaryInWay)
                        {
                            Log("Her mercenary is in the way: backing off for him to follow.");
                            Thread.Sleep(800);
                        }
                    }
                    Log($"Blocked at {here}: going round.");
                }
            }
        }
        finally
        {
            if (hops > 0 && hopsSince is { } since)
            {
                Log($"Teleported {hops} times on the way to {target}: a cast {teleportMs / hops / 1000:F2} s, "
                    + $"between hops {(hops > 1 ? _hopGapMs / (hops - 1) / 1000 : 0):F2} s, {_failedHops} casts that did not move her ({_failedHopMs / 1000:F1} s).");
                _hopGapMs = _failedHopMs = 0;
                _failedHops = 0;
                _lastHopEnd = null;
            }
        }
    }

    // How much a subtile near monsters costs on a retreat: up to 60 for one next to a monster, nothing from 15 away.
    // The monsters on the next 25 steps of the path (within 2 of it), and a way round them (each subtile within 2 of one
    // made very dear) when one exists that is at most 40 steps longer and keeps off them; null when none is on the way.
    private (int Count, IReadOnlyList<Point>? Around)? MonstersOnWay(MapGrid grid, IReadOnlyList<Point> path, Point target)
    {
        var me = Player().Position;
        var monsters = Enemies(me, 30).Select(m => m.Position).ToList();
        if (monsters.Count == 0)
            return null;
        static bool On(Point p, List<Point> at) => at.Any(m => Distance(p, m) < 2);
        var ahead = path.Take(25).ToList();
        var blocking = monsters.Where(m => ahead.Any(p => Distance(p, m) < 2)).ToList();
        if (blocking.Count == 0)
            return null;
        var around = grid.FindPath(me, target, p => On(p, monsters) ? 1000f : 0f);
        var clear = around is not null && around.Count <= path.Count + 40 && !around.Take(25).Any(p => On(p, monsters));
        return (blocking.Count, clear ? around : null);
    }

    // monumod.txt: lightning (Lightning Enchanted) and scarab (the beetles' charged bolts when hit).
    private const int LightningEnchantedMod = 17, ScarabMod = 20;

    /// <summary>True when hitting the monster lets loose lightning: Lightning Enchanted, or a scarab beetle.</summary>
    public static bool ShocksWhenHit(Monster monster) =>
        monster.Mods.Contains(LightningEnchantedMod) || monster.Mods.Contains(ScarabMod)
        || monster.Class is MonsterId.DungSoldier or MonsterId.SandWarrior or MonsterId.Scarab or MonsterId.SteelWeevil
            or MonsterId.AlbinoRoach or MonsterId.Scarab2 or MonsterId.SteelWeevil2 or MonsterId.SteelWeevil3;

    private static float Danger(Point p, List<Point> monsters)
    {
        var cost = 0f;
        foreach (var m in monsters)
        {
            var d = (float)Distance(p, m);
            if (d < 15)
                cost += (15 - d) * 4;
        }

        return cost;
    }

    /// <summary>
    /// Puts an item held on the cursor back in the inventory (the first free place it fits), or drops it when none:
    /// with an item held, every click to walk tries to put it down instead.
    /// </summary>
    /// <summary>Leaves the item where it is: never picked up in this game (one dropped for want of room).</summary>
    public void IgnoreItem(UnitId id) => _unreachableItems.Add(id);

    public void ClearCursor()
    {
        if (reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is not { } held)
            return;
        Log($"Holding {held.Class}: putting it back.");
        InventoryPanel.Open(this);
        if (InventoryPanel.FreePlace(reader.ReadInventory().Items, held.Info?.InventoryWidth ?? 1, held.Info?.InventoryHeight ?? 1) is { } place)
        {
            Ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, held.Info?.InventoryWidth ?? 1, held.Info?.InventoryHeight ?? 1));
            Thread.Sleep(300);
        }

        // No room for a quest item: swapped in for one droppable item (a place it covers that only item), which then
        // goes to the ground in its stead (a transmuted Horadric Staff was dropped in town).
        if (reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Cursor) && (held.IsQuestItem || ItemRules.IsTreasure(held))
            && SwapPlace(held) is { } swap)
        {
            Ui.ClickRightPanel(InventoryPanel.CentreOfCells(swap.Cell, held.Info?.InventoryWidth ?? 1, held.Info?.InventoryHeight ?? 1));
            Thread.Sleep(400);
            Log($"No room for {held.Class}: swapped it in for {swap.Out.Class}.");
            if (reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } now)
            {
                held = now;
                _unreachableItems.Add(now.Id);
            }
        }

        InventoryPanel.Close(this);
        if (reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Cursor))
        {
            // No room: drop it at the player's feet.
            Aim(Player().Position, Player().Position, aimHeight: 0);
            input.LeftClick();
            Thread.Sleep(300);
            Log($"No room for {held.Class}: dropped it.");
        }
    }

    // Where the held item can go in for exactly one droppable item (the game swaps them): the cell, and that item.
    private ((int X, int Y) Cell, Item Out)? SwapPlace(Item held)
    {
        int width = held.Info?.InventoryWidth ?? 1, height = held.Info?.InventoryHeight ?? 1;
        var inventory = reader.ReadInventory();
        var player = Player();
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var carried = inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        bool Droppable(Item i) => !ItemRules.IsKept(i) && !(ItemRules.IsSupply(i) && !i.IsPotion) && !Items.IsGoodCharm(i, player);
        bool Covers(Item i, int x, int y) =>
            i.Position.X < x + width && x < i.Position.X + (i.Info?.InventoryWidth ?? 1)
            && i.Position.Y < y + height && y < i.Position.Y + (i.Info?.InventoryHeight ?? 1);
        ((int X, int Y) Cell, Item Out)? best = null;
        for (var x = 0; x + width <= 10; x++)
        {
            for (var y = 0; y + height <= 4; y++)
            {
                var under = carried.Where(i => Covers(i, x, y)).ToList();
                if (under is [var only] && Droppable(only)
                    && (best is null || (Items.IsToSell(only, player, equipped) && !Items.IsToSell(best.Value.Out, player, equipped))))
                    best = ((x, y), only);
            }
        }

        return best;
    }

    /// <summary>
    /// Drops carried items at the player's feet until an item of <paramref name="width"/> by <paramref name="height"/>
    /// fits: those to sell first, then other unkept items, then spare potions (never tomes, scrolls, quest items or
    /// good charms). A quest item is never left lying for want of room (a full inventory left the Staff of Kings):
    /// with <paramref name="dropKept"/> kept items (runes, gems, keys) go too, dearly; without it (the free block kept
    /// for a big find) never (Tir, Ral, the Leaf staff itself and five Tal runes were dropped for that block).
    /// </summary>
    public void MakeRoomFor(int width, int height, bool dropKept = false, bool keepPotions = false)
    {
        for (var dropped = 0; dropped < 8; dropped++)
        {
            var inventory = reader.ReadInventory();
            if (TownChores.Fits(inventory.Items, width, height))
                return;
            var player = Player();
            var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
            var carried = inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            // What giving an item up costs: one to sell least, then other unkept items, then potions, a rejuvenation
            // (none is sold: made in the cube) most; tomes, scrolls, quest items and good charms never go.
            // (Gems, keys, loose scrolls and good charms too, dearly, before a quest item is left lying: Khalim's Flail,
            // 2x3, found no place free of them, and the game was left with it on the ground. Tomes, the cube and quest
            // items never.)
            double? Cost(Item i) =>
                i.IsQuestItem || ItemRules.IsTreasure(i) || i.Class is ItemId.TomeOfIdentify or ItemId.TomeOfTownPortal or ItemId.HoradricCube ? null
                : i.IsRuneword || (!dropKept && ItemRules.IsKept(i)) ? null
                : i.Class is ItemId.ScrollOfIdentify or ItemId.ScrollOfTownPortal ? 2
                : i.IsChippedGem || i.IsStandardGem || i.Class == ItemId.Key ? 15
                : Items.IsGoodCharm(i, player) ? 25
                : ItemRules.IsKept(i) ? 30
                : Items.IsToSell(i, player, equipped) ? 1
                : keepPotions && i.IsPotion ? null
                : i.IsRejuvenationPotion ? 20
                : i.IsPotion ? 3 : 2;
            bool Covers(Item i, int x, int y) =>
                i.Position.X < x + width && x < i.Position.X + (i.Info?.InventoryWidth ?? 1)
                && i.Position.Y < y + height && y < i.Position.Y + (i.Info?.InventoryHeight ?? 1);
            // The place whose items cost least to give up (dropping single cells here and there never made a 2x2 hole:
            // eight potions went, three rejuvenations among them, and the tome still did not fit): its items go, the
            // cheapest first, until the place is free.
            List<Item>? cheapest = null;
            var cheapestCost = double.MaxValue;
            for (var x = 0; x + width <= 10; x++)
            {
                for (var y = 0; y + height <= 4; y++)
                {
                    var under = carried.Where(i => Covers(i, x, y)).ToList();
                    var costs = under.Select(Cost).ToList();
                    if (costs.Any(c => c is null) || costs.Sum(c => c!.Value) is var total && total >= cheapestCost)
                        continue;
                    cheapest = under;
                    cheapestCost = total;
                }
            }

            var drop = cheapest?.OrderBy(i => Cost(i)).FirstOrDefault();
            if (drop is null)
                return;
            InventoryPanel.Open(this);
            Ui.ClickRightPanel(InventoryPanel.CentreOf(drop));
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < deadline && !reader.ReadInventory().Items.Any(i => i.Id == drop.Id && i.Location == ItemLocation.Cursor))
                Thread.Sleep(100);
            InventoryPanel.Close(this);
            Aim(Player().Position, Player().Position, aimHeight: 0);
            input.LeftClick();
            Thread.Sleep(400);
            _unreachableItems.Add(drop.Id);
            Log($"Dropped {drop.Class} to make room for a {width}x{height} item.");
        }
    }

    /// <summary>Closes the open panels (inventory, stash, shop...) with Escape: a panel covers half the screen, where clicks to walk would land on it.</summary>
    public void ClosePanels()
    {
        for (var i = 0; i < 3 && reader.ReadMenus().IsAnyPanelOpen; i++)
        {
            input.PressKey(Native.VkEscape);
            Thread.Sleep(250);
        }
    }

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

    /// <summary>Subtiles in a tile: how far ahead on the path each move aims.</summary>
    public const int TileSubtiles = 5;

    /// <summary>
    /// Walks along <paramref name="path"/> (from the player) to its point <paramref name="upTo"/> steps on: every move
    /// aims one tile ahead of where the player is on the path, so the character keeps to the path (round corners and
    /// walls as the search found it) instead of the game's own way to a farther point. True when it got there, or at
    /// least nearer, within 2.5 seconds.
    /// </summary>
    public bool FollowPath(IReadOnlyList<Point> path, int upTo, Func<bool>? interrupt = null)
    {
        (Route, RouteAt) = (path, DateTime.UtcNow);
        var last = Math.Min(upTo, path.Count - 1);
        var goal = path[last];
        var start = Player().Position;
        var lifeAtStart = Player().GetStat(StatId.Life) ?? 0;
        var stepStart = DateTime.UtcNow;
        var deadline = DateTime.UtcNow.AddSeconds(2.5);
        var at = 0;
        // A step's goal short of the path's end counts reached 4 off, so the next step's move comes while she still walks
        // (reached at 2, she stopped there each step: half a second idle each).
        var reachedWithin = last < path.Count - 1 ? 4 : 2;
        while (DateTime.UtcNow < deadline)
        {
            var player = Player();
            if (Distance(player.Position, goal) <= reachedWithin)
            {
                // Short of the path's end: one more move a step further on along it (in a straight line from her), so she
                // runs on while the walk looks round between steps (the last move aimed at this goal, 4 off: she
                // stopped there whenever the look took longer, half a second standing a step).
                if (last < path.Count - 1 && path[Math.Min(last + StepLength, path.Count - 1)] is var on
                    && GridHere().IsLineClear(player.Position, on))
                {
                    Aim(player.Position, on, aimHeight: 0);
                    Press(Keys.ForceMove);
                }

                return true;
            }

            // Hit on the way (life down, an enemy close): noted, and the walk fights back after this step. (The step goes
            // on: ending it at once, as progress, looped for ever without a move when nothing could be fought, a pack
            // behind a wall in Tal Rasha's tomb.)
            if ((player.GetStat(StatId.Life) ?? 0) < lifeAtStart && Enemies(player.Position, 12).Any())
                _hitWhileWalking = true;
            // A monster to fight in range: the step ends there (counted as progress once she has moved a little), not
            // walked to its end first (a second or two before the first cast).
            Where = "walking: looking for a fight";
            if (interrupt is not null && Distance(player.Position, start) >= 2 && interrupt())
                return true;

            Where = "walking: potions";
            DrinkIfNeeded(player);
            Where = "walking: the next move";
            // Where the player is on the path (never back; a few steps on at a time, so a later stretch close through a
            // wall at a bend does not count), and the point a tile on from there.
            for (var i = at + 1; i <= Math.Min(last, at + 8); i++)
            {
                if (Distance(path[i], player.Position) <= Distance(path[at], player.Position))
                    at = i;
            }

            NoteFirstMove(player.Area, "walking");

            // Not a subtile moved after 0.4 s of pressing: the step ends (she stood 2.5 s pressing move, a dialog or a
            // panel in the way of the keys), and the walk looks again.
            if (DateTime.UtcNow - stepStart > TimeSpan.FromMilliseconds(400) && player.Position == start)
            {
                var panel = reader.ReadMenus().IsAnyPanelOpen;
                // (Why she stood: logged to find the cause of these stalls.)
                Log($"Walk stalled at {player.Position} (mode {player.Mode}) aiming at {path[Math.Min(at + TileSubtiles, last)]}: "
                    + $"walkable {GridHere().IsWalkable(path[Math.Min(at + TileSubtiles, last)])}, panel {panel}, "
                    + $"monsters within 3: {Enemies(player.Position, 3).Count()}, objects within 3: "
                    + $"{string.Join("/", reader.ReadObjects().Where(o => Distance(o.Position, player.Position) <= 3).Select(o => o.Class))}, "
                    + $"the game's flags on the way: {StallFlags(player.Position, path[Math.Min(at + TileSubtiles, last)])}.");
                if (panel)
                    ClosePanels();
                else
                    // A panel the flags do not show (the mercenary's: open over the left half in Harrogath, the walk
                    // stalled under it three times and the game was left): Space closes every panel, and does nothing
                    // with none open.
                    input.PressKey(0x20);
                return false;
            }

            Aim(player.Position, path[Math.Min(at + TileSubtiles, last)], aimHeight: 0);
            Press(Keys.ForceMove);
            Thread.Sleep(120);
        }

        return Distance(Player().Position, goal) < Distance(start, goal) - 2;
    }

    /// <summary>
    /// Teleports to the point (a Sorceress with Teleport on a skill key and the mana for it): Teleport selected as the
    /// right skill, the cursor on the point, a right click. True once she has moved; false when she cannot cast it or
    /// did not move.
    /// </summary>
    public bool TeleportTo(Point point, bool quick = false, bool raw = false)
    {
        var player = Player();
        // No skill works in a town: in Kurast Docks two casts that could not move her cost 10 s.
        if (player.Area.IsTown())
            return false;
        if (!CanCast(player, SkillId.Teleport))
        {
            Log($"No Teleport: not the mana for it ({player.GetStat(StatId.Mana)}).");
            return false;
        }

        if (Keys.Skills.FirstOrDefault(b => b.Skill == SkillId.Teleport) is not { Skill: SkillId.Teleport } binding
            || KeyOf(binding.Keys) is not { } key)
        {
            Log("No Teleport: it has no key.");
            return false;
        }

        if (player.RightSkill != SkillId.Teleport)
        {
            input.PressKey(key);
            var switched = DateTime.UtcNow.AddMilliseconds(500);
            while (DateTime.UtcNow < switched && Player().RightSkill != SkillId.Teleport)
            {
                Thread.Sleep(15);
                // The key again once in a while: one lost to a stun or a frame changed nothing.
                if ((switched - DateTime.UtcNow).TotalMilliseconds is > 300 and < 330 && Player().RightSkill != SkillId.Teleport)
                    input.PressKey(key);
            }
            if (Player().RightSkill != SkillId.Teleport)
            {
                Log($"No Teleport: its key did not make it the right skill (it is {Player().RightSkill}).");
                SkillKeyFailed(SkillId.Teleport);
                return false;
            }
        }

        var start = player.Position;
        // (Raw: the cursor where the point is, on screen or not: what the game makes of one off screen, measured.)
        if (raw)
            input.AimAt(window.ToScreen(start, point));
        else
            Aim(start, point, aimHeight: 0);
        _lastCastStart = DateTime.UtcNow;
        // (For a cast that does not move her: what was hovered when it went, and her modes while it was waited for: the
        // High Council's lightning took her from 76% to 20% beside them after one such cast, and why it failed is open.)
        var hovered = reader.ReadHover();
        var modes = new List<string>();
        input.RightClick();
        // Up to 1.5 s: slowed (Duriel's Holy Freeze, a cold blow) the cast takes longer than the 0.7 s first waited, and
        // a walk then started over it.
        // (Travelling, 0.8 s: a cast that has not moved her by then failed; else 1.5, for one slowed by Holy Freeze.)
        var deadline = DateTime.UtcNow.AddMilliseconds(quick ? 800 : 1500);
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(60);
            var now = Player();
            if (Distance(now.Position, start) > 4)
                return true;
            if (modes.Count == 0 || modes[^1] != now.Mode.ToString())
                modes.Add(now.Mode.ToString());
        }

        Log($"No Teleport: cast at {point} but she did not move (at {Player().Position}; her modes while waited for: {string.Join(" ", modes)}; hovered at the cast: {hovered?.ToString() ?? "nothing"}).");
        return false;
    }

    public bool MoveTo(Point point)
    {
        var start = Player().Position;
        var began = DateTime.UtcNow;
        var deadline = DateTime.UtcNow.AddSeconds(2.5);
        while (DateTime.UtcNow < deadline)
        {
            var player = Player();
            if (Distance(player.Position, point) <= 3)
                return true;
            // Not a subtile moved after 0.4 s of pressing (against a wall the map does not show, a monster in the way):
            // given up, not pressed for the whole 2.5 s (4.5 s stood "round the wall" in a fight, twice over).
            if (DateTime.UtcNow - began > TimeSpan.FromMilliseconds(400) && player.Position == start)
                return false;
            DrinkIfNeeded(player);
            Aim(player.Position, point, aimHeight: 0);
            Press(Keys.ForceMove);
            Thread.Sleep(120);
        }

        return Distance(Player().Position, point) < Distance(start, point) - 2;
    }

    // ---- Exploring ----

    // Where she stood on her way while exploring a level (each step of a walk), for the rooms passed through; null otherwise.
    private List<Point>? _passed;

    // How near the middle of a room she has to come for it to count as looked at (its monsters read from the game).
    private const int RoomSeenWithin = 35;

    /// <summary>Visits every room of the player's level (nearest first), fighting what it meets, until <paramref name="until"/> holds.</summary>
    public void ExploreLevel(Func<bool>? until = null)
    {
        var level = Act[Player().Area];
        var grid = new MapGrid(level);
        if (!grid.IsWalkable(Player().Position) && grid.NearestWalkable(Player().Position, 5) is null)
            throw new BotStopped($"The player at {Player().Position} is not on the generated {level.Id}: the map does not match the game.");

        var rooms = level.Rooms
            .Select(r => grid.NearestWalkable(level.ToWorld(RoomCentre(level, r)), 25))
            .OfType<Point>()
            .Where(p => grid.FindPath(Player().Position, p) is not null)
            .ToList();
        var visited = new HashSet<int>();
        _passed = [];
        var quietRooms = 0;
        DateTime? roomDone = null;
        while (visited.Count < rooms.Count && until?.Invoke() != true)
        {
            // While levelling, 15 rooms in a row without a monster in sight: this game's monsters here are dead.
            if (until is not null && quietRooms >= 15)
            {
                Log($"{level.Id}: no monster in the last {quietRooms} rooms; it looks cleared.");
                break;
            }

            if (roomDone is { } done && (DateTime.UtcNow - done).TotalMilliseconds > 100)
                Log($"Slow: {(DateTime.UtcNow - done).TotalMilliseconds:F0} ms between two rooms.");
            var here = Player().Position;
            // A room is not for walking into: it is a place monsters may be, and the game holds the monsters of the rooms
            // round her (read up to 70 off). Every room she passed within 35 of the middle of (on the way to another, or
            // arrived at) is looked at: what was in it was seen, and gone after (the walk to the nearest seen monster
            // below). Walking to the middle of each one made a zigzag of the whole level.
            _passed.Add(here);
            var passedBy = Enumerable.Range(0, rooms.Count).Where(i => !visited.Contains(i) && _passed.Any(p => Distance(p, rooms[i]) <= RoomSeenWithin)).ToList();
            visited.UnionWith(passedBy);
            _passed.Clear();
            if (visited.Count >= rooms.Count)
                break;
            // Monsters in sight beyond the fight's reach (the game holds those within a few rooms of her): the room by the
            // nearest of them next, not the nearest room (every room of Tal Rasha's tomb was walked while farming). The
            // walk there fights them on the way.
            var unvisited = Enumerable.Range(0, rooms.Count).Where(i => !visited.Contains(i)).ToList();
            var seen = Enemies(here, 70).Where(m => Distance(here, m.Position) > FightRange).MinBy(m => Distance(here, m.Position));
            var next = seen is not null
                ? unvisited.MinBy(i => Distance(seen.Position, rooms[i]))
                : unvisited.MinBy(i => Distance(here, rooms[i]));
            Log($"{level.Id}: room {visited.Count + 1} of {rooms.Count}{(seen is not null ? $" (towards {seen.Class}, {Distance(here, seen.Position):F0} away)" : "")}.");
            TownChores.CheckMercenaryKind(this);
            try
            {
                WalkTo(grid, rooms[next], arriveWithin: 8, fight: true, until: until);
            }
            catch (Stuck stuck)
            {
                Log($"{stuck.Message} Skipping the room.");
            }

            roomDone = DateTime.UtcNow;

            // Broken gear: to town for repairs, when there is gold for them (else the trip is for nothing), once in a while.
            if (LowestDurability() < 0.15 && !_retreating && DateTime.UtcNow > _nextRepairTrip
                && reader.ReadInventory() is var purse && purse.Gold + purse.StashGold.Sum() >= 200)
            {
                _nextRepairTrip = DateTime.UtcNow.AddMinutes(10);
                throw new NeedTown($"Equipment is nearly broken ({LowestDurability():P0} durability left): to town for repairs.");
            }
            quietRooms = Enemies(Player().Position, 35).Any() ? 0 : quietRooms + 1;
            here = Player().Position;
            for (var i = 0; i < rooms.Count; i++)
            {
                if (Distance(here, rooms[i]) <= RoomSeenWithin)
                    visited.Add(i);
            }

            visited.Add(next);
        }

        _passed = null;
        if (until?.Invoke() != true)
            FightNearby(range: 30);
    }

    public static Point RoomCentre(MapLevel level, MapRoom room) => new(
        (room.Bounds.X - level.Bounds.X) * MapLevel.SubtilesPerTile + room.Bounds.Width * MapLevel.SubtilesPerTile / 2,
        (room.Bounds.Y - level.Bounds.Y) * MapLevel.SubtilesPerTile + room.Bounds.Height * MapLevel.SubtilesPerTile / 2);

    // ---- Fighting ----

    /// <summary>The walkable grid of the player's level, made once per level.</summary>
    public MapGrid GridHere()
    {
        var level = Act[Player().Area];
        if (_grid?.Levels[0] != level)
        {
            _grid = new MapGrid(level);
            _liveRead = DateTime.MinValue;
        }

        OverlayLiveCollision(_grid);
        return _grid;
    }

    // The game's collision flags (hex) from one subtile to another, a subtile at a time (why a walk the map holds open
    // stalls).
    private string StallFlags(Point from, Point to)
    {
        var grid = GridHere();
        var steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        return string.Join(" ", Enumerable.Range(0, steps + 1)
            .Select(i => new Point(from.X + (to.X - from.X) * i / Math.Max(1, steps), from.Y + (to.Y - from.Y) * i / Math.Max(1, steps)))
            .Select(p => grid.LiveFlags(p) is { } f ? f.ToString("X") : "?"));
    }

    private MapGrid? _grid;
    private DateTime _liveRead = DateTime.MinValue;
    private readonly HashSet<(AreaId, Rect)> _liveLogged = [];

    // The game's own collision of the rooms loaded round her laid over the generated map (twice a second at most):
    // where the generator is wrong (a row of the Durance of Hate's first level the map holds open is a wall in the
    // game; she walked into it for five minutes) the walk goes by what is really there. A room that differs is logged
    // once, with the subtiles.
    private void OverlayLiveCollision(MapGrid grid)
    {
        if (DateTime.UtcNow - _liveRead < TimeSpan.FromMilliseconds(500))
            return;
        _liveRead = DateTime.UtcNow;
        foreach (var room in reader.ReadRoomCollisions())
        {
            if (!grid.Levels.Any(l => l.Id == room.Area))
                continue;
            var differ = grid.Overlay(room.Bounds, room.Cells);
            if (differ.Count > 0 && _liveLogged.Add((room.Area, room.Bounds)))
                Log($"The game's collision differs from the map in {differ.Count} subtiles of {room.Area}'s room at {room.Bounds.X},{room.Bounds.Y} ({room.Bounds.Width}x{room.Bounds.Height}): " +
                    string.Join(" ", differ.Take(40).Select(p => $"{p.X},{p.Y}:{(grid.IsWalkable(p) ? "open" : "wall")}")) + (differ.Count > 40 ? " ..." : ""));
        }
    }

    /// <summary>
    /// Fights the enemies within <paramref name="range"/> until none is left: summoners first (shamans, nests, Blood
    /// Raven: what makes more monsters), from a little further; then those a missile can reach in a straight line, then
    /// the others the player can walk to within twice the range.
    /// </summary>
    public void FightNearby(int range, Func<Monster, bool>? worth = null)
    {
        var skipped = new HashSet<UnitId>();
        var outer = Step;
        while (true)
        {
            Step = $"{outer} (looking for a fight)";
            if (!_retreating && Player() is { Level: < DeadlyBelowLevel } me
                && Enemies(me.Position, 25).FirstOrDefault(IsDeadly) is { } deadly)
                throw new TooDangerous($"{deadly.Class} (lightning enchanted, mods [{string.Join(", ", deadly.Mods)}]) is {Distance(me.Position, deadly.Position):F0} away; too dangerous below level {DeadlyBelowLevel}.");
            var player = Player();
            var grid = GridHere();
            var enemies = Enemies(player.Position, range + SummonerReach)
                .Where(m => !skipped.Contains(m.Id) && !GivenUp(m.Id) && !Hopeless(player, m) && !IsImmune(player, m) && (Distance(player.Position, m.Position) <= range || IsSummoner(m)))
                .Where(m => worth?.Invoke(m) != false)
                .ToList();
            var target = enemies
                .OrderBy(m => IsSummoner(m) ? 0 : 1)
                .ThenBy(m => AttackUsesMana(player) && DrainsMana(m) ? 0 : 1)
                .ThenBy(m => grid.IsLineClear(player.Position, m.Position, MissileHalfWidth) ? 0 : 1)
                .ThenBy(m => Distance(player.Position, m.Position))
                .FirstOrDefault();
            if (target is null)
            {
                Step = outer; // (else each call nests one more "(looking for a fight)")
                return;
            }

            // (A search limited to the fight distance: a full one across a big level, for a monster on the far side of
            // a wall, takes seconds each.)
            if (!grid.IsLineClear(player.Position, target.Position, MissileHalfWidth)
                && grid.FindPathTo(player.Position, p => Distance(p, target.Position) <= 2, maxLength: 2 * FightRange) is null)
            {
                skipped.Add(target.Id); // behind walls and far round (or no way at all): leave it
                continue;
            }

            Fight(target.Id, seconds: IsSummoner(target) || target.Type is not (MonsterType.Normal or MonsterType.Minion) ? 30 : 12);
            skipped.Add(target.Id); // one fight each per round: one that ended at once ("no way to it") is not picked again
        }
    }

    // How far a bolt is cast from, in subtiles: Fire Bolt and the like fade out further away, and an aim much further
    // is off the screen.
    private const int CastRange = 20;

    // Half a missile's width, in subtiles: a bolt clips a wall's end or corner the thin line between centres misses.
    private const float MissileHalfWidth = 0.75f;

    // Monsters given up on, left alone until the time: picked again at once, they eat the same 30 seconds again.
    private readonly Dictionary<UnitId, DateTime> _givenUp = [];

    private bool GivenUp(UnitId id) => _givenUp.TryGetValue(id, out var until) && DateTime.UtcNow < until;

    // Kinds of monster given up on unhurt three times in an area, none of them killed there since (Tal Rasha's black locusts, young rock worms: no shot at
    // them, 5 to 14 s stood at each while the next one was picked): left alone there from then on.
    private readonly Dictionary<(AreaId, MonsterId), int> _unhurtGiveUps = [];

    private bool Hopeless(MainPlayer player, Monster monster) =>
        monster.Type is MonsterType.Normal or MonsterType.Minion
        && _unhurtGiveUps.TryGetValue((player.Area, monster.Class), out var times) && times >= 3;

    /// <summary>
    /// True when the monster resists the attack the character would make now so much (95% or more, such as
    /// Bishibosh against Fire Bolt: fire enchanted and magic resistant) that fighting it is a waste.
    /// </summary>
    // Act IV's trapped souls: fire-spitting traps in the walls, never hurt (twelve casts each, life still 100%).
    public bool IsImmune(MainPlayer player, Monster monster) =>
        monster.Class is MonsterId.TrappedSoul or MonsterId.TrappedSoul2 || !Combat.CanHurt(this, player, monster);

    /// <summary>
    /// True for a unique, champion or super unique that is lightning enchanted (Rakanishu, packs with it): every hit on it sends out charged bolts,
    /// which kill a low level character from full life within seconds.
    /// </summary>
    public bool IsDeadly(Monster monster) =>
        monster.Mods.Contains(LightningEnchanted)
        || (monster.Type == MonsterType.SuperUnique && data.Monsters.Find(monster.Class) is { } info
            && data.SuperUniques.Where(u => u.MonsterCode == info.Code).Any(u => u.Mods.First == LightningEnchanted || u.Mods.Second == LightningEnchanted || u.Mods.Third == LightningEnchanted));

    // monumod.txt: lightning enchanted (read on a unique Foul Crow; a unique Vile Hunter pack with it killed the
    // sorceress as she stepped out of a portal).
    private const int LightningEnchanted = 17;

    // The level below which deadly monsters are left alone.
    public const int DeadlyBelowLevel = 13;

    /// <summary>
    /// A monster's resistance: its class's for the difficulty (monstats.txt), with its unique modifiers (magic
    /// resistant +40 to fire, cold and lightning; fire, cold and lightning enchanted +50 to theirs) and what its stats
    /// add. A random unique's modifiers are not known, so they are not counted.
    /// </summary>
    public int Resistance(Monster monster, StatId resistance)
    {
        var info = data.Monsters.Find(monster.Class);
        var value = info?.ResistancesIn(_act?.Difficulty ?? Difficulty.Normal).Of(resistance) ?? 0;
        // The modifiers read from memory (any unique or champion), else a super unique's from superuniques.txt.
        IEnumerable<int> mods = monster.Mods;
        if (monster.Mods.Count == 0 && monster.Type == MonsterType.SuperUnique && info is not null
            && data.SuperUniques.FirstOrDefault(u => u.MonsterCode == info.Code) is { } unique)
            mods = [unique.Mods.First, unique.Mods.Second, unique.Mods.Third];
        {
            foreach (var mod in mods)
            {
                value += (mod, resistance) switch
                {
                    (8, StatId.FireResist or StatId.ColdResist or StatId.LightningResist) => 40,
                    (9, StatId.FireResist) or (17, StatId.LightningResist) or (18, StatId.ColdResist) => 50,
                    _ => 0,
                };
            }
        }

        // The game's own stat, when the monster carries it, already holds the base (monstats) and its modifiers: not
        // added to the table's (a Burning Dead's 50 fire read as 100, immune, and she hit them with her sword).
        return monster.GetStat(resistance) is { } inGame ? Math.Max(inGame, value) : value;
    }

    // How much further than the fight range summoners are gone for.
    private const int SummonerReach = 10;

    /// <summary>True when the monster makes more monsters (raises the dead, lets them out of a nest, lays eggs): it is fought first.</summary>
    public bool IsSummoner(Monster monster) => data.Monsters.Find(monster.Class)?.IsSummoner == true;

    /// <summary>
    /// The nearest other enemy standing in the line from <paramref name="from"/> to the target, which a bolt would hit
    /// instead; null when the line is free of monsters.
    /// </summary>
    public static Monster? InTheWay(Point from, Monster target, IEnumerable<Monster> enemies)
    {
        double dx = target.Position.X - from.X, dy = target.Position.Y - from.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1)
            return null;
        Monster? nearest = null;
        var nearestAlong = double.MaxValue;
        foreach (var other in enemies)
        {
            if (other.Id == target.Id)
                continue;
            double ox = other.Position.X - from.X, oy = other.Position.Y - from.Y;
            var along = (ox * dx + oy * dy) / length; // how far along the line
            var aside = Math.Abs(ox * dy - oy * dx) / length; // how far from it
            if (along > 0.5 && along < length - 1 && aside < InTheWayWidth && along < nearestAlong)
                (nearest, nearestAlong) = (other, along);
        }

        return nearest;
    }

    // Subtiles either side of a missile's line where a monster is hit instead of the target (a monster is about 2 wide).
    private const double InTheWayWidth = 1.6;

    // ---- Fire on the ground ----

    // Her own fire on the ground, which does not hurt her (a sorceress's Fire Wall, Blaze, Meteor's flames).
    private static readonly HashSet<string> OwnFire = new(StringComparer.OrdinalIgnoreCase) { "firewall", "firewallmaker", "blaze", "meteorfire" };

    private readonly HashSet<string> _fireSeen = [];

    /// <summary>
    /// Where enemy fire lies on the ground within 20 of her (missiles.txt fire that stays where it is: fire walls,
    /// burning ground); a sorceress's own is left out. Each kind is logged the first time it is seen.
    /// </summary>
    public IReadOnlyList<Point> GroundFire()
    {
        var player = Player();
        var own = player.Class == CharacterClass.Sorceress;
        var fire = new List<Point>();
        foreach (var missile in reader.ReadMissiles())
        {
            if (Distance(missile.Position, player.Position) > 20)
                break; // (nearest first)
            // (Every kind seen once in the log: proof the missiles are read, and what is about.)
            if (_fireSeen.Add("any " + (missile.Name ?? missile.Class.ToString())))
                Log($"Missile seen: {missile.Name ?? $"class {missile.Class}"} at {missile.Position} ({Distance(missile.Position, player.Position):F0} from her{(missile.IsGroundFire ? ", ground fire" : "")}).");
            if (!missile.IsGroundFire || (own && missile.Name is { } name && OwnFire.Contains(name)))
                continue;
            if (_fireSeen.Add(missile.Name ?? missile.Class.ToString()))
                Log($"Fire on the ground: {missile.Name ?? $"missile {missile.Class}"} at {missile.Position} ({Distance(missile.Position, player.Position):F0} from her).");
            fire.Add(missile.Position);
        }

        return fire;
    }

    // How far a spot is from the ray that starts at a and goes through b (a beam cast from a at b): its distance to
    // the line for a spot ahead of a, else its distance to a.
    private static double FromRay(Point a, Point b, Point p)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, px = p.X - a.X, py = p.Y - a.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.001 || px * dx + py * dy <= 0)
            return Math.Sqrt(px * px + py * py);
        return Math.Abs(px * dy - py * dx) / length;
    }

    // True when a spot is within 3 of fire on the ground.
    private static bool InFire(Point p, IReadOnlyList<Point> fire) => fire.Any(f => Distance(p, f) < 3);

    /// <summary>
    /// Out of fire on the ground when she stands within 2 of it: to the nearest spot 4 or more from any (walked, else
    /// teleported). True when she moved.
    /// </summary>
    public bool StepOutOfFire(MainPlayer player)
    {
        var fire = GroundFire();
        if (!fire.Any(f => Distance(f, player.Position) <= 3))
            return false;
        var grid = GridHere();
        if (grid.FindPathTo(player.Position, p => fire.All(f => Distance(p, f) >= 5), maxLength: 24) is not { Count: > 1 } way)
            return false;
        Log($"Standing in fire at {player.Position}: out to {way[^1]}.");
        Step = "out of the fire";
        // Teleported out when she can (at once; a walk through burning ground burns on), else walked.
        if (!(CanCast(player, SkillId.Teleport) && TeleportTo(way[^1], quick: true)))
            MoveTo(way[^1]);
        return true;
    }

    private DateTime _lastLightningDodge = DateTime.MinValue;

    /// <summary>
    /// Enemy lightning within 6 of her (Diablo's red lightning, a Storm Caster's bolts, a lightning enchanted
    /// monster's charged bolts): out of its way at once, to a spot 7 or more from every bolt and, with a boss
    /// <paramref name="from"/>, off the line from it to her (a beam goes on along it); by Teleport when she can. At
    /// most once every 0.6 s. True when she moved.
    /// </summary>
    public bool DodgeLightning(MainPlayer player, Monster? from = null)
    {
        if (DateTime.UtcNow - _lastLightningDodge < TimeSpan.FromMilliseconds(600))
            return false;
        var bolts = new List<Missile>();
        foreach (var missile in reader.ReadMissiles())
        {
            if (Distance(missile.Position, player.Position) > 6)
                break; // (nearest first)
            if (missile.IsLightning)
                bolts.Add(missile);
        }

        if (bolts.Count == 0)
            return false;
        var grid = GridHere();
        var fire = GroundFire();
        var way = grid.FindPathTo(player.Position, p => bolts.All(b => Distance(p, b.Position) >= 7) && Distance(p, player.Position) >= 5
                && !InFire(p, fire) && (from is null || FromRay(from.Position, player.Position, p) >= 6 && Distance(p, from.Position) >= 12),
            maxLength: 30);
        if (way is not { Count: > 1 })
            return false;
        _lastLightningDodge = DateTime.UtcNow;
        Log($"Lightning at her ({string.Join(", ", bolts.Select(b => b.Name).Distinct())}, the nearest {Distance(bolts[0].Position, player.Position):F0} off): out of its way to {way[^1]}.");
        Step = "out of the lightning";
        if (!(CanCast(player, SkillId.Teleport) && TeleportTo(way[^1], quick: true)))
            MoveTo(way[^1]);
        return true;
    }

    /// <summary>
    /// The way to the nearest place from which the target can be shot (no wall and no other monster in the line, no
    /// monster within 3 subtiles, within <paramref name="castRange"/> of it), at most 15 steps; null when there is none.
    /// </summary>
    public IReadOnlyList<Point>? WayToClearShot(MapGrid grid, Monster target, IReadOnlyList<Monster> enemies, int castRange = CastRange - 1)
    {
        var others = enemies.Where(e => e.Id != target.Id).ToList();
        var fire = GroundFire();
        // Past Normal, not into the pack: 3 from the others let her walk 12 steps into a unique Dark Shaman's seven, and
        // she went from 51% to dead in two seconds of fireballs (Catacombs 2, Nightmare).
        var hard = _act?.Difficulty is Difficulty.Nightmare or Difficulty.Hell;
        var packed = others.Any(e => e.Type is MonsterType.Unique or MonsterType.Champion or MonsterType.SuperUnique) || target.Type is MonsterType.Unique or MonsterType.SuperUnique;
        var keep = !hard ? 3 : packed ? 8 : 6;
        return grid.FindPathTo(Player().Position, p =>
            Distance(p, target.Position) is var d && d <= castRange && d >= (hard ? 10 : 8)
            && others.All(e => Distance(p, e.Position) >= keep) && !InFire(p, fire)
            && grid.IsLineClear(p, target.Position, MissileHalfWidth)
            && InTheWay(p, target, others) is null, maxLength: 15);
    }

    /// <summary>Attacks one monster with the class's combat until it dies, leaves, or <paramref name="seconds"/> pass.</summary>
    public void Fight(UnitId id, int seconds = 12)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        var started = DateTime.UtcNow;
        double? firstCast = null; // ms from the fight's start to its first cast (reaction time)
        var attacks = 0;
        var repositions = 0;
        var castsWithoutDamage = 0;
        var movesWithoutAttack = 0;
        var shockSteps = 0;
        Point? kiteFrom = null; // where the last step back started
        Point? shockFrom = null; // where the last step off a lightning thrower started
        var fireSteps = 0;
        var lightningDodges = 0;
        var kites = 0;
        var drainerKites = 0;
        var lastKite = DateTime.MinValue;
        var bossKites = 0;
        var beamDodges = 0;
        var lastBeamDodge = DateTime.MinValue;
        var lastLife = int.MaxValue;
        var startMana = Player().GetStat(StatId.Mana) ?? 0;
        int? startLife = reader.ReadMonsters().FirstOrDefault(m => m.Id == id)?.LifePercent;
        _modesSeen.Clear();
        var first = reader.ReadMonsters().FirstOrDefault(m => m.Id == id);
        var name = first?.Class.ToString() ?? "?";
        Step = $"fighting {name} {id.Value}";
        using var reason = Because(first is null ? "an enemy near"
            : $"{(first.Type is MonsterType.SuperUnique ? "a boss" : first.Type is MonsterType.Unique or MonsterType.Champion ? $"a {first.Type.ToString().ToLowerInvariant()}" : "an enemy")} "
              + $"{Distance(first.Position, Player().Position):F0} away{(Distance(first.Position, Player().Position) <= 12 ? ", in reach of her" : ", in the way")}");
        // Bosses, uniques, champions and summoners are pictured: the start, every 5 seconds, and the end.
        var notable = first is not null && (first.Type is not (MonsterType.Normal or MonsterType.Minion) || IsSummoner(first));
        if (notable)
        {
            Proof($"fighting {name}");
            Log($"{name} {id.Value} is {first!.Type}{(first.SuperUniqueId is { } su ? $" {su} ({data.SuperUniques.Find(su)?.Code})" : "")}, mods [{string.Join(", ", first.Mods)}].");
        }
        var nextPicture = DateTime.UtcNow.AddSeconds(5);
        var (attacksSeen, lastAttackAt) = (0, DateTime.UtcNow);
        var curseHops = 0;
        var loopStarts = (DateTime.UtcNow - started).TotalMilliseconds; // after the picture of a notable one
        string outcome;
        var approachFailures = 0;
        while (true)
        {
            if (notable && DateTime.UtcNow >= nextPicture)
            {
                Proof($"fighting {name}", log: false);
                nextPicture = DateTime.UtcNow.AddSeconds(5);
            }

            if (DateTime.UtcNow >= deadline)
            {
                outcome = "gave up";
                break;
            }

            // No attack 4 s in, or none for 4 s later on (no shot: a door that will not open, a wall between, a locust
            // swarm over a wall): given up for now, not stood at for the whole fight (30 s behind a tomb door; 14 s
            // moving in place at a young rock worm after one cast). A boss is kited longer between casts.
            if (attacks != attacksSeen)
                (attacksSeen, lastAttackAt) = (attacks, DateTime.UtcNow);
            if (attacks == 0 ? DateTime.UtcNow - started > TimeSpan.FromSeconds(4)
                    : !notable && DateTime.UtcNow - lastAttackAt > TimeSpan.FromSeconds(4))
            {
                outcome = "no shot";
                break;
            }

            var player = Player();
            DrinkIfNeeded(player);
            if (first?.Class is MonsterId.RiverStalkerLimb or MonsterId.RiverStalkerHead
                && reader.ReadMonsters().FirstOrDefault(m => m.Id == id) is { } now && (_modesSeen.Count == 0 || now.Mode != _modesSeen[^1]))
                _modesSeen.Add(now.Mode);
            if (reader.ReadMonsters().FirstOrDefault(m => m.Id == id) is not { IsEnemy: true } monster)
            {
                outcome = reader.ReadCorpses().Any(m => m.Id == id) ? "killed" : "lost";
                break;
            }

            TownChores.CheckMercenaryKind(this);
            // Standing in fire (a fire wall, burning ground): out of it before anything else, a few times a fight.
            // Lightning coming at her: out of its way first (it hits very hard: Diablo's beam, Storm Casters).
            if (lightningDodges < 40 && DodgeLightning(player, monster.Type is MonsterType.Unique or MonsterType.SuperUnique ? monster : null))
            {
                lightningDodges++;
                continue;
            }

            if (fireSteps < 30 && StepOutOfFire(player))
            {
                fireSteps++;
                continue;
            }

            if (IsImmune(player, monster))
            {
                outcome = "immune to every attack";
                break;
            }

            // A summoner come into reach goes first (FightNearby picks it next).
            var grid = GridHere();

            // Cursed with one that multiplies what she takes (the Oblivion Knights' Lower Resist, Amplify Damage and
            // Decrepify: her resistances below zero, physical damage doubled): out of reach by Teleport and no casting
            // until it wears off (up to 12 s a fight, 8 hops); without Teleport or the mana for it, the fight goes on.
            // (One window per curse, not per fight: Lower Resist lasts long, and fight after fight of hops at 25% mana
            // got nothing killed in the Chaos Sanctuary.)
            if (player.States.Where(DangerousCurses.Contains).ToList() is { Count: > 0 } curses && player.Area != Town)
            {
                if (_cursedSince == DateTime.MinValue)
                    _cursedSince = DateTime.UtcNow;
                if (DateTime.UtcNow - _cursedSince < TimeSpan.FromSeconds(12))
                {
                    var closeBy = Enemies(player.Position, 14).ToList();
                    if (closeBy.Count == 0)
                    {
                        Step = $"waiting out {string.Join(", ", curses)} (fighting {name} {id.Value})";
                        (lastAttackAt, started) = (DateTime.UtcNow, attacks == 0 ? DateTime.UtcNow : started);
                        Thread.Sleep(100);
                        continue;
                    }

                    if (curseHops < 8 && CanCast(player, SkillId.Teleport)
                        && Enemies(player.Position, 40).ToList() is var curseRing
                        && grid.FindPathTo(player.Position, p => curseRing.All(m => Distance(p, m.Position) >= 16) && !InFire(p, GroundFire()), maxLength: 35) is { Count: > 1 } safe)
                    {
                        curseHops++;
                        Log($"Cursed ({string.Join(", ", curses)}) with {closeBy.Count} monsters within 14: teleporting away until it wears off.");
                        Step = $"teleporting away from {string.Join(", ", curses)}";
                        // (A hop reaches about 18 steps: the path's 30th step left her where she stood, half the time.)
                        TeleportTo(safe[Math.Min(safe.Count - 1, 18)], quick: true);
                        (lastAttackAt, started) = (DateTime.UtcNow, attacks == 0 ? DateTime.UtcNow : started);
                        continue;
                    }
                }
            }
            else if (_cursedSince != DateTime.MinValue)
            {
                Log($"The curse has worn off after {(DateTime.UtcNow - _cursedSince).TotalSeconds:F0} s: fighting again.");
                _cursedSince = DateTime.MinValue;
            }
            // (Not a boss: a quest fights it again at once, and the two took turns, 0.1 s each, Izual at 15%.)
            // Only a summoner she can shoot: none of the others in the line to him (her bolts burst on them, and the fight
            // with him ends at once as no shot). Else she left each Flayer for a Flayer Shaman behind five of them, and
            // fought nothing at all while they hit her: three times driven out of the Flayer Jungle.
            if (!IsSummoner(monster) && monster.Type is not (MonsterType.Unique or MonsterType.SuperUnique)
                && Enemies(player.Position, FightRange + SummonerReach).ToList() is var nearSummoners
                && nearSummoners.Any(m => IsSummoner(m) && !GivenUp(m.Id) && !IsImmune(player, m) && grid.IsLineClear(player.Position, m.Position, MissileHalfWidth)
                                          && InTheWay(player.Position, m, nearSummoners.Where(o => o.Id != m.Id)) is null))
            {
                outcome = "left for a summoner";
                break;
            }

            // A boss within 7 (Andariel): away from it before anything else (the rules below would stand and trade blows
            // beside it): to 11 from it with a clear line back at it, else anywhere 11 from it.
            if (bossKites < 40
                && Enemies(player.Position, 7).Where(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique).ToList() is { Count: > 0 } bosses
                && Enemies(player.Position, 30).ToList() is var all
                && (grid.FindPathTo(player.Position, p => all.All(m => Distance(p, m.Position) >= (bosses.Any(b => b.Id == m.Id) ? 11 : 6))
                        && grid.IsLineClear(p, bosses[0].Position, MissileHalfWidth), maxLength: 20)
                    ?? grid.FindPathTo(player.Position, p => bosses.All(b => Distance(p, b.Position) >= 11), maxLength: 24)) is { Count: > 1 } escape)
            {
                bossKites++;
                // With Teleport (Duriel outruns her, his aura slowing her): far off in one cast, 16 or more from the
                // boss with a clear line back at it, else where the walk would have gone.
                var far = grid.FindPathTo(player.Position, p => bosses.All(b => Distance(p, b.Position) >= 16)
                        && Distance(p, player.Position) <= 24 && grid.IsLineClear(p, bosses[0].Position, MissileHalfWidth), maxLength: 40);
                var to = far is { Count: > 1 } ? far[^1] : escape[^1];
                var teleported = TeleportTo(to);
                Log($"{bosses[0].Class} at {Distance(player.Position, bosses[0].Position):0.#}: {(teleported ? "teleported" : "walking")} to {to}, {Distance(to, bosses[0].Position):0.#} from it (mana {Player().GetStat(StatId.Mana)}).");
                if (!teleported)
                    Step = $"fighting {name} {id.Value} (away from the boss)";
                    MoveTo(escape[^1]);
                continue;
            }

            // Diablo's Red Lightning Hose: a beam along the line from him to her that takes most of her life in two
            // seconds (76% to 24% in four, standing in it). When her life falls fast near him, a teleport sideways, off
            // that line (not along it, where the beam still reaches): 6 or more from the line, 14 to 24 from him.
            if (monster.Class == MonsterId.Diablo && beamDodges < 30 && DateTime.UtcNow - lastBeamDodge > TimeSpan.FromSeconds(1)
                && Distance(player.Position, monster.Position) <= 40 && CanCast(player, SkillId.Teleport)
                && _lifeSeen.Where(l => DateTime.UtcNow - l.At <= TimeSpan.FromMilliseconds(1000)).Select(l => l.Life)
                    .DefaultIfEmpty(0).Max() - (player.LifePercent ?? 100) >= 6
                && grid.FindPathTo(player.Position, p => FromRay(monster.Position, player.Position, p) >= 6
                    && Distance(p, monster.Position) is >= 14 and <= 24 && Distance(p, player.Position) <= 22
                    && !InFire(p, GroundFire()) && grid.IsLineClear(p, monster.Position, MissileHalfWidth), maxLength: 40) is { Count: > 1 } aside)
            {
                beamDodges++;
                lastBeamDodge = DateTime.UtcNow;
                var lost = _lifeSeen.Max(l => l.Life) - (player.LifePercent ?? 100);
                Log($"Diablo's lightning: life {player.LifePercent}% (down {lost} lately): teleporting aside to {aside[^1]}, {FromRay(monster.Position, player.Position, aside[^1]):F0} off his line.");
                Step = $"fighting {name} {id.Value} (out of his lightning)";
                if (beamDodges == 1)
                    Proof("out of Diablo's lightning");
                TeleportTo(aside[^1], quick: true);
                continue;
            }

            // One that throws lightning when hit (Lightning Enchanted, a scarab's charged bolts): a few steps off first, to
            // 10 or more with a clear shot, so the bolts its hits let loose spread out before they reach her (at most 3
            // times a fight: the beetles follow).
            // Not when it cannot be done: pinned by others at arm's length, or the last step off did not get her anywhere
            // (the narrow tunnels, monsters on every side: she stepped and stepped and was hit meanwhile): she fights
            // from where she stands instead.
            if (ShocksWhenHit(monster) && shockSteps < 3 && Distance(player.Position, monster.Position) < 8
                && (Enemies(player.Position, 3).Any(m => m.Id != monster.Id) || shockFrom is { } from && Distance(from, player.Position) < 3))
            {
                Log($"{name} throws lightning when hit, but she cannot get off it ({(shockFrom is null ? "pinned by others" : "the last step got her nowhere")}): fighting from here.");
                shockSteps = 3;
            }

            if (ShocksWhenHit(monster) && Distance(player.Position, monster.Position) < 8 && shockSteps < 3
                && grid.FindPathTo(player.Position, p => Distance(p, monster.Position) >= 10 && Distance(p, player.Position) <= 15
                    && grid.IsLineClear(p, monster.Position, MissileHalfWidth), maxLength: 30) is { Count: > 1 } off)
            {
                shockSteps++;
                shockFrom = player.Position;
                Log($"{name} throws lightning when hit: stepping off to {off[^1]} first ({Distance(off[^1], monster.Position):F0} from it).");
                Step = $"fighting {name} {id.Value} (off a lightning thrower)";
                MoveTo(off[^1]);
                continue;
            }

            // Hit at arm's length by another (a pack pinning her in a doorway while she moved for a shot at a shaman
            // behind it, her mana full and her life going): the one beside her first, before any walking for the target.
            if (Distance(player.Position, monster.Position) > 3
                && Enemies(player.Position, 3).FirstOrDefault(m => m.Id != monster.Id && !IsImmune(player, m)) is { } pressing)
            {
                firstCast ??= (DateTime.UtcNow - started).TotalMilliseconds;
                Combat.Attack(this, player, pressing);
                attacks++;
                continue;
            }

            // A closed door on the line (the walking grid counts doors in sight as open): opened first, if it opens,
            // else the line is blocked (bolts burst on it: 19 casts at a ghoul behind one emptied her mana).
            var closedDoor = ClosedDoorOnLine(player.Position, monster.Position);
            // Or one beside her while her moves get no shot: the walk to a clear shot goes through its doorway (the
            // grid counts doors in sight as open) without the door being on the straight line (Tal Rasha's tombs: half
            // a minute pressed against it).
            if (closedDoor is null && movesWithoutAttack >= 1)
                closedDoor = reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable && Distance(o.Position, player.Position) <= 5)
                    .MinBy(o => Distance(o.Position, player.Position));
            if (closedDoor is not null && !_openingDoor && !_stuckDoors.Contains((player.Area, closedDoor.Position)))
            {
                Log($"A closed {closedDoor.Class} at {closedDoor.Position} is between her and {name}: opening it.");
                _openingDoor = true;
                try
                {
                    var opened = UseObject(closedDoor.Class, until: () => !reader.ReadObjects().Any(o => o.Id == closedDoor.Id && o.IsSelectable), only: closedDoor.Id);
                    Thread.Sleep(500);
                    var after = reader.ReadObjects().FirstOrDefault(o => o.Id == closedDoor.Id);
                    Log($"The {closedDoor.Class} at {closedDoor.Position}: {(opened ? "clicked" : "not clicked")}, mode now {after?.Mode.ToString() ?? "gone"}.");
                    if (!opened)
                    {
                        _stuckDoors.Add((player.Area, closedDoor.Position));
                        grid.Block(closedDoor.Position, radius: 2);
                    }
                }
                finally
                {
                    _openingDoor = false;
                }

                continue;
            }

            // A wall between them: to the nearest spot with a clear shot from a distance, not up to the monster (in
            // cluttered ground the line only clears right next to it); with none near, round the wall towards it.
            // After a few such moves without a cast (the wide check too strict among rocks and bushes), the thin line
            // is enough.
            var blocked = closedDoor is not null || (movesWithoutAttack < 4
                ? !grid.IsLineClear(player.Position, monster.Position, MissileHalfWidth)
                : !grid.IsLineClear(player.Position, monster.Position));
            if (blocked)
            {
                movesWithoutAttack++;
                if (movesWithoutAttack <= 4 && WayToClearShot(grid, monster, Enemies(player.Position, 40).ToList()) is { Count: > 1 } shot)
                {
                    Step = $"fighting {name} {id.Value} (to a clear shot)";
                    // Walked, else (held behind a tomb pillar: moves that never moved her, 11 s standing) teleported
                    // straight to the spot with the shot.
                    if (!MoveTo(shot[Math.Min(8, shot.Count - 1)]) && CanCast(Player(), SkillId.Teleport) && TeleportTo(shot[^1], quick: true))
                        Log($"Could not walk to a clear shot at {name}: teleported to {shot[^1]}.");
                    continue;
                }

                if (grid.FindPath(player.Position, monster.Position) is not { Count: > 1 } path)
                {
                    outcome = "no way to it";
                    break;
                }

                // Never round the wall into a crowd: where the walk leads (8 steps on) with three or more monsters
                // within 8 of it, the target is given up and the fight comes to her (round a wall in the River of Flame
                // she walked into a pack of World Killers, poisoned and stunned to 55%).
                var ahead = path[Math.Min(8, path.Count - 1)];
                var crowd = Enemies(ahead, 8).Count(m => m.Id != id);
                if (crowd >= 2 || Enemies(ahead, 4).Any(m => m.Id != id))
                {
                    Log($"Round the wall to {name}: {crowd + 1} monsters where the way leads ({ahead}); not walking into them.");
                    outcome = "no shot";
                    break;
                }

                Step = $"fighting {name} {id.Value} (round the wall)";
                if (!MoveTo(path[Math.Min(4, path.Count - 1)]) && CanCast(Player(), SkillId.Teleport)
                    && path.Take(Math.Min(TeleportHop, path.Count)).Skip(4).Where(grid.IsWalkable).LastOrDefault() is { } hop && hop != default
                    && TeleportTo(hop, quick: true))
                    Log($"Could not walk round the wall to {name}: teleported to {hop}.");
                continue;
            }

            // Too far for a bolt to reach (summoners are gone for from further than the fight range, and an aim off
            // the screen is pulled in): walk closer first.
            if (Distance(player.Position, monster.Position) > CastRange
                && grid.FindPath(player.Position, monster.Position) is { Count: > 1 } nearer)
            {
                // Only as far as casting range: the first point of the path within it, at most 6 steps on.
                // (At least 4 steps: MoveTo counts 3 subtiles as there, so a nearer point would not move at all.)
                var stop = nearer.Select((p, i) => (p, i)).FirstOrDefault(x => Distance(x.p, monster.Position) <= CastRange - 1).i;
                Step = $"fighting {name} {id.Value} (closer, out of range)";
                var before = player.Position;
                var closer = nearer[Math.Min(nearer.Count - 1, Math.Clamp(stop == 0 ? 6 : stop, 4, 6))];
                // Never closer into a crowd either: three or more others within 8 of where the walk leads, or a unique or
                // champion within 10 of it, and the target is given up for the fight to come to her (a unique Guardian,
                // fast and with an aura, was not walked to round a wall, but a plain one beside it was walked to: 68% to
                // dead in three seconds, Claw Viper Temple, Nightmare).
                var others = Enemies(closer, 10).Where(m => m.Id != id).ToList();
                if (others.Count(m => Distance(m.Position, closer) <= 8) >= 3
                    || others.Any(m => m.Type is MonsterType.Unique or MonsterType.Champion or MonsterType.SuperUnique))
                {
                    Log($"Closer to {name}: {others.Count} monsters by where the way leads ({closer}), {others.Count(m => m.Type is MonsterType.Unique or MonsterType.Champion or MonsterType.SuperUnique)} of them unique or champion; not walking into them.");
                    outcome = "no shot";
                    break;
                }

                MoveTo(closer);
                // Not a step nearer (twice): a teleport towards it, then the target given up. (Each try sent nothing: she
                // stood 19 s by Baal Subject 1 with no input, and his Fallen killed her from 69%.)
                if (Distance(Player().Position, before) < 1 && ++approachFailures >= 2)
                {
                    if (approachFailures == 2 && CanCast(Player(), SkillId.Teleport)
                        && nearer.Take(Math.Min(TeleportHop, nearer.Count)).Where(grid.IsWalkable)
                            .LastOrDefault(q => Distance(q, monster.Position) >= 6) is { } hopTo && hopTo != default && TeleportTo(hopTo, quick: true))
                    {
                        Log($"Could not walk closer to {name}: teleported to {hopTo}.");
                        continue;
                    }

                    Log($"Could not get closer to {name} ({Distance(Player().Position, monster.Position):F0} away): giving it up.");
                    outcome = "no shot";
                    break;
                }

                continue;
            }

            // A monster at arm's length hits every second while the target is cast at (and a bolt cast past it may hit
            // it instead): it goes first.
            // A monster at arm's length: step back out of reach first (a few times a fight), then deal with it.
            // A caster keeps monsters that drain mana away (closer than 8, not only at arm's length): their hits take
            // the mana the spells need.
            // A mana drainer (the willowisps: Act 4's Burning and Black Souls, whose lightning takes mana) within 12: kept
            // off at 14, up to 20 times a fight (at 8 and 11, eight times, they emptied her mana).
            // (Within 8, kept off at 12, up to 8 times a fight: at 12, 14 and 20 times she stepped back more than she cast.)
            var drainerClose = AttackUsesMana(player) && Enemies(player.Position, 8).Any(DrainsMana);
            var fire = GroundFire();
            // A boss (unique, champion) at arm's length: stepped back from again and again (cast, step back, cast), as a
            // player fights a melee boss such as the Smith; the others only when they are a danger.
            // (A unique or super unique, Andariel among them, all fight long: up to 40 times.)
            // (By the strongest at arm's length, not only the target: Andariel beside her while she casts at a shaman.)
            // (A boss reaches further and hits far harder: one within 7 counts as at arm's length.)
            var bossNear = Enemies(player.Position, 7).Where(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique).ToList();
            var atArm = Enemies(player.Position, 4).ToList();
            var strongest = atArm.Concat(bossNear).Append(monster)
                .MaxBy(m => m.Type switch { MonsterType.Unique or MonsterType.SuperUnique => 2, MonsterType.Champion => 1, _ => 0 })!;
            // With Teleport and the mana for it, a hop away is cheap and the pack cannot follow at once (Act 4's Dark
            // Familiars and Urdars took her from 68% to 7% in two seconds while she stood and cast).
            var canHop = CanCast(player, SkillId.Teleport) && player.Area != Town;
            // A boss about (within 30): no monster is fought at arm's length. In the Chaos Sanctuary a Doom Knight beside
            // her at full life kept her flinching (one cast in 5.4 s) until Infector of Souls arrived and killed her.
            var bossAbout = Enemies(player.Position, 30).Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique);
            var kiteLimit = strongest.Type switch
            {
                MonsterType.Unique or MonsterType.SuperUnique => 40,
                MonsterType.Champion => 10,
                _ => canHop ? bossAbout ? 20 : 6 : 3,
            };
            // Only from a danger: a boss, a champion at arm's length, two or more at arm's length, or one while her life
            // is under 70%. One ordinary monster beside her at good health is killed where she stands (the Meteor at her
            // feet, then the cast at it): stepping back from each, 11 off and by Teleport, she spent fights moving.
            var danger = bossNear.Count > 0 || atArm.Any(m => m.Type == MonsterType.Champion) || atArm.Count >= 2
                         || (atArm.Count == 1 && (player.LifePercent < 70 || bossAbout || player.LifePercent < 90 && FlinchedLately(player)));
            var rested = bossNear.Count > 0 || DateTime.UtcNow - lastKite >= TimeSpan.FromSeconds(bossAbout ? 0.75 : 1.5);
            // A step back that got her nowhere (hemmed in, a narrow corridor): no more of them this fight, she fights.
            if (kiteFrom is { } kitedFrom && kites < kiteLimit && Distance(kitedFrom, player.Position) < 3 && danger)
            {
                Log($"The last step back from {name} got her nowhere: fighting from here instead.");
                kites = kiteLimit;
                kiteFrom = null;
            }

            if ((kites < kiteLimit && danger && rested || drainerKites < 8 && drainerClose)
                && Enemies(player.Position, 30).ToList() is var near
                && grid.FindPathTo(player.Position, p => near.All(m => Distance(p, m.Position) >= (DrainsMana(m) && AttackUsesMana(player) ? 12 : m.Type is MonsterType.Unique or MonsterType.SuperUnique ? 11 : 8))
                    && grid.IsLineClear(p, monster.Position, MissileHalfWidth) && !InFire(p, fire), maxLength: bossNear.Count > 0 ? 20 : 14) is { Count: > 1 } away)
            {
                if (drainerClose)
                    drainerKites++;
                else
                    kites++;
                lastKite = DateTime.UtcNow;
                kiteFrom = drainerClose ? null : player.Position;
                Step = $"fighting {name} {id.Value} (stepping back)";
                // Teleport, one cast, for anything more than 4 steps off (a walk back waits until she is there: too
                // slow); it lands where the cursor points, within its reach.
                var stepWatch = System.Diagnostics.Stopwatch.StartNew();
                var hopped = canHop && away.Count - 1 > 4 && TeleportTo(away[Math.Min(away.Count - 1, 16)], quick: true);
                if (!hopped)
                    MoveTo(away[^1]);
                Log($"Stepped back from {(drainerClose ? "a mana drainer" : string.Join(", ", atArm.Concat(bossNear).Select(m => m.Class).Distinct()))} (life {player.LifePercent}%): {away.Count - 1} steps, {(hopped ? "teleported" : "walked")} in {stepWatch.ElapsedMilliseconds} ms, {(drainerClose ? drainerKites : kites)} this fight.");
                continue;
            }

            if (Enemies(player.Position, 3).FirstOrDefault(m => m.Id != monster.Id) is { } close)
            {
                firstCast ??= (DateTime.UtcNow - started).TotalMilliseconds;
                Combat.Attack(this, player, close);
                attacks++;
                continue;
            }

            // Another monster in the line (Blood Raven's zombies, a shaman's Fallen): a bolt would hit it instead. Step
            // to where the line is free; with no such place near, or after a few tries, clear the way by hitting the
            // one in front.
            if (Combat.StopsAtFirstHit(this, player)
                && Enemies(player.Position, 40).ToList() is var around
                && InTheWay(player.Position, monster, around) is { } blocker)
            {
                if (repositions < 4 && WayToClearShot(grid, monster, around) is { Count: > 1 } way)
                {
                    repositions++;
                    Log($"{blocker.Class} is in the way of {name}: moving {way.Count - 1} steps for a clear shot.");
                    Step = $"fighting {name} {id.Value} (past one in the way)";
                    MoveTo(way[Math.Min(8, way.Count - 1)]);
                    continue;
                }

                firstCast ??= (DateTime.UtcNow - started).TotalMilliseconds;
                Combat.Attack(this, player, blocker);
                attacks++;
                continue;
            }

            // Casts that do nothing: something the map does not show is in the way (a low stone wall, a fence end).
            // Walk a few steps towards the monster and try again from there.
            if ((monster.LifePercent ?? 100) < lastLife)
            {
                (lastLife, castsWithoutDamage) = (monster.LifePercent ?? 100, 0);
                // Hurting it: keep at it a while longer (up to a minute and a half in all), not give up at 5%.
                var later = DateTime.UtcNow.AddSeconds(6);
                if (later > deadline && later < started.AddSeconds(90))
                    deadline = later;
            }
            else if (castsWithoutDamage >= 8 && grid.FindPath(player.Position, monster.Position) is { Count: > 3 } closer)
            {
                var others = Enemies(player.Position, 40).ToList();
                Log($"{castsWithoutDamage} attacks did not hurt {name}: moving closer. It is {Distance(player.Position, monster.Position):F1} away at {monster.Position} (me {player.Position}), " +
                    $"line {(grid.IsLineClear(player.Position, monster.Position, MissileHalfWidth) ? "clear" : "blocked")}, in the way {InTheWay(player.Position, monster, others)?.Class.ToString() ?? "nothing"}, " +
                    $"close {string.Join("/", Enemies(player.Position, 3).Select(m => m.Class))}, mana {player.GetStat(StatId.Mana)}, right skill {player.RightSkill}, " +
                    $"resistances fire {Resistance(monster, StatId.FireResist)} cold {Resistance(monster, StatId.ColdResist)} lightning {Resistance(monster, StatId.LightningResist)}, type {monster.Type}.");
                castsWithoutDamage = 0;
                // Another spot with a clear shot (not this one), else a few steps closer.
                var here = player.Position;
                var elsewhere = grid.FindPathTo(here, p =>
                    Distance(p, here) >= 3 && Distance(p, monster.Position) is var d && d >= 4 && d <= CastRange - 2
                    && grid.IsLineClear(p, monster.Position, MissileHalfWidth) && InTheWay(p, monster, others) is null, maxLength: 12);
                Step = $"fighting {name} {id.Value} (casts not hurting)";
                MoveTo(elsewhere is { Count: > 1 } ? elsewhere[^1] : closer[Math.Min(4, closer.Count - 2)]);
                continue;
            }

            // Past Normal, no skill that hurts it and others about: not with the staff among them (a pack of fire immune
            // Burning Dead Mages, one fought with the staff for 11 s while the rest shot lightning: 65% to dead in one
            // read, Radament's sewers in Nightmare). Left alone, the fight goes on with the others.
            if (_act?.Difficulty is Difficulty.Nightmare or Difficulty.Hell && Combat.Melees(this, player, monster)
                && Enemies(player.Position, 15).Count(m => m.Id != monster.Id) >= 2)
            {
                Log($"{name} {id.Value}: no skill of hers hurts it (mana {player.GetStat(StatId.Mana)}), and {Enemies(player.Position, 15).Count(m => m.Id != monster.Id)} others about: not with the staff, left alone.");
                outcome = "gave up";
                break;
            }

            firstCast ??= (DateTime.UtcNow - started).TotalMilliseconds;
            Step = $"fighting {name} {id.Value}";
            Combat.Attack(this, player, monster);
            attacks++;
            castsWithoutDamage++;
            movesWithoutAttack = 0;
        }

        var endLife = reader.ReadMonsters().FirstOrDefault(m => m.Id == id)?.LifePercent ?? 0;
        if (outcome is "gave up" or "no shot")
        {
            _givenUp[id] = DateTime.UtcNow.AddMinutes(1);
            Screenshot($"gave up on {name}");
            if (first is not null && endLife >= (startLife ?? 100))
            {
                var key = (Player().Area, first.Class);
                _unhurtGiveUps[key] = _unhurtGiveUps.GetValueOrDefault(key) + 1;
                if (_unhurtGiveUps[key] == 3)
                    Log($"{name}: given up on unhurt three times in {key.Item1}: left alone here until one is killed.");
            }
        }
        // (One of the kind killed: it can be hit here after all.)
        if (outcome == "killed" && first is not null)
        {
            _unhurtGiveUps.Remove((Player().Area, first.Class));
        }
        if (notable)
            Proof($"{name} {outcome}");
        Log($"{name} {id.Value}: {outcome} after {(DateTime.UtcNow - started).TotalSeconds:F1} s, {attacks} attacks"
            + (firstCast is { } firstMs ? $" (the first {firstMs:F0} ms in, the loop {loopStarts:F0})" : "")
            + ((Combat as ClassCombat)?.Selected is { } used ? $" with {used}" : "") + ", " +
            $"mana {startMana} -> {Player().GetStat(StatId.Mana)}, its life {startLife}% -> {(outcome == "killed" ? 0 : endLife)}%."
            // (A river stalker's modes, to tell when it hides under water.)
            + (first?.Class is MonsterId.RiverStalkerLimb or MonsterId.RiverStalkerHead ? $" Modes seen: {string.Join(", ", _modesSeen)}." : ""));
    }

    // When a big blow was last logged.
    private DateTime _bigBlowLogged = DateTime.MinValue;

    // The monsters (kind, rank, mods, mode, distance) and missiles within 12 of a spot, for finding out what hurt her.
    private string Surroundings(Point at) =>
        "near: " + string.Join("; ", Enemies(at, 12).Take(10).Select(m =>
            $"{m.Class} {m.Type} mods [{string.Join(",", m.Mods)}] mode {m.Mode} at {Distance(at, m.Position):F0}"))
        + "; missiles: " + string.Join(", ", reader.ReadMissiles().Where(m => Distance(at, m.Position) <= 12)
            .Select(m => $"{m.Name ?? m.Class.ToString()} ({m.Element}) at {Distance(at, m.Position):F0}")) + ".";

    // The target's animation modes seen during a fight, in order (a river stalker's).
    private readonly List<uint> _modesSeen = [];

    /// <summary>The skill's mana cost at her level of it (0 when unknown).</summary>
    public double ManaCostOf(MainPlayer player, SkillId skill) =>
        player.Skills.TryGetValue(skill, out var points) && data.Skills.Find(skill) is { } info ? info.ManaCost(Math.Max(1, (int)points.Level)) : 0;

    /// <summary>
    /// True when the player has the skill and the mana for it at its current level (mana is in whole points). A skill
    /// the player has at level 0 counts as level 1: a new Sorceress's Fire Bolt reads 0 and is cast. Teleport also
    /// leaves the mana for one Fire Ball and one Meteor (those she has): hops spent her mana, and she met Diablo at 2%.
    /// </summary>
    public bool CanCast(MainPlayer player, SkillId skill)
    {
        if (skill is SkillId.AttackSkill or SkillId.None)
            return true;
        if (!player.Skills.TryGetValue(skill, out var points))
            return false;
        var mana = player.GetStat(StatId.Mana) ?? 0;
        var reserve = skill == SkillId.Teleport ? ManaCostOf(player, SkillId.FireBall) + ManaCostOf(player, SkillId.Meteor) : 0;
        return data.Skills.Find(skill) is not { } info || mana >= info.ManaCost(Math.Max(1, (int)points.Level)) + reserve;
    }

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

    // The town each town NPC stands in (not Cain or Tyrael, who stand in several).
    private static readonly Dictionary<MonsterId, AreaId> NpcTowns = new[]
    {
        (AreaId.RogueEncampment, new[] { MonsterId.Akara, MonsterId.Kashya, MonsterId.Charsi, MonsterId.Gheed, MonsterId.Warriv }),
        (AreaId.LutGholein, [MonsterId.Fara, MonsterId.Drognan, MonsterId.Elzix, MonsterId.Lysander, MonsterId.Greiz, MonsterId.Jerhyn, MonsterId.Atma, MonsterId.Meshif, MonsterId.Warriv2]),
        (AreaId.KurastDocks, [MonsterId.Hratli, MonsterId.Ormus, MonsterId.Asheara, MonsterId.Alkor, MonsterId.Meshif2, MonsterId.Natalya]),
        (AreaId.PandemoniumFortress, [MonsterId.Jamella, MonsterId.Halbu]),
        (AreaId.Harrogath, [MonsterId.Larzuk, MonsterId.Malah, MonsterId.Drehya, MonsterId.QualKehk]),
    }.SelectMany(t => t.Item2.Select(n => (Npc: n, Town: t.Item1))).ToDictionary(t => t.Npc, t => t.Town);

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

    // The area the last town portal was opened in: the portal stays in town, a way back there.
    private AreaId? _portalArea;

    private (AreaId Area, DateTime At)? _lastRetreat;
    private readonly Dictionary<AreaId, DateTime> _avoided = [];

    /// <summary>True while an area is avoided (the character had to leave it twice in a row).</summary>
    public bool IsAvoided(AreaId area) => _avoided.TryGetValue(area, out var until) && DateTime.UtcNow < until;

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
            for (var look = 0; look < 4 && !reader.ReadObjects().Any(o => o.Class == ObjectId.TownPortal && Distance(Player().Position, o.Position) < 12); look++)
                Thread.Sleep(250);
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
    public int KeysCarried() =>
        reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory && i.Class == ItemId.Key)
            .Sum(i => i.GetStat(StatId.Quantity) ?? 1);

    /// <summary>The town portal scrolls carried: the Tome of Town Portal's charges and loose scrolls.</summary>
    public int TownPortals() =>
        reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory)
            .Sum(i => i.Class == ItemId.TomeOfTownPortal ? i.GetStat(StatId.Quantity) ?? 0 : i.Class == ItemId.ScrollOfTownPortal ? 1 : 0);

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
            Log($"To her town portal standing at {standing.Position} ({Distance(here.Position, standing.Position):F0} away).");
            if (Distance(here.Position, standing.Position) > 8)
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
                Thread.Sleep(300);
                InventoryPanel.Close(this);
                ClosePanels();
            }

            // The portal rises in front of the player within a second or so.
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline && !(opened = reader.ReadObjects().Any(o => o.Class == ObjectId.TownPortal && Distance(Player().Position, o.Position) < 8)))
            {
                DrinkIfNeeded(Player()); // the blows go on while the portal rises
                Thread.Sleep(150);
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
                    Thread.Sleep(100);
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
            if (reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal && Distance(me.Position, o.Position) < reach
                        && (o.Owner.Length == 0 || o.Owner == me.Name))
                    .MinBy(o => Distance(me.Position, o.Position)) is not { } portal)
                return false;
            if (modes.Count == 0 || modes[^1] != portal.Mode)
                modes.Add(portal.Mode);
            DrinkIfNeeded(me);
            // Still rising (mode 1): a click now is lost; clicked the moment it is open (mode 2).
            if (portal.Mode == 1)
            {
                Thread.Sleep(50);
                continue;
            }

            // Clicked twice and no nearer (monsters between her and it, or round her): they are fought off first, and
            // the portal gets more time (up to 20 s in all).
            var distance = Distance(me.Position, portal.Position);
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
                Thread.Sleep(50);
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
        reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal && o.Owner == player.Name && Distance(player.Position, o.Position) <= reach)
            .MinBy(o => Distance(player.Position, o.Position));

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
            Thread.Sleep(300);
            InventoryPanel.Close(this);
            ClosePanels();
        }

        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && OwnPortalHere(Player(), 12) is null)
            Thread.Sleep(100);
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
        bool Safe(Point p) => threats.All(m => Distance(p, m.Position) >= (bosses.Any(b => b.Id == m.Id) ? keep : 8)) && !InFire(p, fire);
        var to = grid.FindPathTo(player.Position, p => Safe(p) && Distance(p, player.Position) <= 24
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
        Log($"Out of the portal beside {(bosses.Count > 0 ? $"{bosses[0].Class} ({Distance(player.Position, bosses[0].Position):0.#} away)" : $"{pack.Count} monsters")}: {(teleported ? "teleported" : "walked")} clear to {to[^1]}.");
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
            if (reader.ReadObjects().Any(o => o.Class == ObjectId.TownPortal && Distance(me.Position, o.Position) < 8))
            {
                Log($"Town portal open {(DateTime.UtcNow - started).TotalMilliseconds:F0} ms after the first key.");
                return true;
            }

            DrinkIfNeeded(me);
            if (!cast && Charges() < before)
                cast = true;
            if (cast)
            {
                Thread.Sleep(40);
                continue;
            }

            if (me.RightSkill != SkillId.TomeOfTownPortal)
            {
                input.PressKey(key);
                Thread.Sleep(20);
                continue;
            }

            Aim(me.Position, me.Position, aimHeight: 0);
            input.RightClick();
            Thread.Sleep(40);
        }

        Log($"Town portal: none opened from the skill key in 4 s (cast {cast}).");
        return false;
    }

    // Waits for the loading screen between areas to go.
    internal void WaitWhileLoading()
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        Thread.Sleep(300);
        while (DateTime.UtcNow < deadline && reader.ReadMenus().LoadingScreen)
            Thread.Sleep(200);
    }

    /// <summary>The worn items' lowest durability, as a share of their maximum (1 when nothing wears out).</summary>
    public double LowestDurability() =>
        reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Equipped && i.IsBroken) ? 0 :
        reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped && i.GetStat(StatId.Durability) is not null)
            // (An item whose durability does not read is not counted as broken: heavy gloves read "/8", and the smith
            // then has nothing to repair.)
            .Select(i => (Now: i.GetStat(StatId.Durability) ?? 0, Max: i.GetStat(StatId.MaxDurability) ?? 0))
            .Where(d => d.Max > 0).Select(d => (double)d.Now / d.Max).DefaultIfEmpty(1).Min();

    /// <summary>Logs a failure with a screenshot of it (in the trail when one runs), so it can be seen what went wrong.</summary>
    public void Failure(string message)
    {
        Log(message);
        if (TrailFolder is null)
            Screenshot(message);
        else
            Proof(message);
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

    /// <summary>True when the player carries an item of the class (inventory, belt or cursor).</summary>
    public bool HasItem(ItemId item) =>
        reader.ReadInventory().Items.Any(i => i.Class == item && i.Location is ItemLocation.Inventory or ItemLocation.Cursor or ItemLocation.Equipped);

    /// <summary>
    /// The curses that multiply the damage she takes: Lower Resist (resistances down, below zero), Amplify Damage
    /// (physical damage doubled), Decrepify (half as fast, more damage taken). Act 4's Oblivion Knights cast them; seen on
    /// her 24 times in the runs of 2026-12-01 (Weaken and Life Tap too, which do not hurt a caster).
    /// </summary>
    // When the dangerous curse on her now first showed (MinValue: none on her).
    private DateTime _cursedSince = DateTime.MinValue;

    private static readonly HashSet<StateId> DangerousCurses = [StateId.LowerResist, StateId.AmplifyDamage, StateId.Decrepify];

    // ---- Picking up ----

    private readonly HashSet<UnitId> _unreachableItems = [];
    private readonly Dictionary<UnitId, int> _pickTries = [];

    // What the bot picks up: supplies, items worth selling or wearing (ItemRules), quest items; what does not fit in
    // the inventory is left (gold and potions need no room: gold is counted, potions go to the belt first).
    private bool IsWanted(Item item, MainPlayer player, Inventory inventory)
    {
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var mercenary = reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary);
        var mercenaryWears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        if (!Items.IsWorthPickingUp(item, player, equipped, inventory.Gold + inventory.StashGold.Sum(), mercenary, mercenaryWears))
            return false;
        if (item.Class == ItemId.Gold)
            return true;
        // (Gold farming: plain weapons and armour too, they sell.)
        if (NoPotions && item.Quality is ItemQuality.Normal or ItemQuality.Superior && Items.SlotOf(item) != Slot.None
            && TownChores.FitsKeepingReserve(inventory.Items, item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1))
            return true;
        if (ItemRules.IsLooseScroll(item, inventory.Items.Where(i => i.Location == ItemLocation.Inventory), full: true))
            return false;
        // Always a free 2 by 4 block left for a really big item; only such an item (2 by 3 or more) may take it (the
        // next town visit makes it again, see TownChores.KeepReserve).
        int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
        // (A small one, 2 cells or fewer, such as a charm: also when the block is already gone; it would not have been
        // free for the next big item anyway. A small charm with 8 cells free sent her to town mid-Countess.)
        var fits = TownChores.FitsKeepingReserve(inventory.Items, width, height)
                   || (width * height >= 6 && TownChores.Fits(inventory.Items, width, height))
                   || (width * height <= 2 && !TownChores.HasReserve(inventory.Items)
                       && TownChores.Fits(inventory.Items, width, height));
        if (item.IsPotion)
        {
            // Into the belt when it has room; else into the inventory only up to a reserve, and only where it fits.
            var beltRoom = inventory.Belt.Rows * 4 - inventory.Belt.Items.Count;
            var carried = inventory.Items.Count(i => i.Location == ItemLocation.Inventory && i.IsPotion);
            // A potion picked up goes into the belt by itself: into a column of its kind with room, else into an empty
            // column. One is left lying when it would take a column beyond its kind's in the layout (Shop.BeltLayout):
            // a belt all mana left nothing to heal with at the Countess, and a belt all healing left the mana potions
            // in the inventory, none bought, the Chaos Sanctuary fought at 0 to 10% mana.
            var kind = PotionType.Healing;
            if (item.IsManaPotion)
                kind = PotionType.Mana;
            if (!item.IsRejuvenationPotion)
            {
                var belt = inventory.Belt;
                var columns = Enumerable.Range(0, 4).Select(c => belt.Items.Where(i => i.Position.X % 4 == c).ToList()).ToList();
                var ofKind = columns.Where(column => column.Count > 0 && Shop.FitsColumn(column[0], kind)).ToList();
                var roomInKind = ofKind.Any(column => column.Count < belt.Rows);
                var emptyColumn = columns.Any(column => column.Count == 0);
                if (!roomInKind && emptyColumn && ofKind.Count >= Shop.BeltLayout(this).Count(t => t == kind))
                    return false;
            }

            return (beltRoom > 0 && inventory.Belt.Items.Any(b => b.Class == item.Class))
                   || (fits && !NoPotions && carried < PotionReserve
                       && TownChores.FreeCellsOf(inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList()) > Shop.LootRoom);
        }

        // A valuable item that fits only into the 2 by 4 block kept free: taken (the next town visit makes the block
        // again). A trip to town to sell only once the inventory is really full.
        var valuable = item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique;
        if (!fits && valuable && TownChores.Fits(inventory.Items, width, height))
            return true;

        // A valuable item with no room for it: to town to sell (by town portal), once in a while.
        if (!fits && valuable
            && !_retreating && (DateTime.UtcNow > _nextSellingTrip || NoPotions) && TownPortals() > 0)
        {
            _nextSellingTrip = DateTime.UtcNow.AddMinutes(5);
            // To town to sell and straight back through the portal, picking up on where she was (the old way, a town
            // errand, began the quest over: the waypoint, the level explored again from its first room).
            if (SellingTrip($"No room for the {item.Quality} {item.Class}"))
                return TownChores.FitsKeepingReserve(reader.ReadInventory().Items, width, height)
                       || (width * height <= 2 && TownChores.Fits(reader.ReadInventory().Items, width, height));
            throw new NeedTown($"No room for the {item.Quality} {item.Class}: to town to sell.");
        }

        return fits;
    }

    // Potions carried in the inventory besides the belt, at most.
    private const int PotionReserve = 11;
    private DateTime _nextSellingTrip = DateTime.MinValue;

    /// <summary>
    /// By town portal to town, the loot sold (see <see cref="TownChores.SellingVisit"/>), and back through the same
    /// portal. True when she is back where she was; false when she did not get to town (nothing changed). Stuck in town
    /// (the portal back failed): a town errand, so the quest goes on from town.
    /// </summary>
    private bool SellingTrip(string why)
    {
        var area = Player().Area;
        Log($"{why}: to town to sell, and back by the portal.");
        if (area == Town || !TownPortalHome($"{why}: to sell"))
            return false;
        new TownChores(this, new GameUi(this), Items).SellingVisit();
        if (!TakePortalBack(area))
            throw new NeedTown($"{why}: sold, but the portal back to {area} did not take her.");
        Log($"Back in {area} after selling: picking up on.");
        return true;
    }
    private DateTime _lastFleeToTown = DateTime.MinValue;

    /// <summary>Quest items the bot picks up too (the Scroll of Inifuss, the Horadric Malus...).</summary>
    public HashSet<ItemId> QuestItems { get; } = [];

    /// <summary>
    /// Walks to the quest items lying on the ground in sight (a Horadric Staff dropped for want of room) and picks them
    /// up: a quest item left lying is lost with the game.
    /// </summary>
    public void RecoverQuestItems()
    {
        var lying = reader.ReadInventory().Items
            .Where(i => i.Location == ItemLocation.Ground && i.IsQuestItem && !_unreachableItems.Contains(i.Id))
            .OrderBy(i => Distance(Player().Position, i.Position))
            .ToList();
        foreach (var item in lying.Take(3))
        {
            Log($"The {item.Class} lies at {item.Position}: picking it up.");
            QuestItems.Add(item.Class);
            if (Distance(Player().Position, item.Position) > 3)
                WalkTo(GridHere(), item.Position, arriveWithin: 2, fight: false);
            PickUpNearby(6);
        }
    }

    /// <summary>Picks up the potions, gold and quest items on the ground within <paramref name="range"/>, nearest first.</summary>
    public void PickUpNearby(int range = 15)
    {
        // (Gold farming: wider, Fire Ball kills at 20 and more, and their drops were left lying as she walked on.)
        range = Math.Max(range, PickupReach);
        for (var picked = 0; picked < 12; picked++)
        {
            var player = Player();
            // Not with monsters close (they stand over the items, and pick ups neither fight nor drink): the fight first,
            // the items after it.
            DrinkIfNeeded(player);
            if (!_retreating && Enemies(player.Position, 10).Any(m => !IsImmune(player, m)))
                return;
            var inventory = reader.ReadInventory();
            var item = inventory.Items
                .Where(i => i.Location == ItemLocation.Ground && !_unreachableItems.Contains(i.Id) && Distance(player.Position, i.Position) <= range)
                .Where(i => QuestItems.Contains(i.Class) || IsWanted(i, player, inventory))
                // Quest items first (loot picked up before Khalim's Flail took its room).
                .OrderBy(i => QuestItems.Contains(i.Class) || i.IsQuestItem ? 0 : 1)
                .ThenBy(i => Distance(player.Position, i.Position))
                .FirstOrDefault();
            if (item is null)
                return;

            var step = Step;
            if (Distance(player.Position, item.Position) > 3)
                WalkTo(GridHere(), item.Position, arriveWithin: 2, fight: false);
            Step = $"{step} (picking up {item.Class})";
            if (QuestItems.Contains(item.Class) || item.IsQuestItem)
                MakeRoomFor(item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1, dropKept: item.IsQuestItem);

            // The item clicked through the game's memory (see ClickTargets).
            var clicked = Clicks.Click("Item", UnitType.Item, item.Id, item.Position, null, (0, -5));

            // Gold is small and not always reported under the cursor: a plain low click on it (a miss only walks a step).
            if (!clicked && item.Class == ItemId.Gold)
            {
                Aim(Player().Position, item.Position, 5);
                input.LeftClick();
                clicked = true;
            }

            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (clicked && DateTime.UtcNow < deadline && reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location == ItemLocation.Ground))
                Thread.Sleep(100);
            Step = step;
            if (!clicked || reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location == ItemLocation.Ground))
            {
                // Items lying on top of each other: the click can take the other one. Three tries, then leave it.
                _pickTries[item.Id] = _pickTries.GetValueOrDefault(item.Id) + 1;
                if (clicked && _pickTries[item.Id] < 3)
                    continue;
                // (A quest item is tried again on the next pick up, never given up on.)
                if (!QuestItems.Contains(item.Class) && !item.IsQuestItem)
                    _unreachableItems.Add(item.Id);
                else
                {
                    _pickTries.Remove(item.Id);
                    Failure($"Could not pick up {item.Class} at {item.Position}; trying again later.");
                    return;
                }
                Failure($"Could not pick up {item.Class} at {item.Position} ({(clicked ? "clicked, but it stayed" : "never under the cursor")}).");
            }
            else
                Log($"Picked up {(item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique ? item.Quality + " " : "")}{item.Class}.");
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
        var target = reader.ReadObjects()
            .Where(o => o.IsSelectable && !_usedObjects.Contains(o.Id)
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
        // Gold farming drinks the cheap potions it bought too; with none left in the belt it leaves to heal instead.
        if (NoPotions && reader.ReadInventory().Belt is var farmBelt
            && farmBelt.FindPotion(PotionType.Healing) is null && farmBelt.FindPotion(PotionType.Rejuvenation) is null)
        {
            FleeWithoutPotions(player);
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
        if ((_retreating && (life < leaveBelow || fallingFast && life < 60)) && !Healers.ContainsKey(player.Area) && Enemies(player.Position, 15).Any()
            && Rejuvenate(fallingFast ? "falling fast on the way to town" : "instead of leaving the game on the way to town"))
            return;
        if (_retreating && life < leaveBelow && !Healers.ContainsKey(player.Area) && Enemies(player.Position, 15).Any())
            throw new LowLife($"Life is at {life}% on the way to town.");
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
            throw new NeedTown($"Life is at {life}% with a boss near; to town through her standing portal.");
        if (!_retreating && !Healers.ContainsKey(player.Area) && Enemies(player.Position, 15).ToList() is { Count: > 0 } about)
        {
            var crowd = about.Count(m => Distance(player.Position, m.Position) <= 10) >= 5;
            var bossClose = about.Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Champion && Distance(player.Position, m.Position) <= 5);
            // Dry: no healing potion in the belt, and fewer than two in the inventory to drink from.
            var beltDry = belt.FindPotion(PotionType.Healing) is null && belt.FindPotion(PotionType.Rejuvenation) is null
                && reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Inventory && (i.IsHealingPotion || i.IsRejuvenationPotion)) < 2;
            // Cursed with one that multiplies what she takes (Amplify Damage, Decrepify, Lower Resist) and a monster
            // close: 20 more (a cursed unique Afflicted took her from 55% to 1% in a second in Nightmare's Catacombs).
            var cursedClose = player.States.Any(DangerousCurses.Contains) && about.Any(m => Distance(player.Position, m.Position) <= 10);
            var leaveAt = LeaveBelow + (cursedClose ? 20 : 0);
            if (life < leaveAt && Rejuvenate($"{about.Count} monsters about, instead of leaving"))
                return;
            if (life < leaveAt)
            {
                // Her portal standing in a boss's level: into it (the boss stays hurt), not out of the game (he heals).
                // Only with her own portal a few steps off: a new one takes two seconds to open, too long this low (at
                // 24% among nine in Andariel's level, she was at 3% before it stood).
                if (HitAndRun.Contains(player.Area) && OwnPortalHere(player, 15) is not null)
                    throw new NeedTown($"Life is at {life}% with {about.Count} monsters about; to town through a portal (the boss stays hurt).");
                throw new LowLife($"Life is at {life}% with {about.Count} monsters about{(cursedClose ? ", cursed" : "")}{(bossClose ? ", a boss close" : "")}{(beltDry ? ", the belt dry" : "")}.");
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
                    throw new NeedTown($"Life is falling fast: {life}% with {about.Count} monsters about; to town to heal.");
                }

                throw new LowLife($"Life is falling fast: {life}% with {about.Count} monsters about.");
            }
        }

        // One potion a second at most (the leaving above is checked every time). None in town: the healer heals.
        if (DateTime.UtcNow - _lastPotion < TimeSpan.FromSeconds(1) || Healers.ContainsKey(player.Area))
            return;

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
            return;
        if (need == PotionType.Healing)
            (_lastHealing, _lifeAtHealing) = (DateTime.UtcNow, life);
        else if (need == PotionType.Mana)
            _lastMana = DateTime.UtcNow;
        // Out of mana with nothing to drink for it: a caster cannot fight. With no monster near, mana comes back on its
        // own (wait for it); with monsters within 10 subtiles, back to town (the healer restores mana).
        if (need == PotionType.Mana && belt.FindPotion(PotionType.Mana) is null && belt.FindPotion(PotionType.Rejuvenation) is null
            && mana < 5 && !_retreating && !Healers.ContainsKey(player.Area) && player.Class == CharacterClass.Sorceress
            // (One in the inventory is drunk below instead.)
            && !reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Inventory && (i.IsManaPotion || i.IsRejuvenationPotion)))
        {
            // Life still good: through a town portal (the level's progress kept, the portal back to it); else out.
            if (Enemies(player.Position, 20).Any())
                throw life >= 60 && TownPortals() > 0
                    ? new NeedTown($"Mana is at {mana}% with monsters near, and no mana potion is left: to town for more.")
                    : new LowLife($"Mana is at {mana}% with monsters near, and the belt has no mana potion left.");
            // Not while she is being hit, nor with a monster within 20: Death Maulers reach further than 10, and she stood
            // in this wait 24 s among them, 55% to dead, no potion drunk.
            var deadline = DateTime.UtcNow.AddSeconds(25);
            Log($"Mana is at {mana}% and no mana potion is left: waiting for it to come back.");
            while (DateTime.UtcNow < deadline && Player() is var now && (now.ManaPercent ?? 100) < 50
                   && (now.LifePercent ?? 100) >= life && !Enemies(now.Position, 20).Any())
                Thread.Sleep(250);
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
        if (potion is null && (InventoryPanel.Drink(this, Ui, need.Value) || (healingInstead && InventoryPanel.Drink(this, Ui, PotionType.Healing))))
        {
            Log($"Life {life}%, mana {mana}%: drinking a {need} potion from the inventory.");
            _lastPotion = DateTime.UtcNow;
            return;
        }

        // No mana potion left at all: a caster at under 15% cannot fight, so a rejuvenation (it fills mana too).
        if (potion is null && need == PotionType.Mana && mana < 15 && Rejuvenate("no mana potion left"))
            return;
        if (potion is null)
        {
            // In town there is nothing to flee: the healer is the way out.
            if (life < LeaveBelow && !_retreating && !Healers.ContainsKey(player.Area))
                throw new LowLife($"Life is at {life}% and the belt has no healing potion left.");
            return;
        }

        Log($"Life {life}%, mana {mana}%: drinking from belt column {potion.Position.X + 1}.");
        Press(Keys.UseBelt[potion.Position.X]);
        _lastPotion = DateTime.UtcNow;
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

            Thread.Sleep(300);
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

    /// <summary>The levels where the act bosses wait.</summary>
    public static readonly HashSet<AreaId> BossLairs = [AreaId.CatacombsLevel4, AreaId.DurielsLair, AreaId.DuranceOfHateLevel3,
        AreaId.ChaosSanctuary, AreaId.ThroneOfDestruction, AreaId.WorldstoneChamber];

    /// <summary>
    /// The levels fought hit and run from her own standing portal (out through it when life runs low, back with the
    /// foes still hurt, since a level with no player in it stands still): the act bosses' lairs, and Travincal, where
    /// the High Council's fire killed her three times in a row at level 28.
    /// </summary>
    public static readonly HashSet<AreaId> HitAndRun = [.. BossLairs, AreaId.Travincal];

    /// <summary>The act bosses, whose fights the rejuvenation potions are kept for.</summary>
    public static readonly HashSet<MonsterId> ActBosses = [MonsterId.Andariel, MonsterId.Duriel, MonsterId.Mephisto, MonsterId.Diablo, MonsterId.BaalCrab];

    // The healer of each act's town: talking to them heals.
    internal static readonly Dictionary<AreaId, MonsterId> Healers = new()
    {
        [AreaId.RogueEncampment] = MonsterId.Akara,
        [AreaId.LutGholein] = MonsterId.Fara,
        [AreaId.KurastDocks] = MonsterId.Ormus,
        [AreaId.PandemoniumFortress] = MonsterId.Jamella,
        [AreaId.Harrogath] = MonsterId.Malah,
    };

    /// <summary>The act's town.</summary>
    public AreaId Town => Act.Levels.First(l => Healers.ContainsKey(l.Id)).Id;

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

    /// <summary>Runs back to the act's town without fighting (low life and nothing to drink), and heals there.</summary>
    /// <summary>
    /// Waits to be in <paramref name="area"/>, skipping an act's closing cinematic on the way (Space every 3 seconds
    /// while no menu is open: Space only closes panels in the game, Escape would open its menu). The Hell Gate's played
    /// four minutes while the bot tried to walk on.
    /// </summary>
    public bool WaitThroughCinematic(AreaId area, int seconds = 300, Func<bool>? done = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        var nextSkip = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            if (reader.ReadMainPlayer()?.Area == area || done?.Invoke() == true)
                return true;
            if (DateTime.UtcNow >= nextSkip && !reader.ReadMenus().NpcInteract && !reader.ReadMenus().LoadingScreen)
            {
                input.PressKey(0x20);
                nextSkip = DateTime.UtcNow.AddSeconds(3);
            }

            Thread.Sleep(200);
        }

        return reader.ReadMainPlayer()?.Area == area;
    }

    /// <summary>Times a part of the bot's work; logs it when it took over 100 ms (where the character idles).</summary>
    private readonly struct Timed(string what) : IDisposable
    {
        private readonly long _start = System.Diagnostics.Stopwatch.GetTimestamp();

        public void Dispose()
        {
            var ms = System.Diagnostics.Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
            if (ms > 100)
                Log($"Slow: {what} took {ms:F0} ms.");
        }
    }

    // A teleport, its time added up: the cast (one that moved her), the casts that did not, and the gap since the last
    // one ended (what the walk did between the hops).
    // The time from arriving in an area to her first move there (a walk step or a teleport), logged once an area.
    private void NoteFirstMove(AreaId area, string how)
    {
        if (_arrivedAt is not { } arrived)
            return;
        Log($"Moving ({how}) {(DateTime.UtcNow - arrived).TotalSeconds:F1} s after arriving in {area}.");
        _arrivedAt = null;
    }

    private bool TimedTeleport(Point to, ref double ms, bool raw = false)
    {
        NoteFirstMove(Player().Area, "teleporting");
        // Not within the last cast's animation (13 frames at 0% cast rate, about half a second): a cast then is lost,
        // the hop counted failed after 0.8 s, and a walk step taken (2 to 3.6 s between hops).
        var ready = _lastCastStart.AddMilliseconds(CastMs);
        if (DateTime.UtcNow < ready)
            Thread.Sleep(ready - DateTime.UtcNow);
        var start = DateTime.UtcNow;
        if (_lastHopEnd is { } end && start - end < TimeSpan.FromSeconds(10))
            _hopGapMs += (start - end).TotalMilliseconds;
        var moved = TeleportTo(to, quick: true, raw: raw);
        var took = (DateTime.UtcNow - start).TotalMilliseconds;
        if (moved)
        {
            ms += took;
            _lastHopEnd = DateTime.UtcNow;
        }
        else
        {
            _failedHopMs += took;
            _failedHops++;
        }

        return moved;
    }

    private DateTime? _lastHopEnd;
    private DateTime _lastCastStart = DateTime.MinValue;
    private const int CastMs = 550;
    private double _hopGapMs, _failedHopMs;
    private int _failedHops;

    // A monster she would fight now in range with a clear line (what ends a walk step early); or one coming at her
    // along the way ahead, from further.
    private bool MonsterToFight()
    {
        var me = Player();
        var grid = _grid;
        return Enemies(me.Position, FightRange).Any(m => !IsImmune(me, m) && (!_travelling || GivesExperience(me, m))
            && (grid is null || grid.IsLineClear(me.Position, m.Position, MissileHalfWidth)))
            || Oncoming(me.Position, _walkTarget, _walkPath).Any(m => !IsImmune(me, m) && !GivenUp(m.Id) && !Hopeless(me, m));
    }

    // How far a monster coming at her along the way is fought from, in subtiles (further than FightRange).
    private const int OncomingRange = 25;

    private Point _walkTarget;
    private IReadOnlyList<Point>? _walkPath;

    // Where each monster near her was seen last, for telling which come at her.
    private readonly Dictionary<UnitId, (Point At, DateTime When)> _lastSeenAt = [];

    /// <summary>
    /// The monsters within <see cref="OncomingRange"/> ahead of her on the way to <paramref name="target"/> (within 45°
    /// of where the path leads 10 steps on, or within 5 of the path's next 40 points) that are coming at her (moved a
    /// subtile or more towards her since last seen, in the last 3 s), or ahead and already within 12.
    /// </summary>
    private List<Monster> Oncoming(Point me, Point target, IReadOnlyList<Point>? path)
    {
        var now = DateTime.UtcNow;
        var ahead = path is { Count: > 0 } ? path[Math.Min(10, path.Count - 1)] : target;
        double ax = ahead.X - me.X, ay = ahead.Y - me.Y;
        var aheadLength = Math.Sqrt(ax * ax + ay * ay);
        var next = path?.Take(40).ToList() ?? [];
        var found = new List<Monster>();
        foreach (var m in Enemies(me, OncomingRange))
        {
            double mx = m.Position.X - me.X, my = m.Position.Y - me.Y;
            var distance = Math.Sqrt(mx * mx + my * my);
            var inFront = (aheadLength >= 1 && distance >= 1 && (mx * ax + my * ay) / (distance * aheadLength) >= Math.Cos(Math.PI / 4))
                          || next.Any(p => Distance(p, m.Position) <= 5);
            var coming = _lastSeenAt.TryGetValue(m.Id, out var was) && now - was.When < TimeSpan.FromSeconds(3)
                         && Distance(was.At, m.Position) >= 1
                         && (m.Position.X - was.At.X) * -mx + (m.Position.Y - was.At.Y) * -my > 0;
            if (!_lastSeenAt.TryGetValue(m.Id, out var last) || now - last.When > TimeSpan.FromSeconds(0.4))
                _lastSeenAt[m.Id] = (m.Position, now);
            if (inFront && (coming || distance <= 12))
                found.Add(m);
        }

        if (_lastSeenAt.Count > 300)
        {
            foreach (var old in _lastSeenAt.Where(kv => now - kv.Value.When > TimeSpan.FromSeconds(10)).Select(kv => kv.Key).ToList())
                _lastSeenAt.Remove(old);
        }

        return found;
    }

    // How far along the path a travelling teleport goes: 22 never moved her (beyond its reach on screen); the moat's 16 did.
    private const int TeleportHop = 18;

    // How far one Teleport reaches, measured (D2_TELERANGE, the Lost City): the cursor may be past the window's edges (she
    // landed 45 to 52 off, aimed so), but at 54 nothing; across the screen it stops at about 39 (dx - dy, 772 reference
    // pixels: further, she lands short); with the cursor over the bottom panel (from 82% of the window's height to its
    // bottom), she does not move. Kept within: 40 off, 34 across, and the panel's band with a margin.
    private const float TeleportReach = 40;
    private const int TeleportAcross = 34;

    private bool CanTeleportBy(int dx, int dy, double halfWidth)
    {
        var across = Math.Abs(dx - dy);
        if (across > TeleportAcross)
            return false;
        // In reference pixels (720 high) from her: a subtile is 19.8 across and 9.9 down.
        var down = (dx + dy) * 9.9;
        return !(down is >= 205 and <= 385 && across * 19.8 <= halfWidth + 30);
    }

    /// <summary>
    /// The next landing on the teleport path to <paramref name="target"/> (worked out again when she is not at one of
    /// its landings, or the target or level changed); null when there is none or it is close enough to walk.
    /// </summary>
    private Point? NextTeleport(MapGrid grid, Point target)
    {
        var me = Player();
        var at = me.Position;
        var next = -1;
        if (_teleportPath is { } plan && _teleportTarget == target && _teleportArea == me.Area)
        {
            if (Distance(at, _teleportFrom) <= 4)
                next = 0;
            else
                for (var i = plan.Count - 1; i >= 0 && next < 0; i--)
                    if (Distance(at, plan[i]) <= 4)
                        next = i + 1;
        }

        if (next < 0)
        {
            // (No way by teleport there: not looked for again for 10 s.)
            if (_noTeleportPath is { } none && none.Target == target && none.Area == me.Area && DateTime.UtcNow - none.At < TimeSpan.FromSeconds(10))
                return null;
            var (_, _, width, height) = window.ClientArea();
            var halfWidth = 360.0 * width / Math.Max(1, height);
            var area = me.Area;
            IReadOnlyList<Point>? found;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using (new Timed($"finding the teleport path to {target}"))
                found = grid.FindTeleportPath(at, target, TeleportReach, (dx, dy) => CanTeleportBy(dx, dy, halfWidth), p => !_badLandings.Contains((area, p)));
            if (found is null)
            {
                _noTeleportPath = (target, area, DateTime.UtcNow);
                Log($"No teleport path from {at} to {target} (looked for {watch.ElapsedMilliseconds} ms): walking.");
                return null;
            }

            (_teleportPath, _teleportTarget, _teleportArea, _teleportFrom) = (found, target, area, at);
            var walk = _walkPath?.Count ?? 0;
            Log($"Teleport path to {target}: {found.Count} hops ({string.Join(", ", found.Select(p => $"{p.X},{p.Y}"))}), "
                + $"{Distance(at, target):F0} off as the crow flies, the walk {walk} steps; found in {watch.ElapsedMilliseconds} ms.");
            next = 0;
        }

        var landings = _teleportPath!;
        if (next >= landings.Count)
            return null;
        (TeleportRoute, TeleportRouteAt) = ([at, .. landings.Skip(next)], DateTime.UtcNow);
        // What lies ahead is the teleport path now (monsters coming at her along it).
        _walkPath = MapGrid.Trace(at, landings.Skip(next).ToList());
        // The last hop a short one: walked.
        return next == landings.Count - 1 && Distance(at, landings[next]) < 8 ? null : landings[next];
    }

    private IReadOnlyList<Point>? _teleportPath;
    private Point _teleportTarget, _teleportFrom;
    private AreaId _teleportArea;
    private (Point Target, AreaId Area, DateTime At)? _noTeleportPath;
    private readonly HashSet<(AreaId, Point)> _badLandings = [];

    /// <summary>The teleport path she follows now (where she stands first, then each landing), for the overlay.</summary>
    public IReadOnlyList<Point> TeleportRoute { get; private set; } = [];

    /// <summary>When <see cref="TeleportRoute"/> was set.</summary>
    public DateTime TeleportRouteAt { get; private set; }

    // Teleporting along the way: a caster with Teleport and the mana for a cast, not fleeing, not in a town (where
    // no skill can be cast: thirteen casts on the way out of the Pandemonium Fortress, each then walked); travelling,
    // exploring and levelling alike. (Levelling teleported only with no monster within 20, and walked most of each
    // trip; what is within reach of a fight is fought before every hop all the same, and what a landing shows is
    // gone after next.)
    private bool TeleportTravel(MainPlayer me) =>
        // (As long as there is the mana for a cast: low mana is no reason to walk; it comes back on its own, no potion
        // drunk for teleporting.)
        !_retreating && !Healers.ContainsKey(me.Area) && CanCast(me, SkillId.Teleport);

    /// <summary>
    /// Goes to the spot as a traveller (by teleport where she can, past the packs; fighting only what hems her in), for
    /// a boss whose place the level gives.
    /// </summary>
    public void GoTo(Point target, int arriveWithin, Func<bool>? until = null)
    {
        var outer = _travelling;
        _travelling = true;
        try
        {
            WalkTo(GridHere(), target, arriveWithin, fight: true, until);
        }
        finally
        {
            _travelling = outer;
        }
    }

    /// <summary>Where the level places a monster of the class (a boss's preset), or null.</summary>
    public Point? PresetMonster(MonsterId monster)
    {
        var level = Act[Player().Area];
        return level.Presets.FirstOrDefault(p => p.Kind == PresetKind.Npc && p.ClassId == (int)monster) is { } preset && preset != default
            ? level.ToWorld(preset.Position)
            : null;
    }

    private DateTime _nextBrokenCheck = DateTime.MinValue;
    private readonly HashSet<UnitId> _brokenSentToTown = [];

    // Something she wears broke (it does nothing until repaired): to town for the smith, at most every two minutes.
    private void GoRepairWhenBroken(MainPlayer player)
    {
        if (DateTime.UtcNow < _nextBrokenCheck || _retreating || Healers.ContainsKey(player.Area) || TownPortals() == 0)
            return;
        _nextBrokenCheck = DateTime.UtcNow.AddSeconds(10);
        if (reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Equipped && i.IsBroken) is not { } broken)
            return;
        // (Once per item: a smith that would not repair it, then a trip for it every two minutes, out of Baal's waves
        // five times; the town visit wears another instead, or she goes on without it.)
        if (!_brokenSentToTown.Add(broken.Id))
            return;
        _nextBrokenCheck = DateTime.UtcNow.AddMinutes(2);
        throw new NeedTown($"Her {broken.Class} is broken: to town to repair it.");
    }

    /// <summary>
    /// Gold farming: no potion bought or drunk (they cost what the farming earns). Low life or mana sends her to town by
    /// portal instead (healed there for nothing); close to dying with monsters about, out of the game.
    /// </summary>
    public bool NoPotions { get; set; }

    // A new game was started for want of a route (once a run: it starts in town).
    private bool _newGameForRoute;

    /// <summary>The path walked last (for the overlay's trail) and when it was set.</summary>
    public IReadOnlyList<Point> Route { get; private set; } = [];
    public DateTime RouteAt { get; private set; }

    /// <summary>How far off a chest or shrine is gone to on the way (farther while gold farming: chests are loot).</summary>
    public int ObjectReach { get; set; } = 12;

    /// <summary>How far off a shrine is gone to (a detour for an experience shrine is worth it).</summary>
    public int ShrineReach { get; set; } = 30;

    /// <summary>How far off items are gone for on the way (wider while gold farming).</summary>
    public int PickupReach { get; set; } = 15;

    private void FleeWithoutPotions(MainPlayer player)
    {
        if (_retreating || Healers.ContainsKey(player.Area))
            return;
        var life = player.LifePercent ?? 100;
        var mana = player.ManaPercent ?? 100;
        if (life < LeaveBelow && Enemies(player.Position, 15).Any())
            throw new LowLife($"Life is at {life}% (no potions while gold farming).");
        if (life < 50 || mana < 10)
        {
            if (TownPortals() == 0)
                throw new LowLife($"Life {life}%, mana {mana}%, no potions while gold farming and no town portal.");
            throw new NeedTown($"Life {life}%, mana {mana}%: no potions while gold farming, to town to heal.");
        }
    }

    /// <summary>True after fleeing a hit-and-run fight: the next town visit only heals and refills, then back.</summary>
    public bool QuickReturn { get; set; }

    public void Retreat(string reason)
    {
        // A second retreat from the same area within three minutes: what is there is too much for now; the area is
        // avoided for a while, and its portal not taken back.
        var leaving = Player().Area;
        var twice = _lastRetreat is { } last && last.Area == leaving && DateTime.UtcNow - last.At < TimeSpan.FromMinutes(3);
        _lastRetreat = (leaving, DateTime.UtcNow);
        // (Not an act boss's level: going back and forth through a portal there is the way to wear the boss down.)
        if (twice && !Healers.ContainsKey(leaving) && !HitAndRun.Contains(leaving))
        {
            _avoided[leaving] = DateTime.UtcNow.AddMinutes(10);
            Log($"{leaving}: retreating from it twice in a row; avoiding it for ten minutes.");
        }

        _retreating = true;
        // Out of a hit-and-run fight to heal: a quick town visit, and straight back (a whole round of chores took 40 s).
        QuickReturn = HitAndRun.Contains(leaving);
        try
        {
            Log($"{reason} Leaving for town.");
            if (Player().Area != Town && TownPortalHome(reason.TrimEnd('.')))
            {
                Log("Back in town through a town portal.");
            }
            else
            {
                // No way home on foot (Tal Rasha's tomb, the Arcane Sanctuary): out of the game instead.
                if (Act.FindRoute(Player().Area, Town) is null)
                    throw new LowLife($"{reason} No town portal, and no way to town on foot from {Player().Area}.");
                Log($"{reason} Running back to town.");
                TravelTo(Town, fight: false);
            }
        }
        finally
        {
            _retreating = false;
        }

        HealInTown();
    }

    // ---- Calibration ----

    // How far above the feet each monster class is hovered (found once per class): a cast with the cursor on the monster
    // goes at it; one on the ground beside it goes where the cursor is.
    private readonly Dictionary<MonsterId, int> _aimHeights = [];
    private readonly Dictionary<MonsterId, int> _aimMisses = [];
    private static readonly int[] AimHeights = [55, 35, 75, 20];

    /// <summary>
    /// The height above its feet to aim at the monster: the one that puts it under the cursor (read back from the game,
    /// once per class); else low (15), so a missile at least flies along the ground at it. The one height for every
    /// class missed Act 4's Doom Knights and Gropers: the point above them was the ground behind, and Fire Balls flew
    /// past.
    /// </summary>
    public int AimHeightFor(Monster monster)
    {
        if (_aimHeights.TryGetValue(monster.Class, out var known))
            return known;
        var player = Player();
        foreach (var height in AimHeights)
        {
            var aim = Aim(player.Position, monster.Position, height);
            if (input.Peek(aim, reader.ReadHover) is { } hover && hover.Id == monster.Id)
            {
                _aimHeights[monster.Class] = height;
                if (height != window.AimHeight)
                    Log($"{monster.Class} is hovered {height} pixels above its feet.");
                return height;
            }
        }

        // Not found this time (it moved, it was dark): low for now, and looked for again (three times, then kept low).
        if ((_aimMisses[monster.Class] = _aimMisses.GetValueOrDefault(monster.Class) + 1) >= 1)
            _aimHeights[monster.Class] = 15;
        return 15;
    }

    /// <summary>
    /// Checks the screen mapping by putting the cursor on a nearby unit and reading back what is hovered, and finds how
    /// far above a unit's feet to aim (about 20 to 100 pixels at a height of 720 hover a unit).
    /// </summary>
    public void Calibrate()
    {
        var units = reader.ReadMonsters()
            .Where(m => Distance(Player().Position, m.Position) is > 2 and < 16)
            .OrderBy(m => Distance(Player().Position, m.Position))
            .Take(5)
            .ToList();
        foreach (var unit in units)
        {
            foreach (var height in new[] { 55, 40, 75, 25, 90 })
            {
                var player = Player();
                if (reader.ReadMonsters().FirstOrDefault(m => m.Id == unit.Id) is not { } now)
                    break;
                var aim = Aim(player.Position, now.Position, height);
                if (input.Peek(aim, reader.ReadHover) is { } hover && hover.Id == unit.Id)
                {
                    window.AimHeight = height;
                    Log($"Screen mapping checked on {unit.Class}: aiming {height} pixels above the feet.");
                    return;
                }
            }
        }

        // Moving or unlit monsters are often not hovered in time; the mapping was checked on town NPCs, so go on.
        window.AimHeight = 55;
        Log(units.Count == 0
            ? "No unit nearby to check the screen mapping with; aiming 55 pixels above the feet."
            : $"Warning: the cursor hovered none of {string.Join(", ", units.Select(u => u.Class))}; aiming 55 pixels above the feet.");
    }

    // ---- Input ----

    /// <summary>Aims the next click or key at <paramref name="target"/>, and returns where that is on screen.</summary>
    public (int X, int Y) Aim(Point player, Point target, int aimHeight)
    {
        var screen = window.ToScreen(player, target, aimHeight);
        if (!window.IsClickable(screen))
        {
            // Off screen or over the bottom panel: aim at the same direction, closer.
            var halfway = new Point((player.X + target.X) / 2, (player.Y + target.Y) / 2);
            if (halfway != target && halfway != player)
                return Aim(player, halfway, aimHeight);
        }

        input.AimAt(screen);
        return screen;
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
            Proof("the mercenary died");
        }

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

    public void Press(KeyBinding binding)
    {
        var key = KeyOf(binding) ?? throw new BotStopped("A key the bot needs (force move or a belt slot) is not bound.");
        input.PressKey(key);
    }

    /// <summary>The virtual key of a binding (its primary key, else its secondary), or null when it has none.</summary>
    public static int? KeyOf(KeyBinding binding)
    {
        foreach (var key in new[] { binding.Primary, binding.Secondary })
        {
            if (!key.IsNone && key.First is not (0 or 0xFF))
                return key.First;
        }

        return null;
    }

    public static IEnumerable<Point> Spiral(Point centre, int radius, int step)
    {
        yield return centre;
        for (var r = step; r <= radius; r += step)
        {
            for (var dx = -r; dx <= r; dx += step)
            {
                yield return new Point(centre.X + dx, centre.Y - r);
                yield return new Point(centre.X + dx, centre.Y + r);
            }

            for (var dy = -r + step; dy <= r - step; dy += step)
            {
                yield return new Point(centre.X - r, centre.Y + dy);
                yield return new Point(centre.X + r, centre.Y + dy);
            }
        }
    }

    public static double Distance(Point a, Point b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    public static void Log(string message)
    {
        _lastLog = DateTime.UtcNow;
        if (!message.StartsWith("Screenshot:", StringComparison.Ordinal))
            Overlay.Add(message);
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
    }

    private static DateTime _lastLog = DateTime.UtcNow;

    /// <summary>What the bot is doing now, for the watchdog (see <see cref="StartWatchdog"/>).</summary>
    public static string Step { get; set; } = "starting";

    // Why she does what she does now: reasons nested as the work goes (the quest, a town trip in it, a chore in that).
    private static readonly List<string> Reasons = [];

    /// <summary>Why she does what she does now: the innermost reason, and the outermost (the quest) when it is another.</summary>
    public static string Why
    {
        get
        {
            lock (Reasons)
                return Reasons.Count switch
                {
                    0 => "",
                    1 => Reasons[0],
                    _ => $"{Reasons[^1]}  ·  {Reasons[0]}",
                };
        }
    }

    /// <summary>A reason for what follows, until the returned scope is disposed (see <see cref="Why"/>).</summary>
    public static IDisposable Because(string why)
    {
        lock (Reasons)
            Reasons.Add(why);
        return new Reason(why);
    }

    private sealed class Reason(string why) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done)
                return;
            _done = true;
            lock (Reasons)
            {
                var at = Reasons.LastIndexOf(why);
                if (at >= 0)
                    Reasons.RemoveRange(at, Reasons.Count - at);
            }
        }
    }

    /// <summary>Inputs sent to the game so far, and when the last went (for the idle log: busy, or ignored).</summary>
    public static int InputCount;
    public static DateTime LastInputAt;

    /// <summary>
    /// Logs, with a screenshot, when nothing was logged for <paramref name="seconds"/>: the step the bot is in and the
    /// main thread's place, so a hang shows where it is.
    /// </summary>
    public void StartWatchdog(int seconds = 45)
    {
        Point? lastPosition = null;
        _watchdog = new Timer(_ =>
        {
            // A long quiet walk is not a hang: only standing still with nothing logged is.
            var position = reader.ReadMainPlayer()?.Position;
            var moved = position is { } p && lastPosition is { } q && Distance(p, q) > 3;
            lastPosition = position;
            if (moved || DateTime.UtcNow - _lastLog < TimeSpan.FromSeconds(seconds))
                return;
            // (Nor is a new game's loading screen, or the menus before it: the game takes over a minute to make one.)
            if (position is null || reader.ReadMenus().LoadingScreen)
            {
                _lastLog = DateTime.UtcNow;
                return;
            }

            Failure($"Watchdog: nothing logged and no move for {seconds} s; the step is: {Step}.");
        }, null, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(seconds));
    }

    private Timer? _watchdog;

    /// <summary>Where in the walk or the potion checks the bot is (for the hang probe: the step alone did not say).</summary>
    public static string Where { get; set; } = "";

    /// <summary>
    /// Logs where the bot is when no input went out for 5 s with monsters within 12, out of town: she stood 24 s among
    /// Death Maulers in the Bloody Foothills, 55% to dead, no potion drunk and nothing logged.
    /// </summary>
    public void StartHangProbe()
    {
        var thread = new Thread(() =>
        {
            var (count, since, logged) = (InputCount, DateTime.UtcNow, false);
            AreaId? lastArea = null;
            while (true)
            {
                Thread.Sleep(500);
                try
                {
                    // (A loading screen or a new area is no hang: it waited 8 s through a portal's load.)
                    var area = reader.ReadMainPlayer()?.Area;
                    if (InputCount != count || area != lastArea || reader.ReadMenus().LoadingScreen)
                    {
                        lastArea = area;
                        (count, since, logged) = (InputCount, DateTime.UtcNow, false);
                        continue;
                    }
                    if (logged || DateTime.UtcNow - since < TimeSpan.FromSeconds(5) || reader.ReadMainPlayer() is not { } me
                        || me.Area.IsTown() || !Enemies(me.Position, 12).Any())
                        continue;
                    logged = true;
                    Log($"Hang probe: no input for {(DateTime.UtcNow - since).TotalSeconds:F0} s with {Enemies(me.Position, 12).Count()} monsters within 12 (life {me.LifePercent}%); where: {Where}; the step: {Step}.");
                    Screenshot("hang probe");
                }
                catch (Exception e)
                {
                    Log($"Hang probe: {e.Message}");
                }
            }
        }) { IsBackground = true, Name = "hang probe" };
        thread.Start();
    }

    /// <summary>
    /// Logs every stretch of more than 100 ms in which she stands doing nothing (neutral: not walking, casting or hit)
    /// once it ends, with how long and the steps the bot was in meanwhile: where the bot keeps her waiting.
    /// </summary>
    public void StartIdleLog()
    {
        var thread = new Thread(() =>
        {
            DateTime? since = null;
            var inTown = false;
            var areaAtStart = default(AreaId);
            var steps = new List<string>();
            var inputsAtStart = 0;
            while (true)
            {
                Thread.Sleep(50);
                MainPlayer? player;
                try
                {
                    player = reader.ReadMainPlayer();
                }
                catch (Exception)
                {
                    continue;
                }

                if (player is { IsIdle: true })
                {
                    if (since is null)
                        (since, inTown, areaAtStart, inputsAtStart) = (DateTime.UtcNow, player.Area.IsTown(), player.Area, InputCount);
                    var step = Step;
                    if (steps.Count == 0 || steps[^1] != step)
                        steps.Add(step);
                    continue;
                }

                if (since is { } start && (DateTime.UtcNow - start).TotalMilliseconds > 100)
                    // (In town, safe: shop and stash dialogs stand still by nature; marked apart from the field's idling.)
                    Log($"Idle {(DateTime.UtcNow - start).TotalMilliseconds:F0} ms{(player is { } now && now.Area != areaAtStart ? " across a load" : inTown ? " in town" : "")}: stopped {steps[0]}{(steps.Count > 1 ? $" / then {string.Join(" / ", steps.Skip(1).TakeLast(2))}" : "")}"
                        + $" [{InputCount - inputsAtStart} inputs in it{(InputCount > inputsAtStart ? $", the first {(LastInputAt - start).TotalMilliseconds:F0} ms in at the latest" : "")}].");
                since = null;
                steps.Clear();
            }
        }) { IsBackground = true, Name = "Idle log" };
        thread.Start();
    }

    /// <summary>
    /// Saves a picture of the game window to %LOCALAPPDATA%\D2Dotnet\screenshots, named after the time and
    /// <paramref name="reason"/>, and logs where; for seeing afterwards what went wrong. Returns the path, or null when
    /// the picture could not be taken.
    /// </summary>
    public string? Screenshot(string reason) => Save(ScreenshotFolder, $"{DateTime.Now:yyyyMMdd-HHmmss}", reason, log: true);

    private static readonly string ScreenshotFolder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D2Dotnet", "screenshots");

    // ---- The screenshot trail ----

    /// <summary>The folder of this run's screenshot trail, or null when there is none (see <see cref="StartTrail"/>).</summary>
    public string? TrailFolder { get; private set; }

    private int _trailCount;
    private Timer? _trailTimer;

    /// <summary>
    /// Starts a trail of screenshots for this run, as proof of what happened: one every <paramref name="seconds"/>, and
    /// one at each moment <see cref="Proof"/> is called (a boss found and killed, a quest done, a death...). They go in a
    /// folder of their own under screenshots/trail, numbered in order; trails older than two days are deleted, and the
    /// screenshots never take more than <see cref="ScreenshotBudget"/> (the oldest go first).
    /// </summary>
    public void StartTrail(int seconds)
    {
        var root = Path.Combine(ScreenshotFolder, "trail");
        Directory.CreateDirectory(root);
        foreach (var old in new DirectoryInfo(root).GetDirectories().Where(d => d.CreationTimeUtc < DateTime.UtcNow.AddDays(-2)))
        {
            try
            {
                old.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
        }

        KeepWithinBudget();

        TrailFolder = Path.Combine(root, $"{DateTime.Now:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(TrailFolder);
        Log($"Screenshot trail: {TrailFolder} (every {seconds} s and at each key moment).");
        _trailTimer = new Timer(_ => Proof("", log: false), null, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(seconds));
    }

    /// <summary>A screenshot in the trail, named after the moment (nothing when no trail is running).</summary>
    public void Proof(string moment, bool log = true)
    {
        if (TrailFolder is not { } folder)
            return;
        var number = Interlocked.Increment(ref _trailCount);
        var area = _lastArea is { } a ? a.ToString() : "";
        Save(folder, $"{number:D4}-{DateTime.Now:HHmmss}-{area}", moment, log);
    }

    /// <summary>Opens the quest log, pictures it in the trail (or as a plain screenshot without one), and closes it: proof of a quest's state.</summary>
    public void ProofQuestLog(string moment)
    {
        ClosePanels();
        Press(Keys.QuestLog);
        Thread.Sleep(700);
        if (TrailFolder is null)
            Screenshot(moment);
        else
            Proof(moment);
        ClosePanels();
    }

    private AreaId? _lastArea;
    private readonly object _captureLock = new();
    private readonly object _savingLock = new();
    private Task _saving = Task.CompletedTask;

    /// <summary>Waits (up to 10 seconds) until the screenshots taken so far are on disk: before the bot exits.</summary>
    public void FlushScreenshots()
    {
        Task saving;
        lock (_savingLock)
            saving = _saving;
        saving.Wait(TimeSpan.FromSeconds(10));
    }
    private int _savedSinceCheck;

    /// <summary>The most the screenshots (trails and single ones) may take on disk: 1 GB, a rolling window.</summary>
    public const long ScreenshotBudget = 1L << 30;

    /// <summary>
    /// Deletes the oldest screenshots until all of them take at most <see cref="ScreenshotBudget"/>, and the trail
    /// folders left empty (a picture every 3 seconds as PNG once filled a 1 TB disk).
    /// </summary>
    public static void KeepWithinBudget()
    {
        try
        {
            if (!Directory.Exists(ScreenshotFolder))
                return;
            var files = new DirectoryInfo(ScreenshotFolder).EnumerateFiles("*", SearchOption.AllDirectories)
                .OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            long kept = 0;
            foreach (var file in files)
            {
                if (kept + file.Length <= ScreenshotBudget)
                {
                    kept += file.Length;
                    continue;
                }

                try
                {
                    file.Delete();
                }
                catch (IOException)
                {
                }
            }

            var trails = Path.Combine(ScreenshotFolder, "trail");
            if (Directory.Exists(trails))
            {
                foreach (var empty in new DirectoryInfo(trails).GetDirectories().Where(d => !d.EnumerateFileSystemInfos().Any()))
                    empty.Delete();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log($"Could not keep the screenshots within their budget: {e.Message}");
        }
    }

    private string? Save(string folder, string prefix, string reason, bool log)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var name = string.Concat(reason.Select(c => char.IsLetterOrDigit(c) ? c : '-')).Trim('-');
            var path = Path.Combine(folder, name.Length == 0 ? $"{prefix}.jpg" : $"{prefix}-{name[..Math.Min(name.Length, 60)]}.jpg");
            // Only the capture holds the bot up (a fraction of a second); the JPEG, the file and the budget's scan of the
            // folder (1 to 2 seconds together, before every first cast on arriving somewhere) are done in the background,
            // one after another.
            Screenshot shot;
            lock (_captureLock)
                shot = GameScreen.Capture(window.Handle);
            lock (_savingLock)
            {
                _saving = _saving.ContinueWith(_ =>
                {
                    try
                    {
                        // The overlay drawn over it (the capture is of the game window alone).
                        if (Overlay.Frame() is { } frame)
                            shot = shot.WithLayer(frame.Width, frame.Height, frame.Pixels);
                        shot.SaveJpeg(path, quality: 80);
                        if (Interlocked.Increment(ref _savedSinceCheck) % 20 == 0)
                            KeepWithinBudget();
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        Log($"No screenshot saved at {path}: {e.Message}");
                    }
                }, TaskScheduler.Default);
            }

            if (log)
                Log($"Screenshot: {path}");
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log($"No screenshot: {e.Message}");
            return null;
        }
    }
}

/// <summary>The bot stopped on purpose, with the reason.</summary>
internal class BotStopped(string reason) : Exception(reason);

/// <summary>Life is low and nothing is left to drink: the bot retreats to town (see <see cref="Bot.Retreat"/>).</summary>
internal sealed class LowLife(string reason) : Exception(reason);

/// <summary>An errand in town (selling, repairs): the bot goes by town portal and comes back (see <see cref="Bot.Retreat"/>).</summary>
internal sealed class NeedTown(string reason) : Exception(reason);

/// <summary>Something too dangerous for the character is near: the bot leaves the area (see <see cref="Bot.IsDeadly"/>).</summary>
internal sealed class TooDangerous(string reason) : Exception(reason);

/// <summary>The bot could not get past something on the way (see <see cref="Bot.WalkTo"/>).</summary>
internal sealed class Stuck(string reason) : BotStopped(reason);

/// <summary>The character died, here (see <see cref="Bot.Respawn"/>).</summary>
internal sealed class Died(AreaId area, Point position) : Exception($"Died in {area} at {position}.")
{
    public AreaId Area => area;

    public Point Position => position;
}
