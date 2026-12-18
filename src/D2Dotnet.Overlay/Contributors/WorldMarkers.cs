using D2Dotnet.Game;

namespace D2Dotnet.Overlay.Contributors;

// Moved from GoalHost.Run.cs (Overlay.Me, Overlay.Enemies and their InClient) at stage 68 of the architecture's migration. The
// monsters are the bot's Enemies(me.Position, 30) (MonsterQueries.Enemies), read from the overlay's own game state.

/// <summary>
/// Where she stands (the halo round her) and the monsters near her (a ring on each), in the overlay's pixels; the
/// monsters read ten times a second at most, none in town.
/// </summary>
public sealed class WorldMarkers : IOverlayContributor
{
    /// <summary>How far from her a monster is marked, in subtiles.</summary>
    public const int Range = 30;

    private readonly IOverlayProjection _projection;
    private readonly Throttled<int> _panelShift = new(TimeSpan.FromMilliseconds(100), 0);
    private readonly Throttled<IReadOnlyList<(int X, int Y)>> _enemies = new(TimeSpan.FromMilliseconds(100), []);

    /// <summary>The markers placed by <paramref name="projection"/>.</summary>
    public WorldMarkers(IOverlayProjection projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        _projection = projection;
    }

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var me = context.Player;
        context.Scene.Me = me is null ? null : InClient(context, me.Position, me.Position);
        context.Scene.Enemies = _enemies.Get(context.Now, _ =>
        {
            if (me is null || me.Area.IsTown())
                return [];
            // (Not the barbarians freed from their cages in the Frigid Highlands, POW: MonsterQueries.Enemies leaves them out.)
            return context.State.Monsters.Where(m => m.IsEnemy && m.Class != MonsterId.POW && me.Position.DistanceTo(m.Position) <= Range)
                .OrderBy(m => me.Position.DistanceTo(m.Position))
                .Select(m => InClient(context, me.Position, m.Position)).ToList();
        });
    }

    // Where she stands and the monsters near her, in the client's pixels. (A side panel open moves her view: the inventory
    // or skill tree on the right puts her left of the middle by a third of the height, a panel on the left puts her right
    // of it; both, in the middle again. Without this the halo and the rings stood a third of a screen away from her while
    // the inventory was open.)
    private (int X, int Y) InClient(OverlayContext context, Point player, Point target)
    {
        var shift = _panelShift.Get(context.Now, _ => PanelShift(context.State.Menus));
        var (x, y) = _projection.ToClient(player, target);
        return (x + shift * (int)(_projection.ClientHeight * 0.32), y);
    }

    /// <summary>Which way the open side panels move her view: -1 left (a panel on the right), 1 right, 0 none or both.</summary>
    public static int PanelShift(OpenMenus menus)
    {
        var right = menus.Inventory || menus.SkillTree;
        var left = menus.Character || menus.Stash || menus.NpcShop || menus.Cube || menus.QuestLog;
        return (left ? 1 : 0) - (right ? 1 : 0);
    }
}
