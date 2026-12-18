using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of docs/architecture.md: the SampleBot's MephistoQuest and HellGateQuest (QuestsAct3.cs) moved verbatim onto
// QuestActivity: the moat trick is the MephistoMoatTactic beside it, the plain fight the ClearAreaQuest shape with the old
// quest's arguments (stage 54), the bot's calls became the seams' (bot.Reader.ReadMenus its ReadMenus, the cinematic's
// wait its default five minutes), Bot.Log the quest's logger, Stuck a NavigationStuckException, Clock.Sleep the services'
// clock with the same names.

/// <summary>
/// The Guardian: Mephisto in the Durance of Hate's third level. With a blink that crosses the water, the moat trick
/// (<see cref="MephistoMoatTactic"/>); otherwise (or when he will not be lured) the plain fight.
/// </summary>
public sealed class TheGuardian : QuestActivity
{
    private readonly MephistoMoatTactic _moat;
    private readonly ClearAreaQuest _plain;

    /// <summary>The quest through <paramref name="services"/>, the moat trick by <paramref name="moat"/>.</summary>
    public TheGuardian(QuestServices services, MephistoMoatTactic moat)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(moat);
        _moat = moat;
        _plain = new ClearAreaQuest(services, QuestId.Act3TheGuardian, AreaId.DuranceOfHateLevel3, minimumLevel: 1, MonsterId.DeckardCain3,
            MonsterId.Mephisto);
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3TheGuardian;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.DeckardCain3];

    /// <inheritdoc/>
    protected override int LogLineShown => 2;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => _plain.IsDone(context);

    /// <summary>Mephisto, as the moat trick and the plain fight tell him.</summary>
    public static BossContext Mephisto(MainPlayer player) =>
        new(m => m.IsEnemy && m.Class == MonsterId.Mephisto, "Mephisto", player);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        var lured = new StrongBox<bool>();
        await foreach (var mark in KillMephisto(q, lured)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!lured.Value)
            yield break;

        await WaitUntilCountedAsync(q.Context, cancellationToken).ConfigureAwait(false);
        if (!IsDone(q.Context))
        {
            await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.TalkTo(MonsterId.DeckardCain3, new StrongBox<bool>(), 6)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        q.Log(IsDone(q.Context) ? "Act3TheGuardian: the goal is met." : "Act3TheGuardian: the quest log has not moved on.");
    }

    /// <summary>
    /// Mephisto killed: by the moat trick where she can, else (or when he will not be lured) the plain fight;
    /// <paramref name="lured"/> true when the moat trick fought him. Also the Hell Gate's, in a game where he lives again.
    /// </summary>
    /// <param name="q">The quest's context.</param>
    /// <param name="lured">Set when the moat trick fought him.</param>
    public Routine KillMephisto(QuestContext q, StrongBox<bool> lured)
    {
        ArgumentNullException.ThrowIfNull(q);
        ArgumentNullException.ThrowIfNull(lured);
        return ct => KillMephistoCore(q, lured, ct);
    }

    private async IAsyncEnumerable<RoutineMark> KillMephistoCore(QuestContext q, StrongBox<bool> lured, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = Services;
        var mephisto = Mephisto(bot.Player());
        if (!_moat.CanUse(mephisto))
        {
            await foreach (var mark in _plain.Run(q.Context)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            yield break;
        }

        q.Log("Act3TheGuardian: to Mephisto, for the moat trick.");
        await foreach (var mark in bot.Travel(AreaId.DuranceOfHateLevel3)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        var outcome = new StrongBox<MoatOutcome>(MoatOutcome.NotLured);
        Routine AtTheMoat(Func<Monster, bool> alive, StrongBox<bool> dead) =>
            _moat.FightAtTheMoat(new BossContext(alive, mephisto.Name, mephisto.Player), outcome)
                .Then(Routines.Do("", _ => { dead.Value = outcome.Value == MoatOutcome.Fought && !bot.ReadMonsters().Any(alive); return Task.CompletedTask; }));
        await foreach (var mark in bot.BossLoot.Kill(mephisto.IsBoss, mephisto.Name, AtTheMoat, new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (outcome.Value == MoatOutcome.NotLured)
        {
            await foreach (var mark in _plain.Run(q.Context)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            yield break;
        }

        lured.Value = true;
    }
}

/// <summary>To Act 4 through the Hell Gate that opens by Mephisto's bridge once he is dead.</summary>
public sealed class HellGate : QuestActivity
{
    // Mephisto's fight, for a game where the gate is closed; null: the gate only taken where it stands.
    private readonly TheGuardian? _guardian;

    /// <summary>
    /// The way through <paramref name="services"/>; in a game where Mephisto lives again (the gate closed), he is killed by
    /// <paramref name="guardian"/>'s fight first.
    /// </summary>
    public HellGate(QuestServices services, TheGuardian guardian)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(guardian);
        _guardian = guardian;
    }

    /// <summary>The way through <paramref name="services"/>, the gate only taken where it stands (no fight for it).</summary>
    public HellGate(QuestServices services)
        : base(services)
    {
    }

    /// <inheritdoc/>
    public override string Title => "To Act 4 through the Hell Gate";

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3TheGuardian;

    /// <inheritdoc/>
    public override string LogName => "Act3HellGate";

    /// <inheritdoc/>
    public override bool IsErrand => true;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => Services.HasBeenInAct(ActId.Act4);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("To the Pandemonium Fortress through the Hell Gate.");
        await foreach (var mark in bot.Travel(AreaId.DuranceOfHateLevel3)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        // (Through only on a read of another area or the loading screen: a read that found no player counted as through, and
        // she pressed Space for a cinematic in Durance 3 until the stuck watch stopped her, 18 December 2026.)
        bool Through() => bot.ReadPlayer() is { } p && (p.Area != AreaId.DuranceOfHateLevel3 || Services.ReadMenus().LoadingScreen);
        string Seen() => $"area {bot.ReadPlayer()?.Area.ToString() ?? "unread"}, loading screen {Services.ReadMenus().LoadingScreen}, " +
                         $"gates {string.Join(", ", bot.ReadObjects().Where(o => o.Class == ObjectId.HellGate).Select(o => $"at {o.Position} mode {o.Mode}"))}";
        // Up to it until in sight (walking onto it takes her through: the act's closing cinematic then plays).
        if (bot.PresetPosition(ObjectId.HellGate) is { } gate)
        {
            await foreach (var mark in bot.Walk(gate, arriveWithin: 8,
                until: () => Through() || bot.ReadObjects().Any(o => o.Class == ObjectId.HellGate && bot.Player().Position.DistanceTo(o.Position) < 10), what: "the Hell Gate")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
        // The gate opens (the bridge rises, the red portal stands) only when Mephisto dies, in each game: in a new game he
        // lives again and there is none, until he is killed once more (Diablo Wiki, Durance of Hate; Twinfinite, how to get
        // to Act 4). She walked one hop, found no gate, and pressed Space for a cinematic for minutes (18 December 2026).
        bool GateInSight() => bot.ReadObjects().Any(o => o.Class == ObjectId.HellGate);
        q.Log($"By the Hell Gate's place: {Seen()}.");
        if (!Through() && !GateInSight() && _guardian is not null)
        {
            q.Log("The Hell Gate is closed in this game: Mephisto first.");
            await foreach (var mark in _guardian.KillMephisto(q, new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (bot.PresetPosition(ObjectId.HellGate) is { } opened)
            {
                await foreach (var mark in bot.Walk(opened, arriveWithin: 8, until: () => Through() || GateInSight(), what: "the Hell Gate")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }
        }

        if (!Through())
            await foreach (var mark in bot.UseObject(ObjectId.HellGate, new StrongBox<bool>(), until: Through)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        // (The cinematic is waited through only once she went through: with no gate taken, Space was pressed for five minutes.)
        q.Log($"At the Hell Gate: {Seen()}.");
        if (!Through())
            throw new NavigationStuckException("The Hell Gate could not be taken: none open where she stands.");
        if (!await Services.WaitThroughCinematicAsync(AreaId.PandemoniumFortress, seconds: 300, cancellationToken: cancellationToken).ConfigureAwait(false))
            throw new NavigationStuckException("Could not take the Hell Gate.");
        await bot.WaitForAreaAsync(AreaId.PandemoniumFortress, seconds: 20, cancellationToken: cancellationToken).ConfigureAwait(false);
        bot.Proof("in the Pandemonium Fortress");
    }
}
