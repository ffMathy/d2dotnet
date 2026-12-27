using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Moved verbatim from the SampleBot's Bot.PickUpCorpseAsync (Bot.Survival.cs) at stage 69 (step 5) of
// .claude/rules/design.md, with its comments: seven tries, a few steps off the corpse (the walk, else a plain step off), the
// click on it through memory, and on the fifth try searched for on the screen. What it asked of the bot is given to it: the
// reader, the grid of their level, them (Player), the left skill made Attack (the skill selection, was SkillBinder), the walk
// and the step, the clock, the clicks on units, the corpse's recovery and the failure picture. Its lines go through ILogger
// in the same words.

/// <summary>Picks up their corpse when one lies near (in town after a new game).</summary>
public sealed partial class CorpsePickup : ICorpsePickup
{
    private readonly GameReader _reader;
    private readonly WorldGrid _grid;
    private readonly Func<MainPlayer> _player;
    private readonly ISkillSelection _skills;
    private readonly Wolverine.IMessageBus _bus;
    private readonly IStraightWalk _walking;
    private readonly IGameClock _clock;
    private readonly IUnitClicks _clicks;
    private readonly CorpseRecovery _corpses;
    private readonly Action<string> _failure;
    private readonly ILogger _logger;

    /// <summary>The pickup of their corpse, clicked through <paramref name="clicks"/>.</summary>
    /// <param name="reader">The players (their corpse among them) and what the character wears.</param>
    /// <param name="grid">The walkable grid of their level.</param>
    /// <param name="player">Them, read anew.</param>
    /// <param name="skills">Makes Attack the left skill (a click on the corpse uses it).</param>
    /// <param name="bus">The walk to a few steps off the corpse.</param>
    /// <param name="walking">The plain step off it.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="clicks">The click on the corpse (through memory; on the screen at the fifth try).</param>
    /// <param name="corpses">The corpse's recovery, told when it is picked up.</param>
    /// <param name="failure">Logs a failure with a picture.</param>
    /// <param name="logger">Where its lines go.</param>
    public CorpsePickup(GameReader reader, WorldGrid grid, Func<MainPlayer> player, ISkillSelection skills, Wolverine.IMessageBus bus, IStraightWalk walking,
        IGameClock clock, IUnitClicks clicks, CorpseRecovery corpses, Action<string> failure, ILogger<CorpsePickup>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(walking);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(failure);
        (_reader, _grid, _player, _skills, _bus, _walking, _clock, _clicks, _corpses, _failure) =
            (reader, grid, player, skills, bus, walking, clock, clicks, corpses, failure);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Selects skills by their keys; none: the plain attack is looked for in the skill selection.</summary>
    public ISkillCaster? Caster { get; init; }

    /// <summary>Picks up the character's corpse when one lies near (in town after a new game).</summary>
    /// <param name="cancellationToken">Ends the walks and waits early.</param>
    public async Task PickUpCorpseAsync(CancellationToken cancellationToken = default)
    {
        var grid = _grid.GridHere(_player().Area);
        for (var attempt = 0; attempt < 7; attempt++)
        {
            if (_reader.ReadPlayers().FirstOrDefault(p => p.IsCorpse) is not { } corpse)
            {
                if (attempt > 0)
                {
                    Log(_logger, "The corpse is picked up.");
                    await _corpses.PickedUpAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                return;
            }

            // A click on the corpse uses the left skill on it: Attack, else the character throws or casts ("Not in town").
            // (By its key where it has one, a moment; else looked for in the skill selection.)
            if (attempt == 0 && _player().LeftSkill is not SkillId.AttackSkill
                && !(Caster is { } caster && await caster.SelectLeftAsync(SkillId.AttackSkill, SkillSelectTiming.InFight, "PickUpCorpse", cancellationToken).ConfigureAwait(false)))
                _skills.MakeLeftAttack();

            // A few steps from it, not on it: a new game puts the character on the corpse, and the cursor then finds
            // the character instead (another side each try).
            var here = _player().Position;
            if (here.DistanceTo(corpse.Position) is < 3 or > 5
                && grid.FindPathTo(here, p => p.DistanceTo(corpse.Position) is >= 3 and <= 5 && (attempt == 0 || p.DistanceTo(here) >= 2), maxLength: 200) is { Count: > 1 } way)
                await _bus.InvokeAsync(new Navigation.WalkTo(grid, way[^1], ArriveWithin: 1, Fight: true,
                    Until: () => attempt == 0 && _player().Position.DistanceTo(corpse.Position) is >= 3 and <= 5), cancellationToken).ConfigureAwait(false);
            // Still on it (no path found off it: 1.4 away for seven tries, the bot stopped twice): a plain step off, to a
            // walkable spot 4 to 6 away, another side each try.
            if (_player().Position.DistanceTo(corpse.Position) < 3)
            {
                var off = new[] { (5, 0), (0, 5), (-5, 0), (0, -5), (4, 4), (-4, -4), (4, -4), (-4, 4) }
                    .Skip(attempt).Concat(new[] { (5, 0), (0, 5), (-5, 0), (0, -5) })
                    .Select(d => new Point(corpse.Position.X + d.Item1, corpse.Position.Y + d.Item2))
                    .FirstOrDefault(grid.IsWalkable);
                if (off != default)
                {
                    Log(_logger, $"Standing on their corpse: stepping off to {off}.");
                    await _walking.MoveToAsync(off, cancellationToken: cancellationToken).ConfigureAwait(false);
                    // (Until the character is off it; 600 ms, the fixed wait it was, caps the step.)
                    await _clock.UntilAsync(() => _player().Position.DistanceTo(corpse.Position) >= 3, TimeSpan.FromMilliseconds(600), "PickUpCorpse",
                        cancellationToken).ConfigureAwait(false);
                }
            }

            // (From the third try, found on the screen: the hooked click left it lying under them five times over, two
            // runs in a row, and the bot stopped.)
            Log(_logger, $"Corpse: try {attempt + 1}, {_player().Position.DistanceTo(corpse.Position):F1} away{(attempt == 4 ? ", searched for on the screen" : "")}.; skills: left {_player().LeftSkill}, right {_player().RightSkill}.");
            if (attempt == 0)
                Log(_logger, $"Corpse: players {string.Join("; ", _reader.ReadPlayers().Select(p => $"{p.Name} {p.Id} at {p.Position} corpse {p.IsCorpse} mode {p.Mode}"))}; the character wears {_reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Equipped)} items.");
            if (await _clicks.ClickAsync(new UnitRef(UnitType.Player, corpse.Id, corpse.Position, "Corpse", null, (0, -15)), onScreen: attempt == 4, cancellationToken: cancellationToken).ConfigureAwait(false))
                // (Until the corpse is gone, picked up; a second, the fixed wait it was, caps a click that did not take.)
                await _clock.UntilAsync(() => !_reader.ReadPlayers().Any(p => p.IsCorpse), TimeSpan.FromSeconds(1), "PickUpCorpse", cancellationToken).ConfigureAwait(false);
            // (What the character cannot put on goes to the bag, and stays on the corpse when the bag has no room: no click changes that, only a town
            // visit's sale. Their body armour lay there through 28 clicks and the character left for Hell's Jail without it; run4191
            // 22:55:56-22:58:25, 26 December 2026.)
            if (_reader.ReadPlayers().Any(p => p.IsCorpse) && NoRoomForTheRest(_reader.ReadInventory().Items))
            {
                Log(_logger, "What is left on the corpse has no room in the bag: picked up once room is made.");
                return;
            }
        }

        if (_reader.ReadPlayers().Any(p => p.IsCorpse))
            _failure("Could not pick up the corpse.");
        else
        {
            Log(_logger, "The corpse is picked up.");
            await _corpses.PickedUpAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether what is still on the corpse may lie there for want of room: the character wears what came off it, and the bag has no room for the
    /// biggest piece of gear.
    /// </summary>
    internal static bool NoRoomForTheRest(IReadOnlyList<Item> items) =>
        items.Any(i => i.Location == ItemLocation.Equipped) && !Items.InventoryRoom.HasReserve(items);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
