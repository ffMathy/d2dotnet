using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Runtime.CompilerServices;

namespace D2Dotnet.Automation.Interaction;

// Stage 33 of the architecture's migration: the SampleBot's Bot.UseNearbyObjects (Bot.Objects.cs), the chests and shrines near
// them, with the objects used already (_usedObjects) and the reaches (Bot.ObjectReach, ShrineReach), moved verbatim with
// their comments. The click is the ObjectInteractor's, what a chest drops the LootCollector's. The walk's
// ShrineAndChestInterjection runs it (stage 69, step 11: through INearbyObjects, which this implements; was the seam
// ILegacyWalk.UseNearbyObjects, which the bot forwarded here).
// The times are the clock's TimeProvider (the system's in the bot, so the same as DateTime.UtcNow).
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the retreat is the IWalkState's, the act's map the IActMap
// (the ActMapCache).

/// <summary>The chests and shrines near them: the chests opened when it is quiet, the shrines that help now used.</summary>
public sealed class ShrineUser : INearbyObjects, IObjectReach
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private readonly HeartbeatPlayer _player;
    private readonly MonsterQueries _monsters;
    private readonly IWalkState _walk;
    private readonly IActMap _act;
    private readonly IObjectUse _objects;
    private readonly INearbyLoot _loot;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    private readonly HashSet<UnitId> _usedObjects = [];

    /// <summary>Chests and shrines used through <paramref name="objects"/>, a chest's drop picked up by <paramref name="loot"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="monsters">The enemies near them.</param>
    /// <param name="walk">The retreat (nothing used while retreating).</param>
    /// <param name="act">The act's map (the level's chests and shrines).</param>
    /// <param name="objects">The click on a chest or shrine.</param>
    /// <param name="loot">The pick-up after a chest.</param>
    /// <param name="reader">The objects in sight and what lies on the ground.</param>
    /// <param name="clock">The wait for a chest's drop.</param>
    /// <param name="logger">The log lines.</param>
    public ShrineUser(HeartbeatPlayer player, MonsterQueries monsters, IWalkState walk, IActMap act, IObjectUse objects, INearbyLoot loot, GameReader reader,
        IGameClock clock, ILogger<ShrineUser>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(loot);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _walk, _act, _objects, _loot, _reader, _clock) = (player, walk, act, objects, loot, reader, clock);
        _monsters = monsters;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>How far off a chest or shrine is gone to on the way (farther while gold farming: chests are loot).</summary>
    public int ObjectReach { get; set; } = 12;

    /// <summary>How far off a shrine is gone to (a detour for an experience shrine is worth it).</summary>
    public int ShrineReach { get; set; } = 30;

    /// <summary>
    /// What the monsters near are to them (null: none at all may be within 8, nor 15 for a chest). With it, a chest is opened
    /// beside those that are no danger to them while the character does.
    /// </summary>
    public Engagement? Engagement { get; init; }

    /// <summary>
    /// Breaks the opening of a chest or shrine off (the wait for its lid, and for its drop) when their life falls fast or a
    /// danger comes near (null: never).
    /// </summary>
    public PerilWatch? Peril { get; init; }

    /// <summary>The hunt for gold its chests are told to (null: none).</summary>
    public GoldHunt? Hunt { get; init; }

    /// <summary>
    /// How many times <see cref="ObjectReach"/> a sparkling chest is gone for on a hunt for gold: its drop is several
    /// items, magic ones among them, where a plain one's is mostly gold or nothing (maxroll, "Lower Kurast"; the
    /// sparkling chests' study on the Blizzard forums).
    /// </summary>
    public const int SuperChestReach = 2;

    private bool Beset(MainPlayer player, Point spot, int range) =>
        (Engagement is { } e ? e.At(player, spot, 15, ThreatStay.Working).IsDanger : _monsters.Enemies(spot, range).Any()) || _monsters.OnTheMercenary(player).Count > 0
        || Peril?.StruckOfLate(player, Now(), _monsters) == true;

    /// <summary>A new game: its unit ids are other chests and shrines, none of them used.</summary>
    public void ForgetGame() => _usedObjects.Clear();

    // How long after the lid the first item may take to fall, and how long after one no other means that was all.
    // (Of 48 that gave something in run 2660 to 2706 the last lay there after 37 to 56 ms, a hidden stash's after 238 to 270.)
    // (Read again by kind, 290 drops of 14 December 2026: out of a chest, a stash or a body 36 to 56 ms after it opened, every
    // one of 270; out of the jungle's hidden ones 52 to 512. Each chest that held nothing had them standing the whole 400.)
    // (The game lays an open chest's drop whole: of 1081 drops up to 24 December 2026, 594 with several items, all but two that were no
    // hidden stash's lay there within 75 ms of the lid, those two after 77 and 109. So one frame more is looked after an item there, where
    // 150 ms had the character standing at every chest; what comes later still is seen by the look round for loot.)
    private static readonly TimeSpan DropBegins = TimeSpan.FromMilliseconds(120), HiddenDropBegins = TimeSpan.FromMilliseconds(400), DropOver = GameFrames.One, HiddenDropOver = TimeSpan.FromMilliseconds(150);

    private static bool IsHidden(ObjectId chest) => chest.ToString().Contains("StashObject", StringComparison.Ordinal);

    /// <summary>What the character is in the field for (null: every chest is opened); see <see cref="FieldMode.LeavesPlainChests"/>.</summary>
    public FieldMode? Field { get; init; }

    private void Log(string line) => InteractionLog.Line(_logger, line);

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// True when the shrine helps them now: a blessing (experience, skill, armor, combat, resistances, mana regeneration)
    /// only when none is on them (a new one replaces the old), but an experience shrine replaces any other; health, mana
    /// and refill when life or mana is low; never the harmful ones (fire, monster, exploding, poison) or the exchange
    /// and portal ones.
    /// </summary>
    public static bool Helps(ShrineType shrine, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var life = player.LifePercent ?? 100;
        var mana = player.ManaPercent ?? 100;
        var blessings = player.States.Where(s => s is >= StateId.ShrineArmor and <= StateId.ShrineExperience).ToList();
        return shrine switch
        {
            ShrineType.ExperienceShrine => !blessings.Contains(StateId.ShrineExperience),
            ShrineType.SkillShrine or ShrineType.ArmorShrine or ShrineType.CombatShrine
                or ShrineType.ResistFireShrine or ShrineType.ResistColdShrine or ShrineType.ResistLightningShrine
                or ShrineType.ResistPoisonShrine => blessings.Count == 0,
            ShrineType.ManaRegenShrine => blessings.Count == 0 || (mana < 75 && !blessings.Contains(StateId.ShrineExperience)),
            ShrineType.GemShrine => true,
            ShrineType.HealthShrine => life < 75,
            ShrineType.ManaShrine => mana < 75,
            ShrineType.RefillShrine => life < 75 || mana < 75,
            _ => false,
        };
    }

    /// <summary>
    /// Opens the chests within <see cref="ObjectReach"/> when no monster is within 15, and uses the shrines within
    /// <see cref="ShrineReach"/> that help now when no monster is within 8 (with <paramref name="shrinesOnly"/>, the
    /// shrines alone: travelling by teleport still takes them). A shrine's blessing (experience, skill, armor, combat,
    /// resistances, mana regeneration) only when none is on them (a new one replaces the old), but an experience shrine
    /// replaces any other; health, mana and refill when life or mana is low; never the harmful ones (fire, monster,
    /// exploding, poison) or the exchange and portal ones. What a chest drops is picked up after.
    /// </summary>
    public async Task UseNearbyObjectsAsync(bool shrinesOnly = false, CancellationToken cancellationToken = default)
    {
        var player = _player.Player();
        // (Not from within another's walk: the walk to a chest ran this again, and four chests were clicked in one
        // second, none waited for, their gold left lying. Stage 30: the walk's InterjectionRunner never starts the
        // ShrineAndChest interjection while it runs, which was the _usingObject flag here.)
        if (_walk.Retreating || player.Area.IsTown() || Beset(player, player.Position, 8))
            return;
        var chests = !shrinesOnly && !Beset(player, player.Position, 15);
        // (The shrines that help: Helps, above.)

        // A locked chest only with a key carried (the click uses it); without one it stays for later, not marked used.
        var hasKey = _reader.ReadInventory().KeyCount() > 0;
        // Only in the level the character stands in: the game shows the objects of the level beyond a seam too, and a chest just
        // over it (the Black Marsh's, a step into the Tamoe Highland) drew them back across, after which the way on to
        // the next warp was looked for in the level the character had left ("Could not find the entrance to PitLevel1", a town
        // portal and the waypoint, three times over in one run).
        var level = _act.Act[player.Area];
        bool InLevel(Point p) => level.ToLocal(p) is var local && level.Collision?.IsCovered(local.X, local.Y) != false;
        var target = _reader.ReadObjects()
            .Where(o => o.IsSelectable && !_usedObjects.Contains(o.Id) && InLevel(o.Position) && !NeverOpens(o, player.Area)
                        && (o.Shrine is { } shrine
                            ? player.Position.DistanceTo(o.Position) <= ShrineReach && Helps(shrine, player)
                            : chests && (o.IsSuperChest || o.IsChest && Field is not { LeavesPlainChests: true }) && player.Position.DistanceTo(o.Position) <= ObjectReach * (o.IsSuperChest && Hunt is { On: true } ? SuperChestReach : 1)
                              && (hasKey || (o.InteractType & InteractType.Locked) == 0)
                              && (Engagement is null || !Beset(player, o.Position, 15))))
            // An experience shrine before anything else.
            .OrderBy(o => o.Shrine == ShrineType.ExperienceShrine ? 0 : 1)
            .ThenBy(o => o.IsSuperChest && Hunt is { On: true } ? 0 : 1).ThenBy(o => player.Position.DistanceTo(o.Position))
            .FirstOrDefault();
        if (target is null)
            return;
        _usedObjects.Add(target.Id);
        using var atChest = target.Shrine is null ? Hunt?.Doing(HuntWork.Chests) : null;
        Log(target.Shrine is { } kind ? $"Using a {kind.GetName() ?? kind.ToString()}."
            : $"Opening a {((target.InteractType & InteractType.Locked) != 0 ? "locked " : "")}{target.Class}.");
        // That one object (not the nearest of its class), clicked until the game has it open: a click alone was taken for an
        // opened chest, and the drop of one that opened late, or not at all, was never seen (2026-12-14: 169 of 245 chests
        // of a day's runs gave them nothing). Then the drop waited for, counted from the lid, not from the click.
        // (2026-12-16: opening chests, monsters took them dangerously low: from the click until the drop is in, a peril breaks
        // it off, and the fight or the flight comes first.)
        // The opening is a run of the step scope (.claude/rules/flow-and-interrupts.md): the peril is asked at each of its marks and by the
        // wait for the lid, and the opening stops at the next mark once it has said why.
        var breakOff = Peril?.BreakOff(_player.Player, Now, () => !_walk.Retreating && Beset(_player.Player(), _player.Player().Position, 8));
        var run = await Steps.RunForAsync(async ct =>
        {
            await Steps.MarkAsync("", ct).ConfigureAwait(false);
            return await OpenAsync(target, breakOff, ct).ConfigureAwait(false);
        }, breakOff, cancellationToken).ConfigureAwait(false);
        var done = run.Result;
        if (done.BrokenOff)
        {
            Log($"Opening the {target.Class} broken off: {done.Why}.");
            return;
        }

        if (!run.Value)
            return;

        await _loot.PickUpNearbyAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // The chest in the Countess's own room opens at no click, though the game gives it as one that can be: 20 clicks from every side of
    // it in two runs, 14 s each time, where every other kind opened (run3805, run4024 20:32:37, 24 December 2026). Nothing read of it tells
    // it from the others, so it is named.
    private static bool NeverOpens(GameObject o, AreaId area) => o.Class == ObjectId.LargeChestR && area == AreaId.TowerCellarLevel5;

    // Clicks the object until the game has it open, and waits for a chest's drop, a mark at each point where a peril may
    // break it off; false when it did not open.
    private async Task<bool> OpenAsync(GameObject target, Func<string?>? breakOff, CancellationToken cancellationToken)
    {
        var opening = $"opening the {target.Class}";
        await Steps.MarkAsync(opening, cancellationToken).ConfigureAwait(false);
        var groundBefore = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Ground).Select(i => i.Id).ToHashSet();
        bool Used() => _reader.ReadObjects().FirstOrDefault(o => o.Id == target.Id) is not { IsSelectable: true };
        // (The wait for the lid ends on a peril too: the mark after it stops the opening.)
        if (!await _objects.UseObjectAsync(target.Class, until: breakOff is null ? Used : () => breakOff() is not null || Used(), only: target.Id, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await Steps.MarkAsync(opening, cancellationToken).ConfigureAwait(false);
        if (target.IsChest || target.IsSuperChest)
        {
            Hunt?.Opened();
            var (open, last) = (Now(), (DateTime?)null);
            var dropped = new List<Item>();
            var (begins, over) = IsHidden(target.Class) ? (HiddenDropBegins, HiddenDropOver) : (DropBegins, DropOver);
            while (last is { } since ? Now() - since < over : Now() - open < begins)
            {
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(30), "UseNearbyObjects", cancellationToken: cancellationToken).ConfigureAwait(false);
                await Steps.MarkAsync(opening, cancellationToken).ConfigureAwait(false);
                var more = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Ground && i.Position.DistanceTo(target.Position) <= 8 && groundBefore.Add(i.Id)).ToList();
                if (more.Count == 0)
                    continue;
                last = Now();
                dropped.AddRange(more);
            }

            Log(dropped.Count == 0 ? $"The {target.Class} held nothing."
                : $"The {target.Class} dropped {string.Join(", ", dropped.Select(i => i.Class))}, all there {(last!.Value - open).TotalMilliseconds:F0} ms after it opened.");
        }
        return true;
    }
}
