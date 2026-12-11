using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    /// <summary>
    /// Teleports to the point (a Sorceress with Teleport on a skill key and the mana for it): Teleport selected as the
    /// right skill, the cursor on the point, a right click. True once she has moved; false when she cannot cast it or
    /// did not move. Fleeing, the mana kept for the fight is spent on it too (see <see cref="CanCast"/>).
    /// </summary>
    public bool TeleportTo(Point point, bool quick = false, bool raw = false, bool fleeing = false)
    {
        var player = Player();
        // No skill works in a town: in Kurast Docks two casts that could not move her cost 10 s.
        if (player.Area.IsTown())
            return false;
        if (!CanCast(player, SkillId.Teleport, fleeing))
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
                Clock.Sleep(TimeSpan.FromMilliseconds(15), "TeleportTo");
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
            Clock.Sleep(TimeSpan.FromMilliseconds(60), "TeleportTo");
            var now = Player();
            if (now.Position.DistanceTo(start) > 4)
                return true;
            if (modes.Count == 0 || modes[^1] != now.Mode.ToString())
                modes.Add(now.Mode.ToString());
        }

        Log($"No Teleport: cast at {point} but she did not move (at {Player().Position}; her modes while waited for: {string.Join(" ", modes)}; hovered at the cast: {hovered?.ToString() ?? "nothing"}).");
        return false;
    }

    private bool TimedTeleport(Point to, ref double ms, bool raw = false)
    {
        NoteFirstMove(Player().Area, "teleporting");
        // Not within the last cast's animation (13 frames at 0% cast rate, about half a second): a cast then is lost,
        // the hop counted failed after 0.8 s, and a walk step taken (2 to 3.6 s between hops).
        var ready = _lastCastStart.AddMilliseconds(CastMs);
        if (DateTime.UtcNow < ready)
            Clock.Sleep(ready - DateTime.UtcNow, "TimedTeleport");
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
            if (at.DistanceTo(_teleportFrom) <= 4)
                next = 0;
            else
                for (var i = plan.Count - 1; i >= 0 && next < 0; i--)
                    if (at.DistanceTo(plan[i]) <= 4)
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
                + $"{at.DistanceTo(target):F0} off as the crow flies, the walk {walk} steps; found in {watch.ElapsedMilliseconds} ms.");
            next = 0;
        }

        var landings = _teleportPath!;
        if (next >= landings.Count)
            return null;
        (TeleportRoute, TeleportRouteAt) = ([at, .. landings.Skip(next)], DateTime.UtcNow);
        // What lies ahead is the teleport path now (monsters coming at her along it).
        _walkPath = MapGrid.Trace(at, landings.Skip(next).ToList());
        // The last hop a short one: walked.
        return next == landings.Count - 1 && at.DistanceTo(landings[next]) < 8 ? null : landings[next];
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
        !_retreating && !me.Area.IsTown() && CanCast(me, SkillId.Teleport);
}
