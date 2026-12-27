using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Whether a cast clicked for has gone, looked for at each click: their mana fell by its cost, or the game began to make them wait for it
/// (<see cref="StateId.Cooldown"/>), which a mana potion drunk at the same moment does not hide.
/// </summary>
// (7 of the 13 Meteors "not cast, their mana did not fall" of run4028, 24 December 2026, had gone: the wait was on from the click the mana
// potion's gift showed at. Taken for uncast, the next was clicked for in vain, 13 clicks and 1.6 s before Lord De Seis at 21:59:08.)
internal sealed class CastSign
{
    private readonly double _cost;
    private readonly bool _cools;
    private bool _cooling;

    /// <summary>Looks from <paramref name="player"/>, as read before the first click, on.</summary>
    /// <param name="player">Them before the first click.</param>
    /// <param name="cost">What the cast costs.</param>
    /// <param name="cools">Whether the game makes them wait after it.</param>
    public CastSign(MainPlayer player, double cost, bool cools) =>
        (MostMana, _cost, _cools, _cooling) = (player.GetStat(StatId.Mana) ?? 0, cost, cools, Cooling(player));

    /// <summary>The most mana they had meanwhile: what they regain hides the cost from the mana they began with.</summary>
    public int MostMana { get; private set; }

    /// <summary>True when the cast has gone by <paramref name="now"/>.</summary>
    // (An eighth of the cost: a potion and the mercenary's Meditation gave back 18 of 26 between two looks, and Meditation alone 7 of Static Field's 9. Four of
    // the last five Static Fields "not cast" of run4228 had gone, mana 371 to 369, and two such in a row put the spell aside for 20 s; 27 December 2026.)
    public bool Went(MainPlayer now)
    {
        var mana = now.GetStat(StatId.Mana) ?? 0;
        MostMana = Math.Max(MostMana, mana);
        var began = _cools && !_cooling && Cooling(now);
        _cooling = Cooling(now);
        return began || MostMana - mana >= _cost / 8;
    }

    private static bool Cooling(MainPlayer player) => player.States.Contains(StateId.Cooldown);
}
