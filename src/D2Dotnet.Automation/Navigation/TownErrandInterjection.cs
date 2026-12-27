using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// An errand in town on the way through a level, once no monster is near: by portal to town and back through the same one. For a mercenary
/// who died, whose price is small change to the character (a pack that would have struck at two strikes at the character alone else), and for
/// healing potions, once hardly any are left.
/// </summary>
// (Aldren's died in the Crystalline Passage at 01:37:39 with 117,000 gold carried and a price of 2,430: two minutes on alone, then four Blood
// Lords of the Frozen River, 82 % to 42 % in two seconds, and out of the level; run3973, 24 December 2026. The levelling guides keep the
// mercenary alive all through Act 5: Maxroll's and Icy Veins'.)
public sealed class TownErrandInterjection : IInterjection
{
    private readonly Func<bool> _worthIt;
    private readonly Func<CancellationToken, Task<bool>> _fetch;
    private readonly HeartbeatPlayer _player;
    private readonly MonsterQueries _monsters;
    private readonly IWalkState _walk;
    private StepScope? _steps;

    /// <summary>Runs the errand by <paramref name="fetch"/> when <paramref name="worthIt"/> says so.</summary>
    /// <param name="worthIt">Whether the errand is due and no trip was made for it lately.</param>
    /// <param name="fetch">The trip: true when the character is back where they were.</param>
    /// <param name="player">The character.</param>
    /// <param name="monsters">The monsters near them.</param>
    /// <param name="walk">The retreat (no trip while retreating).</param>
    public TownErrandInterjection(Func<bool> worthIt, Func<CancellationToken, Task<bool>> fetch, HeartbeatPlayer player, MonsterQueries monsters, IWalkState walk)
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

    /// <summary>What the character goes to town for, as the panel tells it.</summary>
    public string For { get; init; } = "their mercenary";

    /// <summary>No monster within this many subtiles: the character comes back to this spot.</summary>
    public int Quiet { get; init; } = QuietWithin;

    /// <summary>What <see cref="Quiet"/> is when nothing else is said.</summary>
    public const int QuietWithin = 25;

    /// <summary>The same worked out anew each time the errand is due, by how badly it is needed (null: <see cref="Quiet"/>).</summary>
    public Func<int>? QuietNow { get; init; }

    /// <inheritdoc/>
    public int Priority => 600;

    /// <inheritdoc/>
    public bool Wants(InterjectionContext context)
    {
        var player = _player.Player();
        return !player.Area.IsTown() && !_walk.Retreating && _worthIt() && !_monsters.Enemies(player.Position, QuietNow?.Invoke() ?? Quiet).Any();
    }

    /// <inheritdoc/>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        await Steps.MarkAsync($"to town for {For}", cancellationToken).ConfigureAwait(false);
        await _fetch(cancellationToken).ConfigureAwait(false);
    }
}
