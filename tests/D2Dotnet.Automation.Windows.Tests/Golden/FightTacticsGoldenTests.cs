using D2Dotnet.Automation.Tests.Diagnostics;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 35 of the architecture's migration: which rule of the fight loop fires on a tick. At each recorded fight, for the
/// monsters nearest them (as recorded, and with their cursed by Amplify Damage, the curse's rule), the first tick of a
/// fight of each runs the <see cref="FightEngine"/>'s tactics as the bot builds them (Bot.Combat.cs), over the replayed
/// game, with the moves and teleports kept rather than made; the rest of the old loop (the SampleBot's LegacyFightTail)
/// stands in as "the rest". The golden file <c>FightTactics.txt</c> holds the tactic that handled the tick, what it made
/// of it and the moves it asked for: a later stage that splits the rest (stage 36) or reorders a rule shows here.
/// Stage 36 split the rest into PressingAttacker, DoorOnLine, LineOfSight, Approach, Kite, ArmsLengthAttacker, ClearLine,
/// NoDamageReposition, CasterMeleeGiveUp and AttackTarget: the first file is still checked with the rest standing in for
/// them (the first eight rules equal), and <c>FightTacticsSplit.txt</c> holds the same ticks run by the whole chain as the
/// bot builds it, with the attacks kept too (the target, and the skill the bot's attack would choose) and a door that
/// would be opened kept: which of the split rules handles each tick, for a later stage to keep.
/// </summary>
public sealed class FightTacticsGoldenTests
{
    [GoldenFact]
    public async Task The_same_rule_fires_on_the_same_tick()
    {
        var lines = new List<string>();
        foreach (var moment in GoldenMoments.All.Where(m => m.Kind == "fight"))
        {
            foreach (var (variant, player) in new[]
                     {
                         ("as recorded", moment.Player),
                         ("cursed", moment.Player with { States = [.. moment.Player.States, StateId.AmplifyDamage] }),
                     })
            {
                var test = GoldenServices.At(moment);
                test.Source.Player = player;
                var bot = test;
                lines.Add($"{moment}, {variant}: life {player.LifePercent}%, mana {player.GetStat(StatId.Mana)}");
                foreach (var target in bot.Get<MonsterQueries>().Enemies(player.Position, 30).Take(4).ToList())
                {
                    var kept = new Kept(bot);
                    var engine = kept.Engine(bot, bot.Get<GameReader>());
                    var now = kept.Clock.Time.GetUtcNow().UtcDateTime;
                    var session = new FightSession(target.Id, target, target.Class.ToString(), now, now.AddSeconds(12));
                    var before = kept.Reporter.Step;
                    var (by, result) = await engine.TickAsync(new FightContext(session, player, target, bot.GridHere));
                    lines.Add($"  {target.Type} {target.Class} {target.Id.Value} at {F(target.Position.DistanceTo(player.Position))}, life {target.LifePercent}%, "
                              + $"mods [{string.Join(",", target.Mods)}]: {(by is null ? "none" : by is Rest ? "the rest" : by.GetType().Name)} "
                              + $"{result.Verdict}{(result.Outcome is { } outcome ? $" ({outcome})" : "")}"
                              + (kept.Moves.Count > 0 ? $"; {string.Join(", ", kept.Moves)}" : "")
                              + (kept.Said(before) is { Length: > 0 } step ? $"; step \"{step}\"" : ""));
                }
            }
        }

        GoldenFile.Verify("FightTactics", lines);
    }

    [GoldenFact]
    public async Task The_split_rest_fires_on_the_same_tick()
    {
        var lines = new List<string>();
        foreach (var moment in GoldenMoments.All.Where(m => m.Kind == "fight"))
        {
            foreach (var (variant, player) in new[]
                     {
                         ("as recorded", moment.Player),
                         ("cursed", moment.Player with { States = [.. moment.Player.States, StateId.AmplifyDamage] }),
                     })
            {
                var test = GoldenServices.At(moment);
                test.Source.Player = player;
                var bot = test;
                lines.Add($"{moment}, {variant}: life {player.LifePercent}%, mana {player.GetStat(StatId.Mana)}");
                foreach (var target in bot.Get<MonsterQueries>().Enemies(player.Position, 30).Take(4).ToList())
                {
                    var kept = new Kept(bot);
                    var engine = kept.WholeEngine(bot, bot.Get<GameReader>());
                    var now = kept.Clock.Time.GetUtcNow().UtcDateTime;
                    var session = new FightSession(target.Id, target, target.Class.ToString(), now, now.AddSeconds(12));
                    var before = kept.Reporter.Step;
                    var (by, result) = await engine.TickAsync(new FightContext(session, player, target, bot.GridHere));
                    lines.Add($"  {target.Type} {target.Class} {target.Id.Value} at {F(target.Position.DistanceTo(player.Position))}, life {target.LifePercent}%, "
                              + $"mods [{string.Join(",", target.Mods)}]: {(by is null ? "none" : by is KeptDoor ? nameof(DoorOnLine) : by is ForCombatKinds gated ? gated.Inner.GetType().Name : by.GetType().Name)} "
                              + $"{result.Verdict}{(result.Outcome is { } outcome ? $" ({outcome})" : "")}"
                              + (kept.Moves.Count > 0 ? $"; {string.Join(", ", kept.Moves)}" : "")
                              + (kept.Said(before) is { Length: > 0 } step ? $"; step \"{step}\"" : ""));
                }
            }
        }

        GoldenFile.Verify("FightTacticsSplit", lines);
    }

    private static string F(double value) => Math.Round(value, 2).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The rest of the old loop: it handles any tick the moved tactics leave.</summary>
    private sealed class Rest : IFightTactic
    {
        public int Order => 10_000;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

        public TacticResult Try(FightContext context) => TacticResult.Handled;
    }

    /// <summary>The DoorOnLine with the door's opening kept, not made (the door found as the tactic finds it).</summary>
    private sealed class KeptDoor(DoorOnLine real, D2Dotnet.Automation.Navigation.DoorService doors, List<string> moves) : IFightTactic
    {
        public int Order => real.Order;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

        public TacticResult Try(FightContext context)
        {
            if (real.Find(context) is not { } door || !doors.CanTry(context.Player.Area, door))
                return TacticResult.Pass;
            moves.Add($"open the {door.Class} at {door.Position}");
            return TacticResult.Handled;
        }
    }

    /// <summary>The fight's parts over the replayed bot, the moves it asks for kept, not made.</summary>
    // (Stage 69, step 10: the ILegacyFight seam retired; it keeps the walk straight at a spot, the pictures (through a real
    // ProofTrail), the survival check and the mercenary's kind the fight asks of the roles, the casts' mana the bot's SkillMana.)
    private sealed class Kept : IStraightWalk, IFieldUpkeep, IMercenaryKindCheck, IScreenshots, IMovement, IAttackStrategy
    {
        private readonly GoldenServices bot;

        public Kept(GoldenServices bot)
        {
            this.bot = bot;
            var events = new AutomationEventBus();
            events.Subscribe<KeyMoment>(e => Moves.Add($"picture \"{e.Moment}\""));
            Proof = new ProofTrail(this, events, new AreaArrivalGuard(events));
        }

        /// <summary>The trail the fight's pictures go through (none running: each key moment kept as a move).</summary>
        public ProofTrail Proof { get; }

        public FakeClock Clock { get; } = new();

        public TellingReporter Reporter { get; } = new();

        // What the tick said: the last step told in it, not the one from before it that the runner puts back at its end.
        public string Said(string before) => Reporter.Told.LastOrDefault(s => s != before) ?? "";

        public List<string> Moves { get; } = [];

        /// <summary>The tactics as Bot.Fights builds them, in the same order, with the rest last.</summary>
        public FightEngine Engine(GoldenServices of, GameReader reader)
        {
            var monsters = of.Get<MonsterQueries>();
            var blacklist = new TargetBlacklist(Clock);
            var hazards = new HazardService(reader, of.Get<HeartbeatPlayer>(), of.Get<IPlayerGrid>(), this, Reporter, Clock);
            return new FightEngine(reader, GoldenGame.Install!.Data, monsters, blacklist, of.Get<HeartbeatPlayer>(), of.Get<IPlayerGrid>(), Proof, this, new Lazy<IFieldUpkeep>(() => this),
                new Lazy<IMercenaryKindCheck>(() => this), this, Reporter, Clock,
            [
                new LightningDodge(hazards),
                new FireStep(hazards),
                new ImmuneTarget(monsters),
                new CurseEvasion(monsters, hazards, of.Get<IActMap>(), this, Reporter, Clock),
                new SummonerPriority(monsters, blacklist),
                new BossKite(monsters, this, of.Get<HeartbeatPlayer>(), Reporter),
                new DiabloBeamDodge(hazards, new VitalsHistory(), Proof, this, Reporter, Clock),
                new AvoidRetaliation(monsters, this, Reporter),
                new Rest(),
            ]);
        }

        /// <summary>The whole chain as Bot.Fights builds it, the attacks and a door's opening kept.</summary>
        public FightEngine WholeEngine(GoldenServices of, GameReader reader)
        {
            var monsters = of.Get<MonsterQueries>();
            var blacklist = new TargetBlacklist(Clock);
            var hazards = new HazardService(reader, of.Get<HeartbeatPlayer>(), of.Get<IPlayerGrid>(), this, Reporter, Clock);
            var positioning = new RangedPositioning(hazards, of.Get<HeartbeatPlayer>(), of.Get<IActMap>());
            var hop = of.Get<TeleportPlanner>().Options.Hop;
            return new FightEngine(reader, GoldenGame.Install!.Data, monsters, blacklist, of.Get<HeartbeatPlayer>(), of.Get<IPlayerGrid>(), Proof, this, new Lazy<IFieldUpkeep>(() => this),
                new Lazy<IMercenaryKindCheck>(() => this), this, Reporter, Clock,
            [
                new LightningDodge(hazards),
                new FireStep(hazards),
                new ImmuneTarget(monsters),
                new CurseEvasion(monsters, hazards, of.Get<IActMap>(), this, Reporter, Clock),
                new SummonerPriority(monsters, blacklist),
                new BossKite(monsters, this, of.Get<HeartbeatPlayer>(), Reporter),
                new DiabloBeamDodge(hazards, new VitalsHistory(), Proof, this, Reporter, Clock),
                // (Stage 43: a ranged build's tactics gated by their style, MoveIntoReach and LayTraps beside them, as Bot.Fights
                // has them; for the Fire Sorceress each gate lets its tactic through and the new ones pass.)
                new ForCombatKinds(new AvoidRetaliation(monsters, this, Reporter), null, ForCombatKinds.RangedKinds),
                new PressingAttacker(monsters, this, Clock),
                new KeptDoor(new DoorOnLine(reader, of.Get<DoorService>()), of.Get<DoorService>(), Moves),
                new ForCombatKinds(new LineOfSight(monsters, positioning, this, Reporter, hop), null, ForCombatKinds.RangedKinds),
                new Approach(monsters, of.Get<HeartbeatPlayer>(), this, this, Reporter, hop),
                new MoveIntoReach(this, of.Get<HeartbeatPlayer>(), Reporter),
                new ForCombatKinds(new Kite(monsters, hazards, new FlinchWatch(Clock.Time), this, of.Get<IActMap>(), Reporter, Clock), null, ForCombatKinds.RangedKinds),
                new ArmsLengthAttacker(monsters, this, Clock),
                new ForCombatKinds(new ClearLine(monsters, positioning, this, this, Reporter, Clock), null, ForCombatKinds.RangedKinds),
                new NoDamageReposition(monsters, this, Reporter, Clock),
                new CasterMeleeGiveUp(monsters, this, of.Get<IActMap>()),
                new LayTraps(reader, bot.Get<SkillMana>(), new SkillCast(new NoKeys(), bot.Get<IScreenAim>(), bot.Get<IUnitTargeter>(), bot.Get<SkillKeyBinder>(), new RecordingGameInput(), Clock), Clock, Reporter),
                new AttackTarget(this, Reporter, Clock),
            ]);
        }

        // ---- IAttackStrategy (the bot's choice, the attack kept) ----

        public IReadOnlyList<SkillId> RequiredSkills => bot.Get<IAttackStrategy>().RequiredSkills;

        public SkillId? Choose(MainPlayer player, Monster? target = null) => bot.Get<IAttackStrategy>().Choose(player, target);

        public bool StopsAtFirstHit(MainPlayer player) => bot.Get<IAttackStrategy>().StopsAtFirstHit(player);

        public StatId? ResistanceAgainst(MainPlayer player) => bot.Get<IAttackStrategy>().ResistanceAgainst(player);

        public bool CanHurt(MainPlayer player, Monster target) => bot.Get<IAttackStrategy>().CanHurt(player, target);

        public bool Melees(MainPlayer player, Monster target) => bot.Get<IAttackStrategy>().Melees(player, target);

        public Task AttackAsync(MainPlayer player, Monster target, CancellationToken cancellationToken = default)
        {
            Attack(player, target);
            return Task.CompletedTask;
        }

        public void Attack(MainPlayer player, Monster target) =>
            Moves.Add($"attack {target.Class} {target.Id.Value} with {bot.Get<IAttackStrategy>().Choose(player, target)?.ToString() ?? "the left skill"}");

        public SkillId? Selected => null;

        // ---- What the fight asks of the roles round it ----

        // (Stage 41: the teleports are the movement's blinks, kept by Move in the same words.)
        private bool TeleportTo(Point point, bool quick, bool fleeing)
        {
            Moves.Add($"teleport to {point}{(quick ? " quick" : "")}{(fleeing ? " fleeing" : "")}");
            return true;
        }

        public bool MoveTo(Point point)
        {
            Moves.Add($"walk to {point}");
            return true;
        }

        public string Folder => "";

        public string? Screenshot(string reason)
        {
            Moves.Add($"screenshot \"{reason}\"");
            return null;
        }

        public string? Save(string folder, string prefix, string reason, bool log) => null;

        public void KeepWithinBudget()
        {
        }

        public void Flush()
        {
        }

        public Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default)
        {
            DrinkIfNeeded(player);
            return Task.CompletedTask;
        }

        public void DrinkIfNeeded(MainPlayer player)
        {
        }

        public void CheckMercenaryKind()
        {
        }

        // ---- IMovement ----

        public bool Can(MobilityKind kind) => true;

        // (Stage 41: a blink as the gates asked Teleport of the bot before, them as the caller read them.)
        public bool Can(MobilityKind kind, MoveContext context) =>
            kind != MobilityKind.Blink || bot.Get<SkillMana>().CanCast(context.Player, SkillId.Teleport, context.Fleeing);

        public bool Has(MobilityKind kind) => true;

        IReadOnlyList<SkillId> IMovement.RequiredSkills => [SkillId.Teleport];

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(MoveTo(to));
        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(Escape(to));
        public Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default) => Task.FromResult(Move(request));


        public bool Escape(Point to)
        {
            Moves.Add($"escape to {to}");
            return true;
        }

        public MobilityKind? Move(MoveRequest request)
        {
            if (request.Only == MobilityKind.Blink)
                return TeleportTo(request.To, request.Quick ?? request.Fleeing, request.Fleeing) ? MobilityKind.Blink : null;
            Moves.Add($"move to {request.To}{(request.CastTo is { } cast ? $" (cast to {cast})" : "")}{(request.Fleeing ? " fleeing" : "")}");
            return MobilityKind.Walk;
        }
    }
    /// <summary>No skill on a key (stage 43's LayTraps casts nothing for the Fire Sorceress).</summary>
    private sealed class NoKeys : ISkillCaster
    {
        public int? KeyFor(SkillId skill) => null;

        public Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(RightSkillSelection.NoKey);

        public Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(false);
    }
}
