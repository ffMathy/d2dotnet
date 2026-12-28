using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of the architecture's migration: the SampleBot's MephistoQuest and HellGateQuest (QuestsAct3.cs) moved verbatim onto
// QuestActivity: the moat trick is the MephistoMoatTactic beside it, the plain fight the ClearAreaQuest shape with the old
// quest's arguments (stage 54), the bot's calls became the seams' (bot.Reader.ReadMenus its ReadMenus, the cinematic's
// wait its default five minutes), Bot.Log the quest's logger, Stuck a NavigationStuckException, Clock.Sleep the services'
// clock with the same names.

/// <summary>
/// The Guardian: Mephisto in the Durance of Hate's third level. With a blink that crosses the water, the moat trick
/// (<see cref="MephistoMoatTactic"/>); otherwise (or when they will not be lured) the plain fight.
/// </summary>
public sealed class TheGuardian : QuestActivity
{
    private readonly MephistoMoatTactic _moat;
    private readonly ClearAreaQuest _plain;
    private readonly CouncilTactic _council;

    // How near the orb, beside the stairs down, the character stands with none of the council near to be past them.
    private const int AtTheStairs = 12;

    // From how near the orb one who walks runs for the stairs with the council about, the temple's edge, and at what life at least: the last two or three seconds of it are
    // under their blows. (At the edge the character stood four seconds at 100 % and waited for them to come, and lost it all fighting them; run4360 16:46:42-57.
    // The first of them is met farther out than the edge, 54 steps from the stairs, and kept the character there till they had to leave; run4361 16:59:30-46.)
    private const int RunFrom = 60, RunAbove = 85;

    /// <summary>The quest through <paramref name="services"/>, the moat trick by <paramref name="moat"/>.</summary>
    public TheGuardian(QuestServices services, MephistoMoatTactic moat)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(moat);
        _moat = moat;
        _council = new CouncilTactic(services);
        _plain = new ClearAreaQuest(services, QuestId.Act3TheGuardian, AreaId.DuranceOfHateLevel3, MonsterId.DeckardCain3,
            MonsterId.Mephisto);
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3TheGuardian;

    /// <inheritdoc/>
    public override bool HasBoss => true;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.DeckardCain3];

    /// <inheritdoc/>
    protected override int LogLineShown => 2;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => _plain.IsDone(context);

    /// <summary>Mephisto, as the moat trick and the plain fight tell them.</summary>
    public static BossContext Mephisto(MainPlayer player) =>
        new(m => m.IsEnemy && m.Class == MonsterId.Mephisto, "Mephisto", player);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        if (!await KillMephistoAsync(q, cancellationToken).ConfigureAwait(false))
            return;

        await WaitUntilCountedAsync(q.Context, cancellationToken).ConfigureAwait(false);
        if (!IsDone(q.Context))
        {
            await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
            await bot.TalkToAsync(MonsterId.DeckardCain3, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        q.Log(IsDone(q.Context) ? "Act3TheGuardian: the goal is met." : "Act3TheGuardian: the quest log has not moved on.");
    }

    // Down the stairs in Travincal without a fight, for a character who can hop, until the Durance's own waypoint is there to take: with the orb broken in an earlier game
    // they stand open, and a hop and a click go down.
    // (One hop from them at 100 % life the character stopped to fight the High Council, twice, and was driven home at 59 %: run4238 09:03:22 and 09:03:58,
    // 27 December 2026.)
    // One who walks fights them there as for the flail: in a game the orb was not broken in they stand before the stairs again, and with a portal standing for the
    // fight the dead stay dead over a flight home. (Walked in among them with none, Thornwyn left the game at each flight and met all of them alive again, five times in
    // six minutes; run4353 14:22:30-14:26:16, 28 December 2026.)
    private async Task PastTheCouncilAsync(CancellationToken cancellationToken)
    {
        var bot = Services;
        // (From the waypoint on as well: the second level is the way to Mephisto, not a level to clear, and their portal stands in the third from the first step in it, whose
        // guards are three of the council's kind. Into it for the first time with none open, and out of the game at 58 % life, all of the second level to cross again; run4373
        // 19:30:17-19:30:33, 28 December 2026.)
        RunThroughTheDurance(bot);

        // (Nor from town with their portal standing below: home from the Durance to heal, and by the waypoint to Travincal among what was left of the council,
        // run4358 16:15:03-16:16:10, 28 December 2026.)
        if (bot.Player() is var me && (InTheDurance(me.Area) || bot.Acts.PortalTo() is { } there && InTheDurance(there) || bot.HasWaypoint(me, AreaId.DuranceOfHateLevel2)))
            return;
        await bot.TravelAsync(AreaId.Travincal, cancellationToken).ConfigureAwait(false);
        if (bot.Acts.LeadOff?.Can() == true)
        {
            await bot.Bus.InvokeAsync(new Navigation.TravelTo(AreaId.DuranceOfHateLevel1, Fight: false), cancellationToken).ConfigureAwait(false);
            return;
        }

        // (Two levels down to the next waypoint, with the council at the start of them again in a new game.)
        // (Travincal itself as well: run through from their portal, not stood in.)
        bot.Acts.BehindABoss?.Invoke(AreaId.Travincal);
        bot.Acts.BehindABoss?.Invoke(AreaId.DuranceOfHateLevel1);
        double Off() => bot.PresetPosition(ObjectId.CompellingOrb) is { } orb ? bot.Player().Position.DistanceTo(orb) : double.PositiveInfinity;
        // (Not all of them have to fall: every visit took one of them with it and 7 to 10 s of the character's life, the stairs open all the while; run4360 16:38-16:44,
        // 28 December 2026. A run that fails ends as a fight does, by the portal behind.)
        bool CanRun() => Off() <= RunFrom && bot.Player() is var me && me.LifePercent >= RunAbove && !me.States.Any(DefaultSurvivalPolicy.DangerousCurses.Contains);
        // (Back through their portal by the stairs, healed: at once, not after a portal more.)
        if (!CanRun())
            await _council.FightUntilAsync(() => Off() <= AtTheStairs && !_council.OneNear() || CanRun(), allDeadIsEnough: true, runUp: true, cancellationToken).ConfigureAwait(false);
        if (!CanRun() || !_council.OneNear())
            return;
        QuestSteps.Log(bot.Logger, $"The stairs down {Off():0} off, at {bot.Player().LifePercent} % of their life: past the High Council without a fight.");
        await bot.Bus.InvokeAsync(new Navigation.TravelTo(AreaId.DuranceOfHateLevel1, Fight: false), cancellationToken).ConfigureAwait(false);
    }

    // For one who walks: past what stands in the last two levels, a portal along with them.
    internal static void RunThroughTheDurance(QuestServices bot)
    {
        if (bot.Acts.LeadOff?.Can() == true)
            return;
        bot.Acts.BehindABoss?.Invoke(AreaId.DuranceOfHateLevel2);
        bot.Acts.BehindABoss?.Invoke(AreaId.DuranceOfHateLevel3);
    }

    private static bool InTheDurance(AreaId area) => area is AreaId.DuranceOfHateLevel1 or AreaId.DuranceOfHateLevel2 or AreaId.DuranceOfHateLevel3;

    /// <summary>
    /// Mephisto killed: by the moat trick where the character can, else (or when they will not be lured) the plain fight;
    /// true when the moat trick fought them. Also the Hell Gate's, in a game where they live again.
    /// </summary>
    /// <param name="q">The quest's context.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public async Task<bool> KillMephistoAsync(QuestContext q, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        await PastTheCouncilAsync(cancellationToken).ConfigureAwait(false);
        var mephisto = Mephisto(bot.Player());
        if (!_moat.CanUse(mephisto))
        {
            await _plain.RunAsync(q.Context, cancellationToken).ConfigureAwait(false);
            return false;
        }

        q.Log("Act3TheGuardian: to Mephisto, for the moat trick.");
        await bot.TravelAsync(AreaId.DuranceOfHateLevel3, cancellationToken).ConfigureAwait(false);
        var outcome = MoatOutcome.NotLured;
        async Task<bool> AtTheMoat(Func<Monster, bool> alive)
        {
            outcome = await _moat.FightAtTheMoatAsync(new BossContext(alive, mephisto.Name, mephisto.Player), cancellationToken).ConfigureAwait(false);
            return outcome == MoatOutcome.Fought && !bot.ReadMonsters().Any(alive);
        }

        await bot.BossLoot.KillAsync(mephisto.IsBoss, mephisto.Name, AtTheMoat, cancellationToken).ConfigureAwait(false);
        if (outcome == MoatOutcome.NotLured)
        {
            await _plain.RunAsync(q.Context, cancellationToken).ConfigureAwait(false);
            return false;
        }

        return true;
    }
}

/// <summary>To Act 4 through the Hell Gate that opens by Mephisto's bridge once they are dead.</summary>
public sealed class HellGate : QuestActivity
{
    // Mephisto's fight, for a game where the gate is closed; null: the gate only taken where it stands.
    private readonly TheGuardian? _guardian;

    /// <summary>
    /// The way through <paramref name="services"/>; in a game where Mephisto lives again (the gate closed), they are killed by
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
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("To the Pandemonium Fortress through the Hell Gate.");
        // (In a later game than Mephisto's end the levels before the gate are full again, and nothing in them is what the character came for.)
        TheGuardian.RunThroughTheDurance(bot);
        await bot.TravelAsync(AreaId.DuranceOfHateLevel3, cancellationToken).ConfigureAwait(false);
        // (Through only on a read of another area or the loading screen: a read that found no player counted as through, and
        // the character pressed Space for a cinematic in Durance 3 until the stuck watch stopped them, 18 December 2026.)
        bool Through() => bot.ReadPlayer() is { } p && (p.Area != AreaId.DuranceOfHateLevel3 || Services.ReadMenus().LoadingScreen);
        // (On the walk there only another area counts: the loading flag comes up for a moment after a hop too, and the walk ended on it 2 s into
        // the level, out of the gate's sight. It was called closed, and Mephisto, dead in that game, looked for; run4162 11:37:52-11:37:59,
        // 26 December 2026.)
        bool Elsewhere() => bot.ReadPlayer() is { } p && p.Area != AreaId.DuranceOfHateLevel3;
        string Seen() => $"area {bot.ReadPlayer()?.Area.ToString() ?? "unread"}, loading screen {Services.ReadMenus().LoadingScreen}, " +
                         $"gates {string.Join(", ", bot.ReadObjects().Where(o => o.Class == ObjectId.HellGate).Select(o => $"at {o.Position} mode {o.Mode}"))}";
        // Up to it until in sight (walking onto it takes them through: the act's closing cinematic then plays).
        if (bot.PresetPosition(ObjectId.HellGate) is { } gate)
        {
            // (Run to, for one who walks: five of the council's kind fought on the way, cursed, and one blow of 52 % of their life; run4375 20:01:50-20:02:02, 28 December 2026.)
            if (bot.Acts.Past is { } past)
                await past.RunAsync(bot.Grid.GridHere(), gate, 8, "the Hell Gate", () => Elsewhere() || bot.ReadObjects().Any(o => o.Class == ObjectId.HellGate && bot.Player().Position.DistanceTo(o.Position) < 10), cancellationToken).ConfigureAwait(false);
            await bot.WalkAsync(gate, arriveWithin: 8, until: () => Elsewhere() || bot.ReadObjects().Any(o => o.Class == ObjectId.HellGate && bot.Player().Position.DistanceTo(o.Position) < 10), what: "the Hell Gate", cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        // The gate stands (open, mode 2) once Mephisto is dead, also in a later game after the quest is done (run3396: their
        // click on it took them through, Mephisto not killed in that game). Should none be there, they are killed first (the
        // bridge and the portal rise when they die: Diablo Wiki, Durance of Hate).
        bool GateInSight() => bot.ReadObjects().Any(o => o.Class == ObjectId.HellGate);
        q.Log($"By the Hell Gate's place: {Seen()}.");
        if (!Elsewhere() && !GateInSight() && _guardian is not null)
        {
            q.Log("The Hell Gate is closed in this game: Mephisto first.");
            await _guardian.KillMephistoAsync(q, cancellationToken).ConfigureAwait(false);
            if (bot.PresetPosition(ObjectId.HellGate) is { } opened)
            {
                await bot.WalkAsync(opened, arriveWithin: 8, until: () => Elsewhere() || GateInSight(), what: "the Hell Gate", cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }

        // (The loading flag also comes up for a moment at a click or a teleport: taken for the gate, the character pressed Space beside it
        // for five minutes, 19 December 2026. So the wait through the cinematic ends when the character has stood in the Durance with
        // the flag down for 75 frames of the game (3 s), and the gate is clicked again.)
        for (var attempt = 1; ; attempt++)
        {
            if (!Through())
                await bot.UseObjectAsync(ObjectId.HellGate, until: Through, cancellationToken: cancellationToken).ConfigureAwait(false);
            q.Log($"At the Hell Gate (attempt {attempt}): {Seen()}.");
            if (!Through())
                throw new NavigationStuckException("The Hell Gate could not be taken: none open where the character stands.");
            var stillHere = 0;
            bool NotTaken() => bot.ReadPlayer() is { Area: AreaId.DuranceOfHateLevel3 } && !Services.ReadMenus().LoadingScreen ? ++stillHere >= 75 : (stillHere = 0) > 0;
            if (await Services.Acts.Cinematics.WaitThroughCinematicAsync(AreaId.PandemoniumFortress, seconds: 300, done: NotTaken, cancellationToken: cancellationToken).ConfigureAwait(false)
                && !NotTakenYet())
                break;
            if (attempt >= 3)
                throw new NavigationStuckException("Could not take the Hell Gate.");
            q.Log("Not through the Hell Gate: the loading flag came and went with them still in the Durance; clicking it again.");
            bool NotTakenYet() => bot.ReadPlayer() is { Area: AreaId.DuranceOfHateLevel3 } && !Services.ReadMenus().LoadingScreen;
        }

        await bot.WaitForAreaAsync(AreaId.PandemoniumFortress, seconds: 20, cancellationToken: cancellationToken).ConfigureAwait(false);
        bot.Proof("in the Pandemonium Fortress");
    }
}
