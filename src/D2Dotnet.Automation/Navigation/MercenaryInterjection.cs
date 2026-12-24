using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// Fetches a mercenary who died on the way: to town by portal, brought back, and back through the same portal, when no monster is near and
/// their price is small change to the character. A pack that would have struck at two strikes at the character alone else.
/// </summary>
// (Aldren's died in the Crystalline Passage at 01:37:39 with 117,000 gold carried and a price of 2,430: two minutes on alone, then four Blood
// Lords of the Frozen River, 82 % to 42 % in two seconds, and out of the level; run3973, 24 December 2026. The levelling guides keep the
// mercenary alive all through Act 5: Maxroll's and Icy Veins'.)
public sealed class MercenaryInterjection : IInterjection
{
    private readonly Func<bool> _worthIt;
    private readonly Func<CancellationToken, Task<bool>> _fetch;
    private readonly HeartbeatPlayer _player;
    private readonly MonsterQueries _monsters;
    private readonly IWalkState _walk;
    private StepScope? _steps;

    /// <summary>Fetches them by <paramref name="fetch"/> when <paramref name="worthIt"/> says so.</summary>
    /// <param name="worthIt">Whether they are dead, their price is small change and no trip was made for them lately.</param>
    /// <param name="fetch">The trip: true when the character is back where they were.</param>
    /// <param name="player">The character.</param>
    /// <param name="monsters">The monsters near them.</param>
    /// <param name="walk">The retreat (no trip while retreating).</param>
    public MercenaryInterjection(Func<bool> worthIt, Func<CancellationToken, Task<bool>> fetch, HeartbeatPlayer player, MonsterQueries monsters, IWalkState walk)
    {
        ArgumentNullException.ThrowIfNull(worthIt);
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(walk);
        (_worthIt, _fetch, _player, _monsters, _walk) = (worthIt, fetch, player, monsters, walk);
    }

    /// <summary>The step scope its checkpoints are told in; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    /// <summary>No monster within this many subtiles: the character comes back to this spot.</summary>
    public int Quiet { get; init; } = 25;

    /// <inheritdoc/>
    public int Priority => 600;

    /// <inheritdoc/>
    public bool Wants(InterjectionContext context)
    {
        var player = _player.Player();
        return !player.Area.IsTown() && !_walk.Retreating && _worthIt() && !_monsters.Enemies(player.Position, Quiet).Any();
    }

    /// <inheritdoc/>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        await Steps.MarkAsync("to town for their mercenary", cancellationToken).ConfigureAwait(false);
        await _fetch(cancellationToken).ConfigureAwait(false);
    }
}
