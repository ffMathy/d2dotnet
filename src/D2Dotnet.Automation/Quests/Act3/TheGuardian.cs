using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of docs/architecture.md: the SampleBot's MephistoQuest and HellGateQuest (QuestsAct3.cs) moved verbatim onto
// QuestActivity: the moat trick is the MephistoMoatTactic beside it, the plain fight the ClearAreaQuest shape with the old
// quest's arguments (stage 54), the bot's calls the seams' (bot.Reader.ReadMenus the seam's ReadMenus, the cinematic's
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

    /// <summary>The quest through <paramref name="services"/> and <paramref name="acts"/>, the moat trick by <paramref name="moat"/>.</summary>
    public TheGuardian(QuestServices services, ILegacyActQuests acts, MephistoMoatTactic moat)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(moat);
        _moat = moat;
        _plain = new ClearAreaQuest(services, acts, QuestId.Act3TheGuardian, AreaId.DuranceOfHateLevel3, minimumLevel: 1, MonsterId.DeckardCain3,
            MonsterId.Mephisto);
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3TheGuardian;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.DeckardCain3];

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => _plain.IsDone(context);

    /// <summary>Mephisto, as the moat trick and the plain fight tell him.</summary>
    public static BossContext Mephisto(MainPlayer player) =>
        new(m => m.IsEnemy && m.Class == MonsterId.Mephisto, "Mephisto", player);

    /// <inheritdoc/>
    protected override void RunQuest(QuestContext q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        var mephisto = Mephisto(bot.Player());
        if (!_moat.CanUse(mephisto))
        {
            _plain.Run(q.Context);
            return;
        }

        q.Log("Act3TheGuardian: to Mephisto, for the moat trick.");
        bot.TravelTo(AreaId.DuranceOfHateLevel3);
        if (_moat.FightAtTheMoat(mephisto) == MoatOutcome.NotLured)
        {
            _plain.Run(q.Context);
            return;
        }

        Services.Clock.Sleep(TimeSpan.FromMilliseconds(2000), "MephistoQuest.Run");
        if (!IsDone(q.Context))
        {
            bot.TravelTo(bot.Town);
            bot.TalkTo(MonsterId.DeckardCain3, speech: 6);
        }

        q.Log(IsDone(q.Context) ? "Act3TheGuardian: the goal is met." : "Act3TheGuardian: the quest log has not moved on.");
    }
}

/// <summary>To Act 4 through the Hell Gate that opens by Mephisto's bridge once he is dead.</summary>
public sealed class HellGate : QuestActivity
{
    private readonly ILegacyActQuests _acts;

    /// <summary>The way through <paramref name="services"/> and <paramref name="acts"/>.</summary>
    public HellGate(QuestServices services, ILegacyActQuests acts)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        _acts = acts;
    }

    /// <inheritdoc/>
    public override string Title => "To Act 4 through the Hell Gate";

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3TheGuardian;

    /// <inheritdoc/>
    public override bool WaitsForGuideLevel => false;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => _acts.HasBeenInAct(ActId.Act4);

    /// <inheritdoc/>
    protected override void RunQuest(QuestContext q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        q.Log("To the Pandemonium Fortress through the Hell Gate.");
        bot.TravelTo(AreaId.DuranceOfHateLevel3);
        bool Through() => bot.ReadPlayer()?.Area != AreaId.DuranceOfHateLevel3 || _acts.ReadMenus().LoadingScreen;
        // Up to it until in sight (walking onto it takes her through: the act's closing cinematic then plays).
        if (bot.PresetPosition(ObjectId.HellGate) is { } gate)
            bot.WalkTo(gate, arriveWithin: 8,
                until: () => Through() || bot.ReadObjects().Any(o => o.Class == ObjectId.HellGate && bot.Player().Position.DistanceTo(o.Position) < 10));
        if (!Through())
            bot.UseObject(ObjectId.HellGate, until: Through);
        if (!_acts.WaitThroughCinematic(AreaId.PandemoniumFortress, seconds: 300))
            throw new NavigationStuckException("Could not take the Hell Gate.");
        bot.WaitForArea(AreaId.PandemoniumFortress, seconds: 20);
        bot.Proof("in the Pandemonium Fortress");
    }
}
