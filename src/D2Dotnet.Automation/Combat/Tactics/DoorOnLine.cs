using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the closed door of what stage 35 left as the SampleBot's LegacyFightTail
// (Bot.Fight.cs), moved verbatim with its comments; the door found is the tick's (FightContext.ClosedDoor), for
// LineOfSight: a door that could not be tried blocks the line there, as the old loop's local did.

/// <summary>A closed door on the line to the target, or beside them while their moves get no shot: opened first.</summary>
public sealed class DoorOnLine : IFightTactic
{
    private StepScope? _steps;
    private readonly GameReader _reader;
    private readonly DoorService _doors;

    /// <summary>Opens a door between them and the target through <paramref name="doors"/>.</summary>
    /// <param name="reader">The doors beside them.</param>
    /// <param name="doors">The door on the line, and its opening.</param>
    public DoorOnLine(GameReader reader, DoorService doors)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(doors);
        (_reader, _doors) = (reader, doors);
    }

    /// <inheritdoc/>
    public int Order => 1000;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    /// <summary>
    /// The closed door between them and the target this tick (on the line, or beside them while their moves get no shot),
    /// null when none; kept as the tick's <see cref="FightContext.ClosedDoor"/>.
    /// </summary>
    public GameObject? Find(FightContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var (player, monster) = (context.Player, context.Target);
        // A closed door on the line (the walking grid counts doors in sight as open): opened first, if it opens,
        // else the line is blocked (bolts burst on it: 19 casts at a ghoul behind one emptied their mana).
        var closedDoor = _doors.ClosedDoorOnLine(player.Position, monster.Position);
        // Or one beside them while their moves get no shot: the walk to a clear shot goes through its doorway (the
        // grid counts doors in sight as open) without the door being on the straight line (Tal Rasha's tombs: half
        // a minute pressed against it).
        if (closedDoor is null && session.MovesWithoutAttack >= 1)
            closedDoor = _reader.ReadObjects().Where(o => o.IsDoor && !DoorService.LeadsOut(o) && o.IsSelectable && _doors.DistanceTo(o, player.Position) <= 5)
                .MinBy(o => _doors.DistanceTo(o, player.Position));
        context.ClosedDoor = closedDoor;
        return closedDoor;
    }

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var player = context.Player;
        var closedDoor = Find(context);
        if (closedDoor is null || !_doors.CanTry(player.Area, closedDoor))
            return TacticResult.Pass;
        // (Stage 31: the opening, its wait and lines, and the door that does not open, are the DoorService's; its steps the fight's.)
        await _doors.OpenBetweenAsync(closedDoor, context.Session.Name, player.Area, context.Grid, cancellationToken).ConfigureAwait(false);
        return TacticResult.Handled;
    }
}
