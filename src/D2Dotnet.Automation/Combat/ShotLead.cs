using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Where a shot is aimed so that it meets a target on the move: any skill of any class whose missile flies (its speed from
/// missiles.txt), at the place where the target's own way and the missile's cross. The game aims a cast at a unit at where
/// the unit stands as the missile leaves their hand; what walks across their view has gone on by the time it arrives.
/// </summary>
public sealed class ShotLead
{
    /// <summary>The subtiles a second one of missiles.txt's <c>Vel</c> makes.</summary>
    // (Measured in the running game, 2026-12-14: 35 highpriestlightning of Vel 20 at 23.9 and 31 cr_arrow5 of Vel 24 at 27.8
    // subtiles a second in the middle: 1.20 and 1.16. Their own missiles are not in the unit table, so none of them was.)
    public const double SubtilesPerVelocity = 1.17;

    /// <summary>A target that will be at most this far beside the shot's line, in subtiles, is hit without a lead.</summary>
    public const double HitsAnyway = 1;

    // From the aim to the cast's start: half of the burst's 90 ms from one click to the next.
    private const double Clicks = 0.045;

    private readonly Func<SkillTraits> _traits; // (read at the first shot: the game's files need not be there before)
    private readonly BlastForecast _forecast;
    private readonly GameReader _reader;
    private readonly IPlayerGrid? _grid;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly MonsterMotionTracker _motion;

    // The last led shot, until it should have hit, and how many did.
    private (UnitId Target, int? Life, DateTimeOffset Arrives)? _flying;
    private int _led;
    private int _hit;

    /// <summary>The leads over the game's tables.</summary>
    /// <param name="traits">The missiles' speeds.</param>
    /// <param name="motion">How fast the monsters go, and which way.</param>
    /// <param name="reader">Their mercenary: those that come at them stop there.</param>
    /// <param name="grid">The level's walls (none asked when null).</param>
    /// <param name="time">When a shot should have arrived.</param>
    /// <param name="logger">The log lines.</param>
    public ShotLead(Func<SkillTraits> traits, MonsterMotionTracker motion, GameReader reader, IPlayerGrid? grid = null, TimeProvider? time = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(traits);
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(reader);
        (_traits, _forecast, _reader, _grid, _time, _logger) = (traits, new BlastForecast(motion), reader, grid, time ?? TimeProvider.System, logger ?? NullLogger.Instance);
        _motion = motion;
    }

    /// <summary>The aim ahead of a target.</summary>
    /// <param name="At">The spot to cast at.</param>
    /// <param name="Beside">How far beside the line to where it stands now the target will be, in subtiles.</param>
    /// <param name="Flight">How long the missile flies there.</param>
    /// <param name="Release">How long until it leaves their hand.</param>
    public sealed record Aim(Point At, double Beside, TimeSpan Flight, TimeSpan Release);

    /// <summary>
    /// Where to cast <paramref name="skill"/> to meet <paramref name="target"/>; null when a cast at the unit itself hits as
    /// well or better: it stands, it comes at them or goes straight away, the skill makes no flying missile, its way is not known
    /// yet, or the spot is out of reach or behind a wall.
    /// </summary>
    public Aim? For(MainPlayer player, Monster target, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        if (_traits().Find(skill) is not { MissileVelocity: > 0 and var velocity })
            return null;
        Point[] fronts = [player.Position, .. _reader.ReadMonsters().Where(m => m.IsMercenary && m.GetStat(StatId.Life) > 0).Select(m => m.Position)];
        var release = Clicks + player.CastingFrames / 2.0 / 25;
        if (_forecast.PositionIn(target, TimeSpan.FromSeconds(release), fronts) is not { } leaves)
            return Unled("its way not known yet");
        // Standing by its own speed, not by where it is as the missile leaves their hand: in that fifth of a second one walking two
        // subtiles a second has not left its subtile, and was shot where it stood while it walked on through the flight
        // (17 December 2026: the user saw bolts go at where moving monsters were; 26 of 200 shots were dropped so).
        if (_motion.VelocityOf(target) is { X: 0, Y: 0 })
            return Unled(_motion.StillFor(target) >= TimeSpan.FromSeconds(1) ? "standing a second or more" : "standing under a second");
        // Where it will be when a missile sent there arrives there: found by going over it a few times.
        var (at, flight) = (leaves, 0.0);
        for (var round = 0; round < 4; round++)
        {
            flight = player.Position.DistanceTo(at) / (velocity * SubtilesPerVelocity);
            at = _forecast.PositionIn(target, TimeSpan.FromSeconds(release + flight), fronts) ?? at;
        }

        var beside = Beside(player.Position, leaves, at);
        if (beside <= HitsAnyway)
            return Unled("on the line anyway");
        if (player.Position.DistanceTo(at) > CastReach.Of(_traits().Find(skill), RangedPositioning.CastRange))
            return Unled("the meeting out of reach");
        if (_grid is not null && !_grid.GridHere().IsLineClear(player.Position, at, CastReach.StoppedBy(_traits().Find(skill))))
            return Unled("the meeting behind a wall");
        Count("led");
        return new Aim(at, beside, TimeSpan.FromSeconds(flight), TimeSpan.FromSeconds(release));
    }

    // Why the shots at monsters were led or not, logged every 100 (the user, 17 December 2026: bolts go at where a moving
    // monster stands, not where it is heading; the log showed a few leads a run).
    private readonly Dictionary<string, int> _why = [];
    private int _asked;

    private Aim? Unled(string why)
    {
        Count(why);
        return null;
    }

    private void Count(string why)
    {
        lock (_why)
        {
            _why[why] = _why.GetValueOrDefault(why) + 1;
            if (++_asked % 100 != 0)
                return;
            CombatLog.Line(_logger, $"Shots at monsters, the last {_asked}: {string.Join(", ", _why.OrderByDescending(w => w.Value).Select(w => $"{w.Key} {w.Value}"))}.");
        }
    }

    /// <summary>A shot went at <paramref name="aim"/>: whether the target was hit is told once it should have arrived.</summary>
    public void Shot(Monster target, SkillId skill, Aim aim)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(aim);
        if (_flying is not null)
            return;
        _flying = (target.Id, target.LifePercent, _time.GetUtcNow() + aim.Release + aim.Flight + TimeSpan.FromMilliseconds(150));
        CombatLog.Line(_logger, $"{skill} led ahead of the {target.Class}: it will be {aim.Beside:F0} beside where it was, {aim.Flight.TotalSeconds:F1} s of flight.");
    }

    /// <summary>Looks whether the last led shot hit, when it should have by now.</summary>
    public void Look()
    {
        if (_flying is not { } shot || _time.GetUtcNow() < shot.Arrives)
            return;
        _flying = null;
        _led++;
        // (Gone from the list is dead: it was in sight a moment ago.)
        if (_reader.ReadMonsters().FirstOrDefault(m => m.Id == shot.Target) is not { } now || now.LifePercent < (shot.Life ?? 100))
            _hit++;
        if (_led % 10 == 0)
            CombatLog.Line(_logger, $"Shots led at moving targets: {_hit} of {_led} hit.");
    }

    // How far the point is from the line their shot at the other would take.
    private static double Beside(Point from, Point through, Point at)
    {
        double lx = through.X - from.X, ly = through.Y - from.Y, length = Math.Sqrt(lx * lx + ly * ly);
        return length < 1 ? 0 : Math.Abs((at.X - from.X) * ly - (at.Y - from.Y) * lx) / length;
    }
}
