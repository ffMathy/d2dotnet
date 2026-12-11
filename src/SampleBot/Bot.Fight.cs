using D2Dotnet;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    /// <summary>When she was last seen flinching from a hit (mode 4, get hit): a hit-locked caster casts nothing.</summary>
    public DateTime LastFlinch = DateTime.MinValue;

    private bool FlinchedLately(MainPlayer player)
    {
        if (player.Mode == 4)
            LastFlinch = DateTime.UtcNow;
        return DateTime.UtcNow - LastFlinch < TimeSpan.FromSeconds(2);
    }

    // ---- Fighting ----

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
            if (!Retreating && Player() is { Level: < DeadlyBelowLevel } me
                && Enemies(me.Position, 25).FirstOrDefault(IsDeadly) is { } deadly)
                throw new TooDangerous($"{deadly.Class} (lightning enchanted, mods [{string.Join(", ", deadly.Mods)}]) is {me.Position.DistanceTo(deadly.Position):F0} away; too dangerous below level {DeadlyBelowLevel}.");
            var player = Player();
            var grid = GridHere();
            var enemies = Enemies(player.Position, range + SummonerReach)
                .Where(m => !skipped.Contains(m.Id) && !GivenUp(m.Id) && !Hopeless(player, m) && !IsImmune(player, m) && (player.Position.DistanceTo(m.Position) <= range || IsSummoner(m)))
                .Where(m => worth?.Invoke(m) != false)
                .ToList();
            var target = enemies
                .OrderBy(m => IsSummoner(m) ? 0 : 1)
                .ThenBy(m => AttackUsesMana(player) && DrainsMana(m) ? 0 : 1)
                .ThenBy(m => grid.IsLineClear(player.Position, m.Position, MissileHalfWidth) ? 0 : 1)
                .ThenBy(m => player.Position.DistanceTo(m.Position))
                .FirstOrDefault();
            if (target is null)
            {
                Step = outer; // (else each call nests one more "(looking for a fight)")
                return;
            }

            // (A search limited to the fight distance: a full one across a big level, for a monster on the far side of
            // a wall, takes seconds each.)
            if (!grid.IsLineClear(player.Position, target.Position, MissileHalfWidth)
                && grid.FindPathTo(player.Position, p => p.DistanceTo(target.Position) <= 2, maxLength: 2 * FightRange) is null)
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
            if (missile.Position.DistanceTo(player.Position) > 20)
                break; // (nearest first)
            // (Every kind seen once in the log: proof the missiles are read, and what is about.)
            if (_fireSeen.Add("any " + (missile.Name ?? missile.Class.ToString())))
                Log($"Missile seen: {missile.Name ?? $"class {missile.Class}"} at {missile.Position} ({missile.Position.DistanceTo(player.Position):F0} from her{(missile.IsGroundFire ? ", ground fire" : "")}).");
            if (!missile.IsGroundFire || (own && missile.Name is { } name && OwnFire.Contains(name)))
                continue;
            if (_fireSeen.Add(missile.Name ?? missile.Class.ToString()))
                Log($"Fire on the ground: {missile.Name ?? $"missile {missile.Class}"} at {missile.Position} ({missile.Position.DistanceTo(player.Position):F0} from her).");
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
    private static bool InFire(Point p, IReadOnlyList<Point> fire) => fire.Any(f => p.DistanceTo(f) < 3);

    /// <summary>
    /// Out of fire on the ground when she stands within 2 of it: to the nearest spot 4 or more from any (walked, else
    /// teleported). True when she moved.
    /// </summary>
    public bool StepOutOfFire(MainPlayer player)
    {
        var fire = GroundFire();
        if (!fire.Any(f => f.DistanceTo(player.Position) <= 3))
            return false;
        var grid = GridHere();
        if (grid.FindPathTo(player.Position, p => fire.All(f => p.DistanceTo(f) >= 5), maxLength: 24) is not { Count: > 1 } way)
            return false;
        Log($"Standing in fire at {player.Position}: out to {way[^1]}.");
        Step = "out of the fire";
        // Teleported out when she can (at once; a walk through burning ground burns on), else walked.
        // (Stage 29 of docs/architecture.md: IMovement.Escape, a quick teleport with the fight's mana too, else a straight run.)
        Movement.Escape(way[^1]);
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
            if (missile.Position.DistanceTo(player.Position) > 6)
                break; // (nearest first)
            if (missile.IsLightning)
                bolts.Add(missile);
        }

        if (bolts.Count == 0)
            return false;
        var grid = GridHere();
        var fire = GroundFire();
        var way = grid.FindPathTo(player.Position, p => bolts.All(b => p.DistanceTo(b.Position) >= 7) && p.DistanceTo(player.Position) >= 5
                && !InFire(p, fire) && (from is null || FromRay(from.Position, player.Position, p) >= 6 && p.DistanceTo(from.Position) >= 12),
            maxLength: 30);
        if (way is not { Count: > 1 })
            return false;
        _lastLightningDodge = DateTime.UtcNow;
        Log($"Lightning at her ({string.Join(", ", bolts.Select(b => b.Name).Distinct())}, the nearest {bolts[0].Position.DistanceTo(player.Position):F0} off): out of its way to {way[^1]}.");
        Step = "out of the lightning";
        // (Stage 29 of docs/architecture.md: IMovement.Escape, a quick teleport with the fight's mana too, else a straight run.)
        Movement.Escape(way[^1]);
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
            p.DistanceTo(target.Position) is var d && d <= castRange && d >= (hard ? 10 : 8)
            && others.All(e => p.DistanceTo(e.Position) >= keep) && !InFire(p, fire)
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
              + $"{first.Position.DistanceTo(Player().Position):F0} away{(first.Position.DistanceTo(Player().Position) <= 12 ? ", in reach of her" : ", in the way")}");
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
                        Clock.Sleep(TimeSpan.FromMilliseconds(100), "Fight");
                        continue;
                    }

                    if (curseHops < 8 && CanCast(player, SkillId.Teleport, fleeing: true)
                        && Enemies(player.Position, 40).ToList() is var curseRing
                        && grid.FindPathTo(player.Position, p => curseRing.All(m => p.DistanceTo(m.Position) >= 16) && !InFire(p, GroundFire()), maxLength: 35) is { Count: > 1 } safe)
                    {
                        curseHops++;
                        Log($"Cursed ({string.Join(", ", curses)}) with {closeBy.Count} monsters within 14: teleporting away until it wears off.");
                        Step = $"teleporting away from {string.Join(", ", curses)}";
                        // (A hop reaches about 18 steps: the path's 30th step left her where she stood, half the time.)
                        TeleportTo(safe[Math.Min(safe.Count - 1, 18)], quick: true, fleeing: true);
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
                && (grid.FindPathTo(player.Position, p => all.All(m => p.DistanceTo(m.Position) >= (bosses.Any(b => b.Id == m.Id) ? 11 : 6))
                        && grid.IsLineClear(p, bosses[0].Position, MissileHalfWidth), maxLength: 20)
                    ?? grid.FindPathTo(player.Position, p => bosses.All(b => p.DistanceTo(b.Position) >= 11), maxLength: 24)) is { Count: > 1 } escape)
            {
                bossKites++;
                // With Teleport (Duriel outruns her, his aura slowing her): far off in one cast, 16 or more from the
                // boss with a clear line back at it, else where the walk would have gone.
                var far = grid.FindPathTo(player.Position, p => bosses.All(b => p.DistanceTo(b.Position) >= 16)
                        && p.DistanceTo(player.Position) <= 24 && grid.IsLineClear(p, bosses[0].Position, MissileHalfWidth), maxLength: 40);
                var to = far is { Count: > 1 } ? far[^1] : escape[^1];
                // (Stage 29 of docs/architecture.md: IMovement.Move, a teleport to the far spot with the fight's mana too
                // (not quick), else a straight run to the near one; the walking line and step said before the walk.)
                void Said(bool teleported) =>
                    Log($"{bosses[0].Class} at {player.Position.DistanceTo(bosses[0].Position):0.#}: {(teleported ? "teleported" : "walking")} to {to}, {to.DistanceTo(bosses[0].Position):0.#} from it (mana {Player().GetStat(StatId.Mana)}).");
                var moved = Movement.Move(new MoveRequest(escape[^1])
                {
                    CastTo = to, Fleeing = true, Quick = false,
                    Trying = m =>
                    {
                        if (m.Kind != MobilityKind.Walk)
                            return;
                        Said(teleported: false);
                        Step = $"fighting {name} {id.Value} (away from the boss)";
                    },
                });
                if (moved == MobilityKind.Blink)
                    Said(teleported: true);

                continue;
            }

            // Diablo's Red Lightning Hose: a beam along the line from him to her that takes most of her life in two
            // seconds (76% to 24% in four, standing in it). When her life falls fast near him, a teleport sideways, off
            // that line (not along it, where the beam still reaches): 6 or more from the line, 14 to 24 from him.
            if (monster.Class == MonsterId.Diablo && beamDodges < 30 && DateTime.UtcNow - lastBeamDodge > TimeSpan.FromSeconds(1)
                && player.Position.DistanceTo(monster.Position) <= 40 && CanCast(player, SkillId.Teleport)
                && Vitals.Seen.Where(l => DateTime.UtcNow - l.At <= TimeSpan.FromMilliseconds(1000)).Select(l => l.Life)
                    .DefaultIfEmpty(0).Max() - (player.LifePercent ?? 100) >= 6
                && grid.FindPathTo(player.Position, p => FromRay(monster.Position, player.Position, p) >= 6
                    && p.DistanceTo(monster.Position) is >= 14 and <= 24 && p.DistanceTo(player.Position) <= 22
                    && !InFire(p, GroundFire()) && grid.IsLineClear(p, monster.Position, MissileHalfWidth), maxLength: 40) is { Count: > 1 } aside)
            {
                beamDodges++;
                lastBeamDodge = DateTime.UtcNow;
                var lost = Vitals.Seen.Max(l => l.Life) - (player.LifePercent ?? 100);
                Log($"Diablo's lightning: life {player.LifePercent}% (down {lost} lately): teleporting aside to {aside[^1]}, {FromRay(monster.Position, player.Position, aside[^1]):F0} off his line.");
                Step = $"fighting {name} {id.Value} (out of his lightning)";
                if (beamDodges == 1)
                    Proof("out of Diablo's lightning");
                TeleportTo(aside[^1], quick: true, fleeing: true);
                continue;
            }

            // One that throws lightning when hit (Lightning Enchanted, a scarab's charged bolts): a few steps off first, to
            // 10 or more with a clear shot, so the bolts its hits let loose spread out before they reach her (at most 3
            // times a fight: the beetles follow).
            // Not when it cannot be done: pinned by others at arm's length, or the last step off did not get her anywhere
            // (the narrow tunnels, monsters on every side: she stepped and stepped and was hit meanwhile): she fights
            // from where she stands instead.
            if (ShocksWhenHit(monster) && shockSteps < 3 && player.Position.DistanceTo(monster.Position) < 8
                && (Enemies(player.Position, 3).Any(m => m.Id != monster.Id) || shockFrom is { } from && from.DistanceTo(player.Position) < 3))
            {
                Log($"{name} throws lightning when hit, but she cannot get off it ({(shockFrom is null ? "pinned by others" : "the last step got her nowhere")}): fighting from here.");
                shockSteps = 3;
            }

            if (ShocksWhenHit(monster) && player.Position.DistanceTo(monster.Position) < 8 && shockSteps < 3
                && grid.FindPathTo(player.Position, p => p.DistanceTo(monster.Position) >= 10 && p.DistanceTo(player.Position) <= 15
                    && grid.IsLineClear(p, monster.Position, MissileHalfWidth), maxLength: 30) is { Count: > 1 } off)
            {
                shockSteps++;
                shockFrom = player.Position;
                Log($"{name} throws lightning when hit: stepping off to {off[^1]} first ({off[^1].DistanceTo(monster.Position):F0} from it).");
                Step = $"fighting {name} {id.Value} (off a lightning thrower)";
                MoveTo(off[^1]);
                continue;
            }

            // Hit at arm's length by another (a pack pinning her in a doorway while she moved for a shot at a shaman
            // behind it, her mana full and her life going): the one beside her first, before any walking for the target.
            if (player.Position.DistanceTo(monster.Position) > 3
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
                closedDoor = reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable && o.Position.DistanceTo(player.Position) <= 5)
                    .MinBy(o => o.Position.DistanceTo(player.Position));
            if (closedDoor is not null && !_openingDoor && !_stuckDoors.Contains((player.Area, closedDoor.Position)))
            {
                Log($"A closed {closedDoor.Class} at {closedDoor.Position} is between her and {name}: opening it.");
                _openingDoor = true;
                try
                {
                    var opened = UseObject(closedDoor.Class, until: () => !reader.ReadObjects().Any(o => o.Id == closedDoor.Id && o.IsSelectable), only: closedDoor.Id);
                    Clock.Sleep(TimeSpan.FromMilliseconds(500), "Fight");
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
                    // (Stage 29 of docs/architecture.md: IMovement.Move, the straight run first, then a quick teleport.)
                    if (Movement.Move(new MoveRequest(shot[Math.Min(8, shot.Count - 1)]) { CastTo = shot[^1], OnFootFirst = true, Quick = true, Straight = true })
                        == MobilityKind.Blink)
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
                // (Stage 29 of docs/architecture.md: IMovement.Move, the straight run first, then a quick teleport along the
                // path when it has a landing past the walk's spot.)
                var hop = path.Take(Math.Min(TeleportHop, path.Count)).Skip(4).Where(grid.IsWalkable).LastOrDefault();
                if (Movement.Move(new MoveRequest(path[Math.Min(4, path.Count - 1)])
                        { CastTo = hop, Cast = hop != default, OnFootFirst = true, Quick = true, Straight = true }) == MobilityKind.Blink)
                    Log($"Could not walk round the wall to {name}: teleported to {hop}.");
                continue;
            }

            // Too far for a bolt to reach (summoners are gone for from further than the fight range, and an aim off
            // the screen is pulled in): walk closer first.
            if (player.Position.DistanceTo(monster.Position) > CastRange
                && grid.FindPath(player.Position, monster.Position) is { Count: > 1 } nearer)
            {
                // Only as far as casting range: the first point of the path within it, at most 6 steps on.
                // (At least 4 steps: MoveTo counts 3 subtiles as there, so a nearer point would not move at all.)
                var stop = nearer.Select((p, i) => (p, i)).FirstOrDefault(x => x.p.DistanceTo(monster.Position) <= CastRange - 1).i;
                Step = $"fighting {name} {id.Value} (closer, out of range)";
                var before = player.Position;
                var closer = nearer[Math.Min(nearer.Count - 1, Math.Clamp(stop == 0 ? 6 : stop, 4, 6))];
                // Never closer into a crowd either: three or more others within 8 of where the walk leads, or a unique or
                // champion within 10 of it, and the target is given up for the fight to come to her (a unique Guardian,
                // fast and with an aura, was not walked to round a wall, but a plain one beside it was walked to: 68% to
                // dead in three seconds, Claw Viper Temple, Nightmare).
                var others = Enemies(closer, 10).Where(m => m.Id != id).ToList();
                if (others.Count(m => m.Position.DistanceTo(closer) <= 8) >= 3
                    || others.Any(m => m.Type is MonsterType.Unique or MonsterType.Champion or MonsterType.SuperUnique))
                {
                    Log($"Closer to {name}: {others.Count} monsters by where the way leads ({closer}), {others.Count(m => m.Type is MonsterType.Unique or MonsterType.Champion or MonsterType.SuperUnique)} of them unique or champion; not walking into them.");
                    outcome = "no shot";
                    break;
                }

                MoveTo(closer);
                // Not a step nearer (twice): a teleport towards it, then the target given up. (Each try sent nothing: she
                // stood 19 s by Baal Subject 1 with no input, and his Fallen killed her from 69%.)
                if (Player().Position.DistanceTo(before) < 1 && ++approachFailures >= 2)
                {
                    if (approachFailures == 2 && CanCast(Player(), SkillId.Teleport)
                        && nearer.Take(Math.Min(TeleportHop, nearer.Count)).Where(grid.IsWalkable)
                            .LastOrDefault(q => q.DistanceTo(monster.Position) >= 6) is { } hopTo && hopTo != default && TeleportTo(hopTo, quick: true))
                    {
                        Log($"Could not walk closer to {name}: teleported to {hopTo}.");
                        continue;
                    }

                    Log($"Could not get closer to {name} ({Player().Position.DistanceTo(monster.Position):F0} away): giving it up.");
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
            if (kiteFrom is { } kitedFrom && kites < kiteLimit && kitedFrom.DistanceTo(player.Position) < 3 && danger)
            {
                Log($"The last step back from {name} got her nowhere: fighting from here instead.");
                kites = kiteLimit;
                kiteFrom = null;
            }

            if ((kites < kiteLimit && danger && rested || drainerKites < 8 && drainerClose)
                && Enemies(player.Position, 30).ToList() is var near
                && grid.FindPathTo(player.Position, p => near.All(m => p.DistanceTo(m.Position) >= (DrainsMana(m) && AttackUsesMana(player) ? 12 : m.Type is MonsterType.Unique or MonsterType.SuperUnique ? 11 : 8))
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
                // (Stage 29 of docs/architecture.md: IMovement.Move, a quick teleport (not fleeing) 16 steps on for a way
                // longer than 4 steps, else a straight run to its end; canHop is the teleport's own CanUse there.)
                var hopped = Movement.Move(new MoveRequest(away[^1])
                    { CastTo = away[Math.Min(away.Count - 1, 16)], Cast = away.Count - 1 > 4, Quick = true, Straight = true }) == MobilityKind.Blink;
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
                Log($"{castsWithoutDamage} attacks did not hurt {name}: moving closer. It is {player.Position.DistanceTo(monster.Position):F1} away at {monster.Position} (me {player.Position}), " +
                    $"line {(grid.IsLineClear(player.Position, monster.Position, MissileHalfWidth) ? "clear" : "blocked")}, in the way {InTheWay(player.Position, monster, others)?.Class.ToString() ?? "nothing"}, " +
                    $"close {string.Join("/", Enemies(player.Position, 3).Select(m => m.Class))}, mana {player.GetStat(StatId.Mana)}, right skill {player.RightSkill}, " +
                    $"resistances fire {Resistance(monster, StatId.FireResist)} cold {Resistance(monster, StatId.ColdResist)} lightning {Resistance(monster, StatId.LightningResist)}, type {monster.Type}.");
                castsWithoutDamage = 0;
                // Another spot with a clear shot (not this one), else a few steps closer.
                var here = player.Position;
                var elsewhere = grid.FindPathTo(here, p =>
                    p.DistanceTo(here) >= 3 && p.DistanceTo(monster.Position) is var d && d >= 4 && d <= CastRange - 2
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

    // The monsters (kind, rank, mods, mode, distance) and missiles within 12 of a spot, for finding out what hurt her.
    private string Surroundings(Point at) =>
        "near: " + string.Join("; ", Enemies(at, 12).Take(10).Select(m =>
            $"{m.Class} {m.Type} mods [{string.Join(",", m.Mods)}] mode {m.Mode} at {at.DistanceTo(m.Position):F0}"))
        + "; missiles: " + string.Join(", ", reader.ReadMissiles().Where(m => at.DistanceTo(m.Position) <= 12)
            .Select(m => $"{m.Name ?? m.Class.ToString()} ({m.Element}) at {at.DistanceTo(m.Position):F0}")) + ".";

    // The target's animation modes seen during a fight, in order (a river stalker's).
    private readonly List<uint> _modesSeen = [];

    /// <summary>The skill's mana cost at her level of it (0 when unknown).</summary>
    public double ManaCostOf(MainPlayer player, SkillId skill) =>
        player.Skills.TryGetValue(skill, out var points) && data.Skills.Find(skill) is { } info ? info.ManaCost(Math.Max(1, (int)points.Level)) : 0;

    /// <summary>
    /// True when the player has the skill and the mana for it at its current level (mana is in whole points). A skill
    /// the player has at level 0 counts as level 1: a new Sorceress's Fire Bolt reads 0 and is cast. Teleport also
    /// leaves the mana for one Fire Ball and one Meteor (those she has): hops spent her mana, and she met Diablo at 2%.
    /// Not when <paramref name="fleeing"/>: the hop out of a danger (fire, lightning, a curse, a boss beside her) comes
    /// before the casts the reserve keeps the mana for (run2254: "No Teleport: not the mana for it (42)" three times
    /// beside a Council member, she walked away from it instead, and died).
    /// </summary>
    public bool CanCast(MainPlayer player, SkillId skill, bool fleeing = false)
    {
        if (skill is SkillId.AttackSkill or SkillId.None)
            return true;
        if (!player.Skills.TryGetValue(skill, out var points))
            return false;
        var mana = player.GetStat(StatId.Mana) ?? 0;
        var reserve = skill == SkillId.Teleport && !fleeing ? ManaCostOf(player, SkillId.FireBall) + ManaCostOf(player, SkillId.Meteor) : 0;
        return data.Skills.Find(skill) is not { } info || mana >= info.ManaCost(Math.Max(1, (int)points.Level)) + reserve;
    }

    // A monster she would fight now in range with a clear line (what ends a walk step early); or one coming at her
    // along the way ahead, from further.
    private bool MonsterToFight()
    {
        var me = Player();
        var grid = _grid;
        return Enemies(me.Position, FightRange).Any(m => !IsImmune(me, m) && (!_travelling || GivesExperience(me, m))
            && (grid is null || grid.IsLineClear(me.Position, m.Position, MissileHalfWidth)))
            || Oncoming(me.Position, Walker.Current?.Target ?? default, Walker.Current?.Path).Any(m => !IsImmune(me, m) && !GivenUp(m.Id) && !Hopeless(me, m));
    }
}
