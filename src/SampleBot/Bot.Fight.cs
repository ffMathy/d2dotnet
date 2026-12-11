using D2Dotnet;
using D2Dotnet.Automation.Combat;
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

    // Stage 34 of docs/architecture.md: FightNearby is the library's Combat.AreaClearer (with its SummonersFirstSelector),
    // CastRange and MissileHalfWidth its RangedPositioning's, the monsters given up on its World.TargetBlacklist
    // (Bot.Combat.cs), moved verbatim; these forward to them.

    /// <summary>
    /// Fights the enemies within <paramref name="range"/> until none is left: summoners first, from a little further;
    /// then those a missile can reach in a straight line, then the others the player can walk to within twice the range.
    /// </summary>
    public void FightNearby(int range, Func<Monster, bool>? worth = null) => Clearer.FightNearby(range, worth);

    // How far a bolt is cast from, in subtiles.
    private const int CastRange = RangedPositioning.CastRange;

    // Half a missile's width, in subtiles.
    private const float MissileHalfWidth = RangedPositioning.MissileHalfWidth;

    private bool GivenUp(UnitId id) => Blacklist.GivenUp(id);

    private bool Hopeless(MainPlayer player, Monster monster) => Blacklist.Hopeless(player, monster);

    // ---- Fire on the ground ----

    // Stage 34: the fire, the lightning and the rays are the library's Combat.HazardService, the clear shot its
    // RangedPositioning (Bot.Combat.cs), moved verbatim; these forward to them.

    /// <summary>Where enemy fire lies on the ground within 20 of her; a sorceress's own is left out.</summary>
    public IReadOnlyList<Point> GroundFire() => Hazards.GroundFire();

    // How far a spot is from the ray that starts at a and goes through b (a beam cast from a at b).
    private static double FromRay(Point a, Point b, Point p) => HazardService.FromRay(a, b, p);

    // True when a spot is within 3 of fire on the ground.
    private static bool InFire(Point p, IReadOnlyList<Point> fire) => HazardService.InFire(p, fire);

    /// <summary>Out of fire on the ground when she stands within 2 of it. True when she moved.</summary>
    public bool StepOutOfFire(MainPlayer player) => Hazards.StepOutOfFire(player);

    /// <summary>Enemy lightning within 6 of her: out of its way at once, at most once every 0.6 s. True when she moved.</summary>
    public bool DodgeLightning(MainPlayer player, Monster? from = null) => Hazards.DodgeLightning(player, from);

    /// <summary>The way to the nearest place from which the target can be shot, at most 15 steps; null when there is none.</summary>
    public IReadOnlyList<Point>? WayToClearShot(MapGrid grid, Monster target, IReadOnlyList<Monster> enemies, int castRange = CastRange - 1) =>
        Positioning.WayToClearShot(grid, target, enemies, castRange);

    /// <summary>Attacks one monster with the class's combat until it dies, leaves, or <paramref name="seconds"/> pass.</summary>
    // (Stage 35 of docs/architecture.md: the loop is the library's Combat.FightEngine, its first rules the tactics
    // LightningDodge, FireStep, ImmuneTarget, CurseEvasion, SummonerPriority, BossKite, DiabloBeamDodge and
    // AvoidRetaliation (Bot.Combat.cs); the rest of the loop is LegacyFightTail below, until stage 36.)
    public void Fight(UnitId id, int seconds = 12) => Fights.Fight(id, seconds);

    /// <summary>The rest of the old fight loop, after the moved tactics: one tactic, last of the chain (stage 36 splits it).</summary>
    private sealed class LegacyFightTail(Bot bot) : IFightTactic
    {
        public int Order => 10_000;

        public TacticResult Try(FightContext context) => bot.FightTail(context);
    }

    // Bot.Fight's loop from the monster pressing her on (moved as it was: each continue is Handled, each break with an
    // outcome an End; the loop's locals the FightSession's).
    private TacticResult FightTail(FightContext context)
    {
        var session = context.Session;
        var (player, monster, grid) = (context.Player, context.Target, context.Grid);
        var (id, name) = (session.Id, session.Name);
        // Hit at arm's length by another (a pack pinning her in a doorway while she moved for a shot at a shaman
        // behind it, her mana full and her life going): the one beside her first, before any walking for the target.
        if (player.Position.DistanceTo(monster.Position) > 3
            && Enemies(player.Position, 3).FirstOrDefault(m => m.Id != monster.Id && !IsImmune(player, m)) is { } pressing)
        {
            session.FirstCast ??= (DateTime.UtcNow - session.Started).TotalMilliseconds;
            Combat.Attack(this, player, pressing);
            session.Attacks++;
            return TacticResult.Handled;
        }

        // A closed door on the line (the walking grid counts doors in sight as open): opened first, if it opens,
        // else the line is blocked (bolts burst on it: 19 casts at a ghoul behind one emptied her mana).
        var closedDoor = ClosedDoorOnLine(player.Position, monster.Position);
        // Or one beside her while her moves get no shot: the walk to a clear shot goes through its doorway (the
        // grid counts doors in sight as open) without the door being on the straight line (Tal Rasha's tombs: half
        // a minute pressed against it).
        if (closedDoor is null && session.MovesWithoutAttack >= 1)
            closedDoor = reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable && o.Position.DistanceTo(player.Position) <= 5)
                .MinBy(o => o.Position.DistanceTo(player.Position));
        if (closedDoor is not null && Doors.CanTry(player.Area, closedDoor))
        {
            // (Stage 31: the opening, its wait and lines, and the door that does not open, are the DoorService's.)
            Doors.OpenBetween(closedDoor, name, player.Area, grid);
            return TacticResult.Handled;
        }

        // A wall between them: to the nearest spot with a clear shot from a distance, not up to the monster (in
        // cluttered ground the line only clears right next to it); with none near, round the wall towards it.
        // After a few such moves without a cast (the wide check too strict among rocks and bushes), the thin line
        // is enough.
        var blocked = closedDoor is not null || (session.MovesWithoutAttack < 4
            ? !grid.IsLineClear(player.Position, monster.Position, MissileHalfWidth)
            : !grid.IsLineClear(player.Position, monster.Position));
        if (blocked)
        {
            session.MovesWithoutAttack++;
            if (session.MovesWithoutAttack <= 4 && WayToClearShot(grid, monster, Enemies(player.Position, 40).ToList()) is { Count: > 1 } shot)
            {
                Step = $"fighting {name} {id.Value} (to a clear shot)";
                // Walked, else (held behind a tomb pillar: moves that never moved her, 11 s standing) teleported
                // straight to the spot with the shot.
                // (Stage 29 of docs/architecture.md: IMovement.Move, the straight run first, then a quick teleport.)
                if (Movement.Move(new MoveRequest(shot[Math.Min(8, shot.Count - 1)]) { CastTo = shot[^1], OnFootFirst = true, Quick = true, Straight = true })
                    == MobilityKind.Blink)
                    Log($"Could not walk to a clear shot at {name}: teleported to {shot[^1]}.");
                return TacticResult.Handled;
            }

            if (grid.FindPath(player.Position, monster.Position) is not { Count: > 1 } path)
            {
                return TacticResult.End("no way to it");
            }

            // Never round the wall into a crowd: where the walk leads (8 steps on) with three or more monsters
            // within 8 of it, the target is given up and the fight comes to her (round a wall in the River of Flame
            // she walked into a pack of World Killers, poisoned and stunned to 55%).
            var ahead = path[Math.Min(8, path.Count - 1)];
            var crowd = Enemies(ahead, 8).Count(m => m.Id != id);
            if (crowd >= 2 || Enemies(ahead, 4).Any(m => m.Id != id))
            {
                Log($"Round the wall to {name}: {crowd + 1} monsters where the way leads ({ahead}); not walking into them.");
                return TacticResult.End("no shot");
            }

            Step = $"fighting {name} {id.Value} (round the wall)";
            // (Stage 29 of docs/architecture.md: IMovement.Move, the straight run first, then a quick teleport along the
            // path when it has a landing past the walk's spot.)
            var hop = path.Take(Math.Min(TeleportHop, path.Count)).Skip(4).Where(grid.IsWalkable).LastOrDefault();
            if (Movement.Move(new MoveRequest(path[Math.Min(4, path.Count - 1)])
                    { CastTo = hop, Cast = hop != default, OnFootFirst = true, Quick = true, Straight = true }) == MobilityKind.Blink)
                Log($"Could not walk round the wall to {name}: teleported to {hop}.");
            return TacticResult.Handled;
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
                return TacticResult.End("no shot");
            }

            MoveTo(closer);
            // Not a step nearer (twice): a teleport towards it, then the target given up. (Each try sent nothing: she
            // stood 19 s by Baal Subject 1 with no input, and his Fallen killed her from 69%.)
            if (Player().Position.DistanceTo(before) < 1 && ++session.ApproachFailures >= 2)
            {
                if (session.ApproachFailures == 2 && CanCast(Player(), SkillId.Teleport)
                    && nearer.Take(Math.Min(TeleportHop, nearer.Count)).Where(grid.IsWalkable)
                        .LastOrDefault(q => q.DistanceTo(monster.Position) >= 6) is { } hopTo && hopTo != default && TeleportTo(hopTo, quick: true))
                {
                    Log($"Could not walk closer to {name}: teleported to {hopTo}.");
                    return TacticResult.Handled;
                }

                Log($"Could not get closer to {name} ({Player().Position.DistanceTo(monster.Position):F0} away): giving it up.");
                return TacticResult.End("no shot");
            }

            return TacticResult.Handled;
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
        var rested = bossNear.Count > 0 || DateTime.UtcNow - session.LastKite >= TimeSpan.FromSeconds(bossAbout ? 0.75 : 1.5);
        // A step back that got her nowhere (hemmed in, a narrow corridor): no more of them this fight, she fights.
        if (session.KiteFrom is { } kitedFrom && session.Kites < kiteLimit && kitedFrom.DistanceTo(player.Position) < 3 && danger)
        {
            Log($"The last step back from {name} got her nowhere: fighting from here instead.");
            session.Kites = kiteLimit;
            session.KiteFrom = null;
        }

        if ((session.Kites < kiteLimit && danger && rested || session.DrainerKites < 8 && drainerClose)
            && Enemies(player.Position, 30).ToList() is var near
            && grid.FindPathTo(player.Position, p => near.All(m => p.DistanceTo(m.Position) >= (DrainsMana(m) && AttackUsesMana(player) ? 12 : m.Type is MonsterType.Unique or MonsterType.SuperUnique ? 11 : 8))
                && grid.IsLineClear(p, monster.Position, MissileHalfWidth) && !InFire(p, fire), maxLength: bossNear.Count > 0 ? 20 : 14) is { Count: > 1 } away)
        {
            if (drainerClose)
                session.DrainerKites++;
            else
                session.Kites++;
            session.LastKite = DateTime.UtcNow;
            session.KiteFrom = drainerClose ? null : player.Position;
            Step = $"fighting {name} {id.Value} (stepping back)";
            // Teleport, one cast, for anything more than 4 steps off (a walk back waits until she is there: too
            // slow); it lands where the cursor points, within its reach.
            var stepWatch = System.Diagnostics.Stopwatch.StartNew();
            // (Stage 29 of docs/architecture.md: IMovement.Move, a quick teleport (not fleeing) 16 steps on for a way
            // longer than 4 steps, else a straight run to its end; canHop is the teleport's own CanUse there.)
            var hopped = Movement.Move(new MoveRequest(away[^1])
                { CastTo = away[Math.Min(away.Count - 1, 16)], Cast = away.Count - 1 > 4, Quick = true, Straight = true }) == MobilityKind.Blink;
            Log($"Stepped back from {(drainerClose ? "a mana drainer" : string.Join(", ", atArm.Concat(bossNear).Select(m => m.Class).Distinct()))} (life {player.LifePercent}%): {away.Count - 1} steps, {(hopped ? "teleported" : "walked")} in {stepWatch.ElapsedMilliseconds} ms, {(drainerClose ? session.DrainerKites : session.Kites)} this fight.");
            return TacticResult.Handled;
        }

        if (Enemies(player.Position, 3).FirstOrDefault(m => m.Id != monster.Id) is { } close)
        {
            session.FirstCast ??= (DateTime.UtcNow - session.Started).TotalMilliseconds;
            Combat.Attack(this, player, close);
            session.Attacks++;
            return TacticResult.Handled;
        }

        // Another monster in the line (Blood Raven's zombies, a shaman's Fallen): a bolt would hit it instead. Step
        // to where the line is free; with no such place near, or after a few tries, clear the way by hitting the
        // one in front.
        if (Combat.StopsAtFirstHit(this, player)
            && Enemies(player.Position, 40).ToList() is var around
            && InTheWay(player.Position, monster, around) is { } blocker)
        {
            if (session.Repositions < 4 && WayToClearShot(grid, monster, around) is { Count: > 1 } way)
            {
                session.Repositions++;
                Log($"{blocker.Class} is in the way of {name}: moving {way.Count - 1} steps for a clear shot.");
                Step = $"fighting {name} {id.Value} (past one in the way)";
                MoveTo(way[Math.Min(8, way.Count - 1)]);
                return TacticResult.Handled;
            }

            session.FirstCast ??= (DateTime.UtcNow - session.Started).TotalMilliseconds;
            Combat.Attack(this, player, blocker);
            session.Attacks++;
            return TacticResult.Handled;
        }

        // Casts that do nothing: something the map does not show is in the way (a low stone wall, a fence end).
        // Walk a few steps towards the monster and try again from there.
        if ((monster.LifePercent ?? 100) < session.LastLife)
        {
            (session.LastLife, session.CastsWithoutDamage) = (monster.LifePercent ?? 100, 0);
            // Hurting it: keep at it a while longer (up to a minute and a half in all), not give up at 5%.
            var later = DateTime.UtcNow.AddSeconds(6);
            if (later > session.Deadline && later < session.Started.AddSeconds(90))
                session.Deadline = later;
        }
        else if (session.CastsWithoutDamage >= 8 && grid.FindPath(player.Position, monster.Position) is { Count: > 3 } closer)
        {
            var others = Enemies(player.Position, 40).ToList();
            Log($"{session.CastsWithoutDamage} attacks did not hurt {name}: moving closer. It is {player.Position.DistanceTo(monster.Position):F1} away at {monster.Position} (me {player.Position}), " +
                $"line {(grid.IsLineClear(player.Position, monster.Position, MissileHalfWidth) ? "clear" : "blocked")}, in the way {InTheWay(player.Position, monster, others)?.Class.ToString() ?? "nothing"}, " +
                $"close {string.Join("/", Enemies(player.Position, 3).Select(m => m.Class))}, mana {player.GetStat(StatId.Mana)}, right skill {player.RightSkill}, " +
                $"resistances fire {Resistance(monster, StatId.FireResist)} cold {Resistance(monster, StatId.ColdResist)} lightning {Resistance(monster, StatId.LightningResist)}, type {monster.Type}.");
            session.CastsWithoutDamage = 0;
            // Another spot with a clear shot (not this one), else a few steps closer.
            var here = player.Position;
            var elsewhere = grid.FindPathTo(here, p =>
                p.DistanceTo(here) >= 3 && p.DistanceTo(monster.Position) is var d && d >= 4 && d <= CastRange - 2
                && grid.IsLineClear(p, monster.Position, MissileHalfWidth) && InTheWay(p, monster, others) is null, maxLength: 12);
            Step = $"fighting {name} {id.Value} (casts not hurting)";
            MoveTo(elsewhere is { Count: > 1 } ? elsewhere[^1] : closer[Math.Min(4, closer.Count - 2)]);
            return TacticResult.Handled;
        }

        // Past Normal, no skill that hurts it and others about: not with the staff among them (a pack of fire immune
        // Burning Dead Mages, one fought with the staff for 11 s while the rest shot lightning: 65% to dead in one
        // read, Radament's sewers in Nightmare). Left alone, the fight goes on with the others.
        if (_act?.Difficulty is Difficulty.Nightmare or Difficulty.Hell && Combat.Melees(this, player, monster)
            && Enemies(player.Position, 15).Count(m => m.Id != monster.Id) >= 2)
        {
            Log($"{name} {id.Value}: no skill of hers hurts it (mana {player.GetStat(StatId.Mana)}), and {Enemies(player.Position, 15).Count(m => m.Id != monster.Id)} others about: not with the staff, left alone.");
            return TacticResult.End("gave up");
        }

        session.FirstCast ??= (DateTime.UtcNow - session.Started).TotalMilliseconds;
        Step = $"fighting {name} {id.Value}";
        Combat.Attack(this, player, monster);
        session.Attacks++;
        session.CastsWithoutDamage++;
        session.MovesWithoutAttack = 0;
        return TacticResult.Handled;
    }

    // The monsters (kind, rank, mods, mode, distance) and missiles within 12 of a spot, for finding out what hurt her.
    private string Surroundings(Point at) =>
        "near: " + string.Join("; ", Enemies(at, 12).Take(10).Select(m =>
            $"{m.Class} {m.Type} mods [{string.Join(",", m.Mods)}] mode {m.Mode} at {at.DistanceTo(m.Position):F0}"))
        + "; missiles: " + string.Join(", ", reader.ReadMissiles().Where(m => at.DistanceTo(m.Position) <= 12)
            .Select(m => $"{m.Name ?? m.Class.ToString()} ({m.Element}) at {at.DistanceTo(m.Position):F0}")) + ".";

    // (Stage 35: the target's animation modes seen during a fight are the FightSession's ModesSeen.)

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
    // along the way ahead, from further. (Stage 34: the library's World.ThreatTracker.)
    private bool MonsterToFight() => Threats.MonsterToFight();
}
