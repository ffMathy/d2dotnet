using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Overlay.Minimap;

/// <summary>
/// Fills the overlay's minimap (<see cref="OverlayScene.Map"/>): the level the character is in, from the generated map; its exits, waypoint and shrines; every chest, shrine, portal, monster and townsman
/// the game holds in memory now, however far off; and the paths the character follows, the whole of which is in sight as large as it goes (<see cref="MinimapZoom"/>).
/// </summary>
internal sealed class MinimapComposer : IOverlayContributor
{
    // A shrine of the generated map and the same one read from the game stand within this many subtiles.
    private const int SameSpot = 3;

    private readonly Func<GeneratedAct?> _act;
    private readonly Func<uint?> _seed;
    private readonly IRouteSource? _routes;
    private readonly Localization? _names;
    private readonly TimeProvider _time;
    // Ten times a second: the game itself moves its units 25 times a second.
    private readonly Throttled<MinimapScene?> _scene = new(TimeSpan.FromMilliseconds(100), null);
    private readonly MinimapZoom _zoom = new();
    private GeneratedAct? _spentIn;

    // The shrines used in this map: the game forgets an object once the character is far from it, and the generated map does not know.
    private readonly HashSet<Point> _spent = [];

    /// <summary>The minimap of the level the character is in.</summary>
    /// <param name="act">The act's generated map; null: not made yet.</param>
    /// <param name="seed">The seed of the game the character is in: a map of another game is not drawn.</param>
    /// <param name="routes">The paths the character follows; null: none are drawn.</param>
    /// <param name="names">The levels' and monsters' names; null: none are written.</param>
    /// <param name="time">The clock the paths' ages are counted by.</param>
    public MinimapComposer(Func<GeneratedAct?> act, Func<uint?> seed, IRouteSource? routes, Localization? names, TimeProvider time) =>
        (_act, _seed, _routes, _names, _time) = (act, seed, routes, names, time);

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Scene.Map = _scene.Get(context.Now, _ => Compose(context.State));
    }

    /// <summary>The minimap as <paramref name="state"/> has the game now; null while no character is read.</summary>
    public MinimapScene? Compose(IGameState state)
    {
        if ((state is CachedGameState cached ? cached.PlayerOrNull : state.Snapshot.Player) is not { } me)
            return null;
        var act = _act() is { } made && made.Seed == _seed() ? made : null;
        var level = act?.Find(me.Area) is { Collision: not null } found ? found : null;
        var routes = _routes?.Read();
        var now = _time.GetUtcNow().UtcDateTime;
        IReadOnlyList<Point> walk = routes is null ? [] : ShownRoutes.Walk(routes, me.Position, now);
        IReadOnlyList<Point> teleports = routes is null ? [] : ShownRoutes.Teleports(routes, me.Position, now);
        return new MinimapScene
        {
            Level = level,
            Beside = level is null ? [] : [.. level.Exits.Where(e => e.Kind == ExitKind.Seam).Select(e => act!.Find(e.Destination)).OfType<MapLevel>().Where(l => l.Collision is not null).Distinct()],
            Name = _names?[me.Area] ?? me.Area.ToString(),
            Me = me.Position,
            Walk = walk,
            Teleports = teleports,
            Frame = _zoom.Next(me.Area, me.Position, walk.Concat(teleports), (float)OverlayLayout.CardWidth / OverlayRenderer.MapHeight, now),
            Marks = [.. Marks(state, act, level).OrderBy(m => m.Kind)],
        };
    }

    private IEnumerable<MinimapMark> Marks(IGameState state, GeneratedAct? act, MapLevel? level)
    {
        if (!ReferenceEquals(act, _spentIn))
        {
            _spentIn = act;
            _spent.Clear();
        }

        var objects = state.Objects;
        _spent.UnionWith(objects.Where(o => o.IsShrine && !o.IsSelectable).Select(o => o.Position));
        var shrines = objects.Where(o => o.IsShrine && o.IsSelectable).Select(o => o.Position).ToList();
        if (level is not null)
        {
            // (A border is an exit at more than one spot: its name is written once.)
            foreach (var exit in level.Exits.DistinctBy(e => (e.Destination, e.Kind == ExitKind.Seam ? default : e.Position)))
                yield return new MinimapMark(MinimapKind.Exit, level.ToWorld(exit.Position), _names?[exit.Destination] ?? exit.Destination.ToString());
            foreach (var waypoint in level.Waypoints)
                yield return new MinimapMark(MinimapKind.Waypoint, level.ToWorld(waypoint.Position));
            shrines.AddRange(level.Shrines.Select(s => level.ToWorld(s.Position)).Where(at => !shrines.Exists(s => s.DistanceTo(at) <= SameSpot)));
        }

        foreach (var at in shrines.Where(at => !_spent.Any(s => s.DistanceTo(at) <= SameSpot)))
            yield return new MinimapMark(MinimapKind.Shrine, at);
        foreach (var thing in objects)
        {
            if (thing.IsPortal || thing.IsRedPortal)
                yield return new MinimapMark(MinimapKind.Portal, thing.Position);
            else if ((thing.IsChest || thing.IsSuperChest) && thing.IsSelectable)
                yield return new MinimapMark(MinimapKind.Chest, thing.Position);
        }

        foreach (var monster in state.Monsters)
        {
            if (Of(monster) is { } kind)
                yield return new MinimapMark(kind, monster.Position, kind is MinimapKind.Friend ? null : _names?[monster.Class]);
        }
    }

    /// <summary>How <paramref name="monster"/> is marked; null: not at all (dead, or nothing a player sees as one).</summary>
    internal static MinimapKind? Of(Monster monster) =>
        monster.IsFriendlyNpc ? MinimapKind.Npc
        : (monster.IsMercenary || monster.IsPet) && monster.GetStat(StatId.Life) > 0 ? MinimapKind.Friend
        : !monster.IsEnemy || monster.Class == MonsterId.POW ? null
        : monster.Type switch
        {
            MonsterType.Unique or MonsterType.SuperUnique => MinimapKind.Unique,
            MonsterType.Champion => MinimapKind.Champion,
            _ => MinimapKind.Monster,
        };
}
