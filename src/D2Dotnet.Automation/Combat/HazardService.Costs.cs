using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// "General pathfinding with A* should penalize nodes and surrounding nodes to poison clouds and fire etc, so that the character tries to
// run outside of them generally (unless it's too far of a slowdown)" (the user, 14 December 2026).
public sealed partial class HazardService
{
    // How long one look at them holds: the paths of one round ask several times.
    private static readonly TimeSpan CostsHold = TimeSpan.FromMilliseconds(100);

    // A corpse blows up within a second of the death, and reaches 2 2/3 yards (four subtiles).
    private const int BlastReach = 4;
    private static readonly TimeSpan Dying = TimeSpan.FromSeconds(2);

    private GroundCosts? _costs;
    private (DateTime At, AreaId Area) _costsOf;
    private DateTime _explosiveSeen = DateTime.MinValue;

    /// <summary>
    /// What the dangerous ground near them costs a path, in steps the character would rather walk: by what it would take of their life, at
    /// their resistances and their speed (a harmless flicker next to nothing, a deadly wall a long way round), the most in it and
    /// less over the subtiles round it. Null when there is none, and in town.
    /// </summary>
    /// <param name="player">Them, as just read.</param>
    public GroundCosts? Costs(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Area.IsTown())
            return null;
        if (_costsOf.Area == player.Area && Now() - _costsOf.At < CostsHold)
            return _costs;
        _costsOf = (Now(), player.Area);
        return _costs = GroundCosts.Of([.. Hazards(player).Select(h => new DearPatch(h.Words.The, h.At, h.Reach, h.PerStep)), .. Blasts(player)]);
    }

    // Those that blow up as they die, dying now. (The corpses are read only where such a one was about.)
    private IEnumerable<DearPatch> Blasts(MainPlayer player)
    {
        if (Monsters is not { } monsters)
            return [];
        // (A fire enchanted unique, not its minions, who carry its modifiers: The Arreat Summit's monster bonuses.)
        bool Explodes(Monster m) => monsters.ExplodesOnDeath(m) || m.Type != MonsterType.Minion && m.Mods.Contains((int)MonsterMod.FireEnchanted);
        if (monsters.Enemies(player.Position, SeenWithin).Any(Explodes))
            _explosiveSeen = Now();
        else if (Now() - _explosiveSeen > Dying)
            return [];
        // (Mode 0: dying; 12, dead, is past it.)
        return _reader.ReadCorpses().Where(c => c.Mode == 0 && Explodes(c) && c.Position.DistanceTo(player.Position) <= SeenWithin)
            .Select(c => new DearPatch("the corpse about to blow up", c.Position, BlastReach, _price.OfBlast(BlastReach, player))).ToList();
    }
}
