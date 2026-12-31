using D2Dotnet.Automation.Steps.Routines;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of the architecture's migration: the SampleBot's Act3.FightCouncil (QuestsAct3.cs) moved verbatim into CouncilTactic,
// an encounter-specific IBossTactic beside the quests that use it (Khalim's Flail, the Blackened Temple): the bot's calls
// became the ILegacyQuestSteps and ILegacyActQuests seams' (their portal OpenPortalHere), Bot.Log the quests' logger, Stuck a
// NavigationStuckException. Departure from section 3's "registers into L3's chain", and why: the quests hold it and ask it
// themselves, as Act3.FightCouncil was called; in the BossFighter's chain it would be asked by KillBoss after the walk up
// to the boss, and nothing fights the council through that walk. As an IBossTactic it holds in Travincal and fights until
// the boss the context tells is down.

/// <summary>
/// The High Council round the temple at Travincal: a town portal left standing once they are near, then the nearest
/// member still standing fought next, picking up what they drop.
/// </summary>
public sealed class CouncilTactic : IBossTactic
{
    private readonly StepScope _steps = new();

    private readonly QuestServices _services;
    /// <summary>The council fought through <paramref name="services"/>.</summary>
    public CouncilTactic(QuestServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <inheritdoc/>
    public int Priority => 20;

    /// <inheritdoc/>
    public bool CanUse(BossContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Player.Area == AreaId.Travincal;
    }

    /// <summary>Fights the boss until it is dead; false when it is still alive (or never seen).</summary>
    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        return await FightCore(context, cancellationToken).ConfigureAwait(false);
    }


    private async Task<bool> FightCore(BossContext context, CancellationToken cancellationToken)
    {
        var bot = _services;
        var seen = false;
        // Not in sight and never seen, they may stand elsewhere round the temple: fought on, and not taken for killed.
        bool Down()
        {
            var there = bot.ReadMonsters().Any(context.IsBoss);
            seen |= there;
            return seen && !there;
        }

        await FightUntilAsync(Down, cancellationToken).ConfigureAwait(false);
        return Down();
    }

    // A member of the High Council: the three named ones are of the council's own classes, as their followers are
    // (monstats: councilmember1 to 3, Council Member).
    private static bool IsCouncil(Monster monster) => monster.IsEnemy && IsCouncilClass(monster.Class);

    private static bool IsCouncilClass(MonsterId kind) =>
        kind is MonsterId.CouncilMember or MonsterId.CouncilMember2 or MonsterId.CouncilMember3;

    /// <summary>Whether some of the High Council were killed at Travincal in this game while others were last seen alive.</summary>
    /// <param name="killed">What was killed in this game.</param>
    /// <param name="sightings">Where each monster was last seen alive.</param>
    public static bool SomeFell(TargetBlacklist killed, MonsterSightings sightings)
    {
        ArgumentNullException.ThrowIfNull(killed);
        ArgumentNullException.ThrowIfNull(sightings);
        return (killed.WasKilled(AreaId.Travincal, MonsterId.CouncilMember) || killed.WasKilled(AreaId.Travincal, MonsterId.CouncilMember2)
            || killed.WasKilled(AreaId.Travincal, MonsterId.CouncilMember3)) && sightings.Of(IsCouncil).Count > 0;
    }

    // How far from the orb the walk first stops: the edge of the temple, where the council comes into sight.
    private const int SeenFrom = 40;

    // How far from the orb the walk stops before that to fight what stands on the way, and how far round them: from one stop on to the next.
    private static readonly IReadOnlyList<int> ApproachStops = [110, 75];
    private const int ApproachReach = 35;

    // How near one of the council is to be near them.
    internal const int Near = 35;

    // How far round them the council is fought.
    private const int FightReach = 40;

    /// <summary>How near a member still standing is walked up to after <paramref name="idle"/> rounds in a row that felled none.</summary>
    internal static int Within(int idle) => Math.Max(NearestWalk, FightReach - 10 - 5 * idle);

    // No nearer than this, in among them.
    private const int NearestWalk = 10;

    // How far from the orb what was seen of the council is Travincal's own, not that of a level beside it.
    private const int Travincal = 200;

    // The member seen alive in this game nearest to where the character stands, the dead forgotten; null when none is known of.
    private Monster? LastSeen(Point orb)
    {
        foreach (var dead in _services.ReadCorpses().Where(m => IsCouncilClass(m.Class)))
            _services.Sightings.Forget(dead.Id);
        var here = _services.Player().Position;
        return _services.Sightings.Of(m => IsCouncil(m) && m.Position.DistanceTo(orb) <= Travincal).MinBy(m => here.DistanceTo(m.Position));
    }

    // Whether one of them stands near the character.
    internal bool OneNear() => _services.Player().Position is var from && _services.ReadMonsters().Any(m => IsCouncil(m) && from.DistanceTo(m.Position) <= Near);

    // From how near the orb one who walks runs for it, or for the stairs beside it, with the council about, the temple's edge, and at what life at least: the last two or three seconds of it are
    // under their blows. (At the edge the character stood four seconds at 100 % and waited for them to come, and lost it all fighting them; run4360 16:46:42-57.
    // The first of them is met farther out than the edge, 54 steps from the stairs, and kept the character there till they had to leave; run4361 16:59:30-46.)
    private const int RunFrom = 60, RunAbove = 85;

    // Whether the character is near enough to the temple's middle, and well enough, to run there past the council.
    internal bool CanRunToTheTemple() => _services.PresetPosition(ObjectId.CompellingOrb) is { } orb && _services.Player() is var me && me.Position.DistanceTo(orb) <= RunFrom
        && me.LifePercent >= RunAbove && !me.States.Any(Survival.DefaultSurvivalPolicy.DangerousCurses.Contains);

    // Whether one of them is known to live: in sight, or seen alive in this game and not found dead since.
    internal bool OneLives() =>
        _services.ReadMonsters().Any(IsCouncil) || _services.PresetPosition(ObjectId.CompellingOrb) is { } orb && LastSeen(orb) is not null;

    // How many about, and how near, are a pack that the mercenary is not fetched into.
    private const int APack = 3, PackWithin = 30;

    // To town for a dead mercenary before the council is met, once what stands before the temple is dead: with a pack about they would come back to it alone, at the portal's mouth.
    // (A dear one is brought back "at the boss's door", and the council's was never one: a boss's fight asks only with no pack beside the boss, and here the others always are. Six tries
    // without them, driven out of three, 102,404 gold there and up to 50,000 of it their price; run4559 01:22:04-01:27:37, 31 December 2026.)
    private void FetchMercenary()
    {
        var at = _services.Player().Position;
        if (_services.ReadMonsters().Count(m => m.IsEnemy && m.LifePercent is not 0 && m.Position.DistanceTo(at) <= PackWithin) < APack && _services.Acts.BringBackMercenary?.Invoke() is { } why)
            throw new NeedTownException($"{why}; the High Council is next") { Errand = true };
    }

    // With them dead and every member still known alive one that no skill of the character's hurts (Toorc Icefist), the mercenary's gold goes before the next try.
    private void AskForMercenary(Point orb)
    {
        if (_services.Acts.Mercenary is not { MercenaryDead: true } them)
            return;
        var me = _services.Player();
        var left = _services.ReadMonsters().Where(IsCouncil)
            .Concat(_services.Sightings.Of(m => IsCouncil(m) && m.Position.DistanceTo(orb) <= Travincal)).DistinctBy(m => m.Id).ToList();
        if (left.Count > 0 && left.All(m => _services.Acts.Monsters.IsImmune(me, m)))
            (them.NeededAgainstImmunes, them.BossNeedsThem) = (true, true);
    }

    // With only members in sight that no skill of the character's hurts, the next of them fought as a boss of that kind is: the mercenary at it, the character near enough that
    // they stay there. True when it fell or went out of sight.
    // (Toorc Icefist and Ismail Vilehand, the last of them, "left to their mercenary" as any monster is: the character hopped 20 to 30 off every second or two, the mercenary along each time, and
    // the fight ended nine times in ten seconds with the mercenary well; run4307 04:33:28-04:35:25, 28 December 2026. The Countess had fallen in 54 s.)
    private async Task<bool> LeftToTheMercenaryAsync(CancellationToken cancellationToken) =>
        _services.Acts.ByMercenary is { } them && them.CanFight(_services.Player()) && Next() is { } member && _services.Acts.Monsters.IsImmune(_services.Player(), member)
        && await them.FightAsync(m => m.Id == member.Id, _services.NameOf(member.Class), cancellationToken).ConfigureAwait(false);

    // A member in sight that no skill of the character's hurts, fought with the bodies of those about it, for one with a skill that blows up the dead: the others beside it fall first, and
    // each is a blast. True when it fell or went out of sight; false with no such member, or with nothing left to blow up beside it: the rest is the mercenary's.
    // (Geleb Flamefinger, fire enchanted in every game and lightning resistant, is immune to all a trapper casts, and a quarter of a blast hurts them still: so did Lord De Seis fall and the
    // Grand Vizier of Chaos lose 40 % of its life, 30 December 2026.)
    private async Task<bool> WithTheDeadAsync(CancellationToken cancellationToken) =>
        _services.Acts.ByTheDead is { } blasts && _services.Player() is var me
        && ForTheDead(me.Position, _services.ReadMonsters(), m => _services.Acts.Monsters.IsImmuneAnywhere(me, m) && blasts.CanFight(me, m) && blasts.HasDead(me, m)) is { } member
        && await blasts.FightAsync(m => m.Id == member.Id, _services.NameOf(member.Class), cancellationToken).ConfigureAwait(false);

    /// <summary>The nearest of the council in sight that only the blasts of the dead hurt; null: none.</summary>
    internal static Monster? ForTheDead(Point me, IEnumerable<Monster> inSight, Func<Monster, bool> onlyBlasts) =>
        inSight.Where(m => IsCouncil(m) && m.LifePercent > 0 && onlyBlasts(m)).MinBy(m => me.DistanceTo(m.Position));

    // The member gone up to next: one the character can hurt before one they cannot, one badly wounded before the others heal it, and the nearest of those.
    // (The nearest alone: four of them brought to 16 to 44 % and each healed to 65 to 91 % while others were gone up to; run4232 07:46:27-07:47:09, 27 December 2026.)
    private Monster? Next()
    {
        var (me, monsters) = (_services.Player(), _services.Acts.Monsters);
        return _services.ReadMonsters().Where(IsCouncil).OrderBy(m => monsters.IsImmune(me, m)).ThenByDescending(ToFinish)
            .ThenBy(m => me.Position.DistanceTo(m.Position)).FirstOrDefault();
    }

    private static bool ToFinish(Monster member) => member.LifePercent is > 0 and <= MonsterQueries.FinishFrom;

    // How long the character lets those near come before going up to one: they run to whoever they see, 35 steps in some two seconds.
    private static readonly TimeSpan ComeWithin = TimeSpan.FromSeconds(2);

    // How long one that saw the character may stand before it sets out: 15 of the game's frames, the most its table gives the council to think (monstats aidel); with none on the move for that long none is coming.
    private static readonly TimeSpan ThinksFor = TimeSpan.FromSeconds(15 / 25.0);

    // Whether one of those near came into a shot, for a character who fights from afar: let come, shot at as they do. (Each round without a shot went five steps nearer, three of
    // them in two seconds, and the last hop landed among five on their way out: 100 to 47 % life within 2 s, and out of the game; run4231 07:35:08-07:35:11,
    // 27 December 2026. The guides fight them where they come out, not in their midst: Maxroll's "Travincal Farming".)
    private async Task<bool> ComeAsync(Func<bool> until, CancellationToken cancellationToken)
    {
        if (!_services.Acts.Profile().Style.FightsFromAfar)
            return false;
        var life = _services.Player().LifePercent;
        bool Within(int steps, bool inLine) => _services.Player().Position is var here && _services.ReadMonsters().Any(m => IsCouncil(m) && m.Position.DistanceTo(here) <= steps
            && (!inLine || _services.Grid.GridHere().IsLineClear(here, m.Position, RangedPositioning.MissileHalfWidth)));
        if (!Within(Near, inLine: false) || Within(RangedPositioning.CastRange, inLine: true))
            return false;
        // (One at 16 % waited for 2 s was healed by the others meanwhile; run4232 07:46:28, 27 December 2026.)
        if (Next() is { } next && ToFinish(next) && !_services.Acts.Monsters.IsImmune(_services.Player(), next))
            return false;
        // (Only while one of them is on the way: of thirty such waits twenty-two ran out with nobody coming, 2 s each at the temple's edge; run4355 to run4360,
        // 14:39-16:46, 28 December 2026.)
        var moved = _services.Clock.Time.GetTimestamp();
        bool NoneComes()
        {
            if (_services.Player().Position is var here && _services.ReadMonsters().Any(m => IsCouncil(m) && MonsterQueries.OnTheMove(m) && m.Position.DistanceTo(here) <= Near))
                moved = _services.Clock.Time.GetTimestamp();
            return _services.Clock.Time.GetElapsedTime(moved) >= ThinksFor;
        }

        await _services.Clock.UntilAsync(() => until() || Within(RangedPositioning.CastRange, inLine: true) || _services.Player().LifePercent < life || NoneComes(), ComeWithin,
            "CouncilTactic.Come", cancellationToken).ConfigureAwait(false);
        return Within(RangedPositioning.CastRange, inLine: true);
    }

    // How far the fight goes from where the last portal was asked for before another is: what a walker still gets back to.
    private const int PortalWithin = 25;

    // The life with which the character walks up to the next member, how near a monster ends the wait for it, and a cap, for a potion that heals no faster than what still falls.
    private const int Healed = 70, Beside = 12;
    private static readonly TimeSpan HealsAtMost = TimeSpan.FromSeconds(4);

    // Clear of them with a healing potion at work, that before the next member is walked up to. (Hopped clear at 49 % life, cursed, and in the same second
    // back beside the member the character had hopped from: 25 % within the next, and out of the game; run4230 07:32:27-28, 27 December 2026.)
    private async Task HealedAsync(CancellationToken cancellationToken)
    {
        bool Heals() => _services.Player() is var me && me.LifePercent < Healed && me.HasState(StateId.HealthPotion)
            && !_services.ReadMonsters().Any(m => m.IsEnemy && m.Position.DistanceTo(me.Position) <= Beside);
        if (Heals())
            await _services.Clock.UntilAsync(() => !Heals(), HealsAtMost, "CouncilTactic.Healed", cancellationToken).ConfigureAwait(false);
    }

    // The life with which the council is gone near to, and a cap on the wait for it: what two of the strongest potions, one after the other, are at work.
    private const int Hale = 90;
    private static readonly TimeSpan HaleAtMost = TimeSpan.FromSeconds(12);

    // What stood before the temple dead and nothing near: their life drunk up again before the council is, who give no time for it.
    // (Up to them at 80 % after the Zealots before the temple: too little to run past them for the stairs, so they were fought, and the game was left 15 s later;
    // run4365 17:59:13-17:59:30, 28 December 2026.)
    private async Task HaleAsync(CancellationToken cancellationToken)
    {
        var (bot, began) = (_services, _services.Clock.Time.GetTimestamp());
        bool Quiet() => bot.Player() is var me && me.LifePercent < Hale && !bot.ReadMonsters().Any(m => m.IsEnemy && m.Position.DistanceTo(me.Position) <= ApproachReach);
        TimeSpan Left() => HaleAtMost - bot.Clock.Time.GetElapsedTime(began);
        while (Quiet() && Left() > TimeSpan.Zero)
        {
            if (!bot.Player().HasState(StateId.HealthPotion))
            {
                if (bot.Acts.Drink is not { } drink || !await drink(PotionType.Healing, cancellationToken).ConfigureAwait(false))
                    return;
                await bot.Clock.UntilAsync(() => !Quiet() || bot.Player().HasState(StateId.HealthPotion), GameFrames.ClickTaken, "CouncilTactic.Drunk", cancellationToken).ConfigureAwait(false);
            }

            await bot.Clock.UntilAsync(() => !Quiet() || !bot.Player().HasState(StateId.HealthPotion), Left(), "CouncilTactic.Hale", cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The High Council round the temple at Travincal fought, the nearest member still standing next, picking up what
    /// they drop, until <paramref name="until"/> holds or none is in sight.
    /// </summary>
    // (The walks up to the council, the fights and the pick-ups nested.)
    public Task FightUntilAsync(Func<bool> until, CancellationToken cancellationToken = default) => FightUntilAsync(until, allDeadIsEnough: false, runUp: false, cancellationToken);

    /// <summary>
    /// As <see cref="FightUntilAsync(Func{bool}, CancellationToken)"/>; with <paramref name="allDeadIsEnough"/> also over once some of them lie dead
    /// and none is known to live; with <paramref name="runUp"/> what stands before the temple is run past, not fought.
    /// </summary>
    // (The Blackened Temple's log line moves on only once Cain is told, never at the last death: with all of the council dead the character went
    // through Travincal's 58 rooms twice, 5 min 40, and Cain counted it at once; run4026 21:04:22-21:10:16, 24 December 2026, and the same
    // at Cain in run3918 13:38:19.)
    internal async Task FightUntilAsync(Func<bool> until, bool allDeadIsEnough, bool runUp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(until);
        var bot = _services;
        var orb = bot.PresetPosition(ObjectId.CompellingOrb) ?? throw new NavigationStuckException("Travincal has no Compelling Orb.");
        bool CouncilNear() => OneNear();
        bool CouncilInSight() => bot.ReadMonsters().Any(IsCouncil);
        // A way out first, opened before the council is met (as for Duriel): a flight is a walk into it, and the way
        // back keeps what they lost.
        // Up to them, never in among them: first to the temple's edge, where they come into sight, then closer only while none
        // is. (The walk went on to the orb in their midst, after the portal too: a teleport landed them among sixteen, 100% to
        // 61% in four seconds, and the character left the game; six tries so, Travincal, Hell, 17 December 2026.)
        // (What stands before the temple first, in two stops: hopped past, eighteen Zealots, Heirophants and Night Lords closed in from behind on a character among
        // the council, who had no ground to fall back to; driven out in 14 s, then dead after 95; run4215 03:43:17-31 and 03:45:06-03:46:39, 27 December 2026.)
        // (The stop is asked of the walk itself: a character who teleports hopped on past both of them; run4217 04:12:57-04:13:00.)
        foreach (var stop in ApproachStops)
        {
            if (CouncilNear() || bot.Player().Position.DistanceTo(orb) <= stop)
                continue;
            bool There() => CouncilNear() || bot.Player().Position.DistanceTo(orb) <= stop;
            if (runUp)
                await bot.Bus.InvokeAsync(new Navigation.WalkTo(bot.Grid.GridHere(), orb, stop, Fight: false, () => There() || until(), "the temple"), cancellationToken).ConfigureAwait(false);
            else
                await bot.WalkAsync(orb, arriveWithin: stop, until: There, what: "the temple", cancellationToken: cancellationToken).ConfigureAwait(false);
            // (Asked here too: one of the council who comes out and falls at the stop has been seen.)
            if (until())
                return;
            // (Until what is waited for holds there too: 54 off the open stairs at 88 to 93 % of their life for ten seconds, three of the council coming, and fought on;
            // run4367 18:34:32-18:34:51, 28 December 2026.)
            // (Not fought at all by one who only runs for the stairs: past the council after 14 to 47 s in Travincal the way down was reached six times of six, after 76 and 108 s
            // of fights with Zealots and Heirophants never, the council awake and about; 18:22-18:51, 28 December 2026.)
            if (!runUp)
                await bot.FightNearbyAsync(ApproachReach, _ => !until(), cancellationToken).ConfigureAwait(false);
            if (until())
                return;
            // (At each: one of the council came out at the second, on a character at 76 % since the first; run4366 18:19:57-18:20:21.)
            await HaleAsync(cancellationToken).ConfigureAwait(false);
        }

        await HaleAsync(cancellationToken).ConfigureAwait(false);
        if (!runUp)
            FetchMercenary();
        // (One who only wants to be past them runs these last steps too, to where the run for the stairs or the orb is begun: walked, they were stopped for the ten Zealots, their
        // Heirophants and a Night Lord at the gate 75 off, 100 % of their life to 55 %, 67 % and 56 %, three visits in a row; run4461 21:20:00-21:21:13, 29 December 2026.)
        if (runUp && bot.Acts.Past is { } past && bot.Player().Position.DistanceTo(orb) > RunFrom)
        {
            await past.RunAsync(bot.Grid.GridHere(), orb, SeenFrom, "the temple's edge", until, cancellationToken).ConfigureAwait(false);
            if (until())
                return;
        }

        await bot.WalkAsync(orb, arriveWithin: SeenFrom, until: CouncilNear, what: "the edge of the temple", cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!CouncilNear())
            await bot.WalkAsync(orb, arriveWithin: 10, until: CouncilNear, what: "the Compelling Orb", cancellationToken: cancellationToken).ConfigureAwait(false);
        Point? portal = null;
        if (CouncilNear() && await _services.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            QuestSteps.Log(_services.Logger, "The High Council near: a town portal left standing for the fight.");
            portal = bot.Player().Position;
        }

        var pickedUp = false;
        // Six rounds in a row with no member falling or hurt end it (one wandered where the character does not reach); a round in which one
        // falls or loses life does not count, so the whole council is fought in one go. (Six rounds in all ended the fight with members
        // still standing, and each try of the Blackened Temple went to Cain and back for a few more, 18 December 2026.)
        var fallen = new HashSet<UnitId>();
        int Fallen()
        {
            // (Among the bodies: the monsters read are the living only, and by them none had ever fallen.)
            foreach (var m in bot.ReadCorpses())
                if (IsCouncilClass(m.Class))
                    fallen.Add(m.Id);
            return fallen.Count;
        }

        // (A round that hurt one is no idle one: six rounds of blasts, hops and steps back, 28,000 life a member, ended the fight in the middle of it;
        // run4229 07:06:49, 27 December 2026.)
        var lives = new Dictionary<UnitId, int>();
        bool Hurt()
        {
            var hurt = false;
            foreach (var m in bot.ReadMonsters().Where(IsCouncil))
            {
                if (m.LifePercent is not { } life)
                    continue;
                hurt |= lives.TryGetValue(m.Id, out var had) && life < had;
                lives[m.Id] = life;
            }

            return hurt;
        }

        // Along with the fight, while none of them is beside the character: opened for the first one seen, it stood 43 steps behind when four of them closed in, too far for a
        // walker, and all that had been killed was back; run4355 14:35:09-14:37:49, 28 December 2026.
        // (The fights themselves go there too: 63 steps from it twenty seconds after it was opened, after a Night Lord and Toorc Icefist, ten about; run4358 16:25:35-16:25:56.)
        bool PortalBehind() => portal is { } stands && bot.Player().Position.DistanceTo(stands) > PortalWithin;
        bool PortalIsDue() => PortalBehind() && bot.Player().Position is var now && !bot.ReadMonsters().Any(m => IsCouncil(m) && m.Position.DistanceTo(now) <= Beside);
        async Task PortalAlongAsync()
        {
            if (PortalIsDue()
                && await _services.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
                portal = bot.Player().Position;
        }

        // One who walks goes up to the next member no farther than that from it, and the next round opens it anew there: the way up and the fight at its end were one round,
        // the portal 45 and 51 steps behind as five of them closed in; run4358 16:21:03-16:21:14 and 16:23:12, 28 December 2026.
        var onFoot = bot.Acts.LeadOff?.Can() != true;
        var before = Fallen();
        // (The cap over all rounds: the whole council is nine, and a member read as fallen that was not keeps it finite.)
        for (int idle = 0, round = 0; idle < 6 && round < 30 && !until(); idle = Hurt() | Fallen() > before ? 0 : idle + 1, round++)
        {
            before = Fallen();
            var from = bot.Player().Position;
            await PortalAlongAsync().ConfigureAwait(false);
            if (await WithTheDeadAsync(cancellationToken).ConfigureAwait(false) || await LeftToTheMercenaryAsync(cancellationToken).ConfigureAwait(false))
                continue;
            // (On foot no other is begun once the portal is due.)
            await bot.FightNearbyAsync(FightReach, onFoot ? _ => !PortalIsDue() && !until() : null, cancellationToken).ConfigureAwait(false);
            // (Not with one of them near: a second of weighing what lay about in a hydra's fire, cursed; run4230 07:32:22-24, 27 December 2026. It is picked up
            // once none is in sight.)
            if (!CouncilNear())
                await bot.PickUpAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
            AskForMercenary(orb);
            // (Between two rounds too: the way up is often among a pack. Geleb Flamefinger, whom only the blasts of the dead and a mercenary hurt, was fought for eight minutes with no body
            // beside them, healed from 53 % to 99 %, and a trip home made without the mercenary, 103,725 gold there; run4559 01:28:25-01:37:50, 31 December 2026.)
            if (!runUp && !until())
                FetchMercenary();
            await HealedAsync(cancellationToken).ConfigureAwait(false);
            await PortalAlongAsync().ConfigureAwait(false);
            // The council members wander off the temple: the next one still standing (Next), the plain members too (the
            // quest wants every one of them dead: with only the three named ones sought, the character left the rest standing and went
            // between Travincal and Cain nineteen times in one game, Hell, 18 December 2026).
            if (Next() is not { } member)
            {
                // None in sight: what they dropped picked up first (the flail may be it), and when that is not the end, the
                // rest are looked for round Travincal, passing by what is not the council.
                await bot.PickUpAsync(40, cancellationToken: cancellationToken).ConfigureAwait(false);
                pickedUp = true;
                if (until())
                    break;
                // (Where a member was last seen alive first, the nearest of them: only then round all of Travincal.)
                if (LastSeen(orb) is { } last)
                {
                    QuestSteps.Log(_services.Logger, $"A {bot.NameOf(last.Class)} is alive still, last seen {bot.Player().Position.DistanceTo(last.Position):0} off: looking there.");
                    await bot.WalkAsync(last.Position, arriveWithin: NearestWalk, until: () => until() || CouncilInSight(),
                        what: $"where the {bot.NameOf(last.Class)} was last seen", cancellationToken: cancellationToken).ConfigureAwait(false);
                    if (!CouncilInSight())
                        bot.Sightings.Forget(last.Id);
                    pickedUp = false;
                    idle--; // (a look, no round of the fight: there are as many as members)
                    continue;
                }

                if (allDeadIsEnough && Fallen() > 0)
                {
                    QuestSteps.Log(_services.Logger, $"The High Council: {fallen.Count} of them lie dead here and none is known to live.");
                    break;
                }

                await bot.ExploreAsync(() => until() || CouncilInSight(), cancellationToken: cancellationToken).ConfigureAwait(false);
                pickedUp = false;
                if (!CouncilInSight())
                    break;
                continue;
            }
            if (await ComeAsync(until, cancellationToken).ConfigureAwait(false))
                continue;

            // (Into the fight's reach, not up to it: the fight goes the rest of the way as its tactics choose. Nearer by 5 for each
            // round that felled none: one within reach but behind the temple's walls was neither shot nor walked to, the six rounds
            // were gone in a second, Ismail Vilehand at 10% of their life, and the character went to Cain and back, 25 s each time,
            // run3868 19:12:10-19:13:09, 22 December 2026.)
            // (And nearer at once where the round was none, the character on the spot where it began: with the council behind the temple's wall six rounds looked for a
            // fight from the same place, 2.5 s among their hydras; run4215 03:43:21-24 and run4217 04:13:01-04, 27 December 2026.)
            int Nearer(int within, Point began)
            {
                var here = bot.Player().Position;
                return here.DistanceTo(began) > 2 ? within : Math.Max(NearestWalk, Math.Min(within, (int)here.DistanceTo(member.Position) - 5));
            }

            await bot.WalkAsync(member.Position, arriveWithin: Nearer(Within(idle), from), until: () => onFoot && (PortalBehind() || until()), what: $"the {bot.NameOf(member.Class)}", cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (!pickedUp && !CouncilNear())
            await bot.PickUpAsync(40, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// The Blackened Temple: the High Council at Travincal dead (most fall getting Khalim's Flail), then Cain told.
/// </summary>
public sealed class BlackenedTemple : QuestActivity
{
    private readonly CouncilTactic _council;

    // Cain was told and the log had not moved on: one of the council lives somewhere, and all of Travincal is looked through for it.
    private bool _oneLives;

    /// <summary>The quest through <paramref name="services"/>, the council fought by <paramref name="council"/>.</summary>
    public BlackenedTemple(QuestServices services, CouncilTactic council)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(council);
        _council = council;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3TheBlackenedTemple;

    /// <inheritdoc/>
    public override bool HasBoss => true;

    /// <inheritdoc/>
    public override AreaId? BossLevel => AreaId.Travincal;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.DeckardCain3];

    // The three the quest cannot be done without.
    private static readonly ImmutableArray<string> Named = ["Ismail Vilehand", "Geleb Flamefinger", "Toorc Icefist"];

    /// <summary>Put off while the character cannot kill one of the three named members as they are now: the orb and the ways behind it do not wait for the Council.</summary>
    /// <param name="context">The run's.</param>
    // (As the Countess is, ClearAreaQuest.Readiness: Toorc Icefist is immune to cold and fire in Hell.)
    public override Readiness Readiness(ActivityContext context) =>
        Named.FirstOrDefault(name => Services.Acts.CannotKillBoss(AreaId.Travincal, name)) is { } beyond
            ? Activities.Readiness.PutOff($"the character cannot kill {beyond} yet")
            : base.Readiness(context);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("The Blackened Temple: the High Council at Travincal.");
        await bot.TravelAsync(AreaId.Travincal, cancellationToken).ConfigureAwait(false);
        await _council.FightUntilAsync(() => IsDone(q.Context), allDeadIsEnough: !_oneLives, runUp: false, cancellationToken).ConfigureAwait(false);
        // (Cain counts only the whole council: with members alive beside them the character opened a portal to Cain among six of them, and died;
        // run4229 07:06:50, 27 December 2026.)
        if (!IsDone(q.Context) && _council.OneLives())
        {
            q.Log("Some of the High Council live still: Cain is told once they are all dead.");
        }
        else if (!IsDone(q.Context))
        {
            await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
            await bot.TalkToAsync(MonsterId.DeckardCain3, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
            _oneLives = !IsDone(q.Context);
        }

        await Services.ProofQuestLogAsync($"{Quest} ({bot.QuestState(Quest)})", cancellationToken).ConfigureAwait(false);
    }
}
