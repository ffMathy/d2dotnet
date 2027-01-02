using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of the architecture's migration: the waves and Baal of the SampleBot's EveOfDestructionQuest (QuestsAct5.cs) moved
// verbatim into BaalWavesTactic, an encounter-specific IBossTactic beside the quest that uses it (section 3): Baal's five
// waves fought from beside their throne until their portal is open, the waves' loot picked up, the portal taken, and Baal
// found in the Worldstone Chamber and fought. The bot's calls became the seams' (Boss.Fight the FightBoss of
// ILegacyQuestSteps; a fight passing Baal on their throne over, the enemies about them, the nearest open ground and the
// inputs sent ILegacyActQuests'), Bot.Log the quests' logger, Stuck a NavigationStuckException, Clock.Sleep and
// DateTime.UtcNow the services' clock (with the same names). The quest's static time of the first wave is QuestServices.BaalWaves
// (section 7's table), so it is kept over a trip to town and back and forgotten with the game.
// Departures, and why: the quest holds it and asks it, as for the tactics of stages 56 and 57 (Baal is placed nowhere
// the BossFighter's walk could reach until the waves are beaten); the kill line and picture are named by the context
// ("Baal killed.", as before).

/// <summary>
/// Baal: their five waves of minions fought in the Throne of Destruction from beside their throne until they have gone
/// through their portal, the portal taken, and Baal fought in the Worldstone Chamber.
/// </summary>
public sealed class BaalWavesTactic : IBossTactic, Activities.IWaveLevelling
{
    private readonly StepScope _steps = new();

    private readonly QuestServices _services;

    // When a wave was last seen, and its leaders: kept over a trip to town and back, forgotten with the game. (Kept for a quarter of an hour whatever the
    // game, the next game's throne room was taken for one whose waves had begun, and not left for its monsters: run4285, 27 December 2026.)
    private BaalWavesProgress Progress => _services.BaalWaves;

    // Near enough to their waiting spot, both for going there and for being there. (Gone to beyond 6 but arrived within 10, the character
    // walked to it again every 200 ms loop, standing 7 to 10 off, 1.2 s idle each time: runs 2902-2905, 16 December 2026.)
    private const int AsideWithin = 10;

    // The middle of where the waves come out: 10 to 16 south of the throne and up to 3 to either side, anew with each wave (27 leaders seen, December 2026).
    internal static Point ComeOut(Point throne) => new(throne.X, throne.Y + 13);

    // One who fights from afar waits for them a cast's reach off, at the spot itself: at 9 off, within the other builds' 10 of a spot 11 off, the second
    // wave's eleven cold mages came out 7 to 15 from Ysmira and killed them within 1.5 s (run4281 22:36:16, 27 December 2026).
    private const int WaitsOff = RangedPositioning.CastRange - 1, AsideFromAfar = 3;

    /// <summary>Where the character waits for a wave, <paramref name="throne"/> given, and how near that spot is near enough.</summary>
    internal static (Point Spot, int Within) WaitsAt(Point throne, bool fromAfar) =>
        fromAfar ? (new Point(throne.X + 2, ComeOut(throne).Y + WaitsOff), AsideFromAfar) : (new Point(throne.X + 4, throne.Y + 27), AsideWithin);

    // The middle of where they come out, or as near it as a cast from where the character stands reaches.
    internal static Point LaidAt(Point throne, Point character)
    {
        var (middle, off) = (ComeOut(throne), character.DistanceTo(ComeOut(throne)));
        return off <= WaitsOff ? middle
            : new Point(character.X + (int)Math.Truncate((middle.X - character.X) * WaitsOff / off), character.Y + (int)Math.Truncate((middle.Y - character.Y) * WaitsOff / off));
    }

    // Baal curses who fights in sight of their throne (Decrepify: slower by half, and every blow half as hard again). So a wave is drawn down the aisle, out of their sight, and
    // fought there. (Lister's eight met 27 south of the throne: cursed, 100 % to 61 % of the life in four seconds, twice, none killed; the same eight met 58 south of it: all
    // killed, no curse; run4413 09:01:25-09:01:53 and 09:04:23-09:05:41, 29 December 2026. Of 14 such fights in the logs, the curse was on the character in 3 of 4 within 30 of
    // the throne, and in 1 of 10 beyond 40. Guides draw the waves out of the room for the same reason: segmentnext.com/diablo-2-resurrected-baal-boss.)
    private const int CursedWithin = 40, FallsBackTo = 50;

    // Nor with one of them this near already: a back turned to it takes its blows.
    private const int UponThem = 8;

    // Fallen back, the character lets them come for so long before going up to those that do not.
    private static readonly TimeSpan LetsThemCome = TimeSpan.FromSeconds(6);

    // A wave that comes is under way by then: in six of eight the first of it was met within a second or so. One held by the character's own is gone up to from then on.
    private static readonly TimeSpan SetsOut = TimeSpan.FromSeconds(2);

    // One wave takes longer than this to beat, and the next comes later: one step back a wave.
    private static readonly TimeSpan OnceIn = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Whether the character falls back down the aisle before a wave: where Baal's curse reaches, and none of <paramref name="wave"/> on them yet. One who waits near goes as the
    /// wave is <paramref name="called"/>; one who <paramref name="fromAfar"/> lays their area skill on it first, and goes once it is out. With a corpse of the last wave
    /// <paramref name="blastReady"/> among them, that is blown up first.
    /// </summary>
    // (Achmel's six mummies and eight mages came out among the dead of the first wave: three curses and four blasts in the first five seconds, each on five or six of the mummies, and three of them
    // were dead a minute later, run4618 19:19:04-19:19:09; 85 minutes on the character went down the aisle at once, the dead left behind, and lost to six unhurt mummies, run4624 20:43:14-20:45:59,
    // 1 January 2027.)
    internal static bool FallsBack(Point throne, Point character, bool fromAfar, bool called, IReadOnlyCollection<Point> wave, bool blastReady = false) =>
        !blastReady && character.DistanceTo(throne) <= CursedWithin && (wave.Count > 0 || called && !fromAfar) && !wave.Any(m => m.DistanceTo(character) <= UponThem);

    /// <summary>
    /// Whether the <paramref name="wave"/> stays where it came out, held there by the character's own (<paramref name="ours"/>: the mercenary, a summon) with none of it down the
    /// aisle yet: it is gone up to, not waited for.
    /// </summary>
    // (Lister's eight and the mercenary, who stayed at the throne: eight seconds of waiting 50 off and five potions given, the mercenary dead at the thirteenth, the first trap laid
    // at the fifteenth, and the game left at 14 % life; in six of the seven waves met without a mercenary the fight began within a second or so; run4553 00:13:04-00:13:38, 31 December 2026.)
    internal static bool IsHeldThere(Point character, IReadOnlyCollection<Point> ours, IReadOnlyCollection<Point> wave) =>
        !wave.Any(m => m.DistanceTo(character) <= Followed) && ours.Any(o => wave.Any(m => m.DistanceTo(o) <= UponThem));

    // One who throws hammers round them stands amid where they come out, a step south of its middle: the hammers' first turn goes further north than south.
    internal static Point HammersFrom(Point throne) => new(throne.X, ComeOut(throne).Y + 2);

    // From so long after the last of a wave fell, or of the room: the next was thrown 10 to 12 s after it, nine times of nine where nothing held it up, and a hammer flies for 4.8 s
    // (run4617-run4679, 1 and 2 January 2027). The steps there are in it.
    internal static readonly TimeSpan HammersAfter = TimeSpan.FromSeconds(4.5);

    // The soonest a wave was thrown after that.
    internal static readonly TimeSpan SoonestWave = TimeSpan.FromSeconds(10);

    // What stays on the ground is laid for so long past it, should none come; and a mana potion goes before a wave met with less than this (percent).
    private static readonly TimeSpan LaidPastIt = TimeSpan.FromSeconds(5);
    private const int ManaForAWave = 75;

    private const string WhereItComesOut = "where Baal's next wave comes out";

    // The last area skill laid where they come out.
    private DateTimeOffset _laid = DateTimeOffset.MinValue;

    // How often it is laid while none is about: a Meteor falls in about a second, Blizzard lasts four.
    private static readonly TimeSpan LayEvery = TimeSpan.FromSeconds(1.2);

    // What Baal throws at the spot as a wave is about to come out: seen a second before its leader, each time (run4280-run4285, 27 December 2026).
    // (Laid all the while they were waited for, four Blizzards took half the mana before the first wave, which died in the last of them, its leader never
    // seen; the character then went up to the throne as before any wave, and met the second's cold mages with 256 of 532 mana: run4285 23:46:21-23:47:00.)
    private const string WaveIsThrown = "baal spawn monsters";

    // From how near the throne an empty one tells that Baal has gone: from every waiting spot. (Their portal, seen, stands behind the throne: where it is in sight, so is Baal.)
    private const int SeenFrom = 36;

    // How far from the throne its room reaches (kolbot's throne-room box is 50 wide and 75 deep, the throne near its top).
    private const int ThroneRoom = 45;

    // With so many in the throne room that none of the character's skills hurts, the waves are not begun: the room's three kinds of ten are drawn
    // anew with a game. (Seven Hell Witches, immune to cold: 1 killed by the mercenary in 24 s, two of five tries ended by them and the second wave
    // on top of each other, one death; run4071 07:47:17-07:51:52, 25 December 2026. In the game after, Dark Lords stood where Blood Lords had.)
    // (And those whose blast as they die takes half the character's life: Undead Soul Killers, two dozen in the room, six rejuvenations drunk in ten seconds and
    // none of them killed; run4282 22:54:26-22:54:44, 27 December 2026. And those that heal back a third of what the character takes off them: SkillOnTarget.HealsItBack.)
    private const int MostImmune = 3;

    // After so many games in a row whose room was no better, it is fought as it is.
    private const int MostNewRooms = 5;
    private int _newRooms;

    // How near a monster stands for the wait for a wave to be a fight: one outside the room is fought from as far off as it holds up that wait.
    // (A Pit Lord 25 off, just outside the room, held it up and was no one's to fight: 8 s without a move; run4617 18:17:45-18:17:53, 1 January 2027.)
    private const int About = 30;

    /// <summary>How long the character stands by a monster <paramref name="off"/> away that it does not fight, before it goes up to it.</summary>
    // (One that stepped out of a cast's reach is left alone until it comes back: the last mage of a wave, 23 off, healed from 53 % to all its life in the 8 s; run4617 18:26:08, 1 January 2027, and
    // a Dark Lord 29 off the same day.)
    internal static TimeSpan StandsAtMost(bool fromAfar, double off) => TimeSpan.FromSeconds(fromAfar && off > RangedPositioning.CastRange ? 1 : 8);

    /// <summary>Whether all that is left of a wave is immune to the character (<paramref name="immune"/>, one each), with no <paramref name="mercenary"/> to kill it.</summary>
    internal static bool OnlyTheUnhurt(IReadOnlyCollection<bool> immune, bool mercenary) => !mercenary && immune.Count > 0 && immune.All(i => i);

    // Of a wave that no skill of the character's hurts: fought this long with nobody else to kill it before it is led away, and with a mercenary; and how often in one game.
    // (Achmel's six mummies, immune to the hammers, raised the ten cold mages as fast as they fell, and the mercenary died to them three times in four minutes at 42,000 gold each with none
    // of them killed; run4679 13:44:02-13:48:40, 2 January 2027.)
    // (With a mercenary who gets on with it, the time begins again: at 60 to 75 % of their own life they had one of six down from 61 to 34 % in two visits, and were led off with the
    // character after 83 s of the third and killed on the way; run4722 22:00:42-22:04:03, 2 January 2027.)
    private static readonly TimeSpan AloneWithThem = TimeSpan.FromSeconds(20), WithAMercenary = TimeSpan.FromSeconds(60);

    // So many trips home with a mercenary who takes next to nothing off those that raise the rest, and they are led away too; and next to nothing: percent of one's life, all of them added up.
    internal const int MostInVain = 3, NextToNothing = 10;

    // The mercenary's life (percent) at which the character takes them home from those only the mercenary hurts.
    // (Nine times of nine they died to Achmel's mummies, from 51 % within two seconds and from 46 % within nine, each time for up to 46,800 gold; the user, 2 January 2027: "portal out if
    // the mercenary is about to die, so he is treated as a first class citizen".)
    private const int MercenarySaved = 50;

    // And from those the character hurts too, whose end may come first: later.
    private const int MercenarySavedFromOthers = Survival.MercenarySaver.SavedAt;

    // But not at once again: the character kills these by staying.
    // (Seven Serpent Magi round the portal, the mercenary from full life to 35 % three seconds after they were back, home again, and not one killed in either visit: run4717
    // 21:02:22-21:02:52, 2 January 2027.)
    /// <summary>Whether the character stays and fights on though the mercenary may die: home for them last time too, and back for only <paramref name="stayed"/>, from monsters the character hurts.</summary>
    internal static bool StaysAllTheSame(bool tookThemHome, TimeSpan stayed, int unhurt) => unhurt == 0 && tookThemHome && stayed < Survival.MercenarySaver.StaysAtLeast;

    /// <summary>Whether the character goes home through a portal to save their mercenary: at <paramref name="life"/> percent, <paramref name="about"/> monsters about and <paramref name="unhurt"/> of them such that only the mercenary hurts.</summary>
    internal static bool SavesMercenary(int? life, int about, int unhurt, int portals) =>
        life > 0 && life <= (unhurt > 0 ? MercenarySaved : MercenarySavedFromOthers) && about > 0 && portals > 0;

    /// <summary>Whether the mercenary got nowhere since the last such trip: of those they fight, <paramref name="left"/> percent of life is left in all, and <paramref name="before"/> was then.</summary>
    internal static bool InVain(int? before, int left) => before - left < NextToNothing;

    private const int MostLedAway = 3, FewOthers = 2;

    /// <summary>
    /// Whether what stands of a wave is led out of the throne room and left there, so that Baal sends the next: some of it <paramref name="immune"/> to the character, and hardly any
    /// <paramref name="others"/> or a while gone by (<paramref name="since"/> they were first met), longer with a <paramref name="mercenary"/>, or once so many trips home with them were <paramref name="inVain"/>.
    /// </summary>
    // ("You can actually pull them far enough back out of the Throne Room to where Baal will think they are killed and cast the next wave": icy-veins.com/d2/baal-run-farming-guide, read 2 January 2027.)
    // (At once where the immune ones raise the others: nothing stays dead there. Nine cold mages felled by the hammers in 11 s and eight of the wave standing,
    // home at 57 % before the 20 s were over, and the cleared room lost on the way back; run4706 18:50:05-18:51:47, 2 January 2027.)
    internal static bool LedAway(int immune, int others, bool mercenary, TimeSpan since, bool raised = false, int inVain = 0) =>
        immune > 0 && (mercenary ? since > WithAMercenary || inVain >= MostInVain : raised || others <= FewOthers || since > AloneWithThem);

    /// <summary>The way a wave is led: down the corridor and into the western of the two lanes south of it, a few steps at a time, each spot waited at until they come up.</summary>
    /// <param name="throne">Baal's throne.</param>
    // (The level is the same in every game: the room's one corridor, a hall, and two lanes about a block that meet again behind it. Baal sends the next wave once none is within 64 of
    // him: D2MOO, AITHINK_Fn134_BaalThrone. Run 70 off at once, out of their sight, the mummies stayed at the throne, three times of three; run4694 16:38:18-16:42:00, 2 January 2027.)
    internal static IReadOnlyList<Point> LedTo(Point throne) =>
        [.. new (int East, int South)[] { (5, 40), (5, 54), (5, 68), (4, 83), (3, 98), (-2, 113), (-7, 128), (-7, 141), (-7, 154) }
            .Select(s => new Point(throne.X + s.East, throne.Y + s.South))];

    /// <summary>Whether the character goes on to the next spot: those led stand <paramref name="off"/> from it, all come up, or the first of them upon it.</summary>
    internal static bool GoesOn(IReadOnlyCollection<double> off) => off.Count > 0 && (off.Min() <= LedUpon || off.Max() <= CameUp);

    /// <summary>The way back past them: across behind the block, up the eastern lane and through the corridor.</summary>
    /// <param name="throne">Baal's throne.</param>
    internal static IReadOnlyList<Point> BackFrom(Point throne) => [new(throne.X + 20, throne.Y + 154), new(throne.X + 20, throne.Y + 118), new(throne.X + 5, throne.Y + 80), new(throne.X + 5, throne.Y + 40)];

    // How near all of those led come before the character goes on, or the first of them; from how far off they no longer follow; and how long since the last of them came nearer, or
    // another of the wave fell, they are waited for, and at the longest: they walk at a third of a runner's pace, and some stay.
    private const int CameUp = 20, LedUpon = 6, LostThem = 32, Nearer = 2;
    private static readonly TimeSpan ComeUpWithin = TimeSpan.FromSeconds(8), AtOneSpot = TimeSpan.FromSeconds(40);

    /// <summary>Whether those led are waited for no longer: none in sight, or none come nearer and none of the others felled for long.</summary>
    internal static bool GivenUp(bool inSight, TimeSpan sinceNearer, TimeSpan waited) => !inSight || sinceNearer >= ComeUpWithin || waited >= AtOneSpot;

    // How often in one way out those lost are gone back for, and how near to them.
    private const int MostFetched = 3, FetchedFrom = 15;

    // They come out 10 to 16 from the throne: farther from it than this they are on their way after the character, however slowly. (Six mummies 20 to 33 behind at the second stop, the wait there
    // over, the next stop 27 on, out of their sight, and they were given up: run4715 20:54:07-20:54:11, 2 January 2027.)
    private const int LeftTheThrone = 20;

    /// <summary>Whether those led and lost out of sight are gone back for: last seen at <paramref name="last"/>, they had set out after the character.</summary>
    // (All six mummies led 70 from the throne for the first time, the Dark Lords of the next hall fought 47 farther on, the mummies lost, and the short way back led through them in the
    // corridor: 97 % to 44 % within two seconds, and the game left; run4713 20:28:01-20:28:23, 2 January 2027.)
    internal static bool FetchedAgain(Point throne, Point? last, int fetched) => fetched < MostFetched && last is { } there && there.DistanceTo(throne) > LeftTheThrone;

    // Waits at a spot for those led, and fights what the character can hurt meanwhile. A mummy of the greater kind walks to who it hunts only while no lesser undead, living or dead, lies within
    // its reach for raising them (D2MOO, AITHINK_Fn022_GreaterMummy; monstats.txt's aip5, 31 in Hell): else it stays by them. So the bodies are taken where the character can
    // (Redemption), and the raised felled again. (Twelve seconds of standing at each spot, struck by the raised mages, all six mummies still by the bodies, seen by the user:
    // run4709 19:34:38-19:38:42, 2 January 2027.)
    private async Task AwaitThoseLedAsync(Func<List<double>> off, Func<Monster, bool> unhurt, CancellationToken cancellationToken)
    {
        var bot = _services;
        var (began, last, nearest) = (Now(), Now(), double.MaxValue);
        bool Fought(Monster m) => m.Class != MonsterId.BaalThrone && !unhurt(m);
        bool SomeBeside() => bot.Player().Position is var here && bot.Enemies(here, CameUp).Any(Fought);
        while (off() is var now && !GoesOn(now) && !GivenUp(now.Count > 0, Now() - last, Now() - began))
        {
            if (now.Min() <= nearest - Nearer)
                (nearest, last) = (now.Min(), Now());
            if (_services.Acts.ReadyToFight is { } ready)
                await ready(cancellationToken).ConfigureAwait(false);
            if (SomeBeside())
            {
                await _services.FightNearbyAsync(CameUp, m => Fought(m) && !GoesOn(off()) && Now() - began < AtOneSpot, cancellationToken: cancellationToken).ConfigureAwait(false);
                last = Now();
            }

            await _steps.MarkAsync("waiting for what is left of the wave to follow", cancellationToken).ConfigureAwait(false);
            await bot.Clock.UntilAsync(() => GoesOn(off()) || SomeBeside(), TimeSpan.FromMilliseconds(500), "EveOfDestruction.LeadAway", cancellationToken).ConfigureAwait(false);
        }
    }

    private DateTimeOffset Now() => _services.Clock.Time.GetUtcNow();

    private async Task LeadAwayAsync(Point throne, Func<Monster, bool> unhurt, CancellationToken cancellationToken)
    {
        var bot = _services;
        Point Here() => bot.Player().Position;
        // Where the first of them was seen last.
        Point? seen = null;
        List<double> Off()
        {
            var here = Here();
            var led = bot.Enemies(here, 80).Where(unhurt).Select(m => m.Position).OrderBy(p => p.DistanceTo(here)).ToList();
            seen = led.Count > 0 ? led[0] : seen;
            return [.. led.Select(p => p.DistanceTo(here))];
        }

        Task GoAsync(Point to, string what, Func<bool>? until = null) => _services.NearestWalkable(to, 10) is { } spot
            ? bot.Bus.InvokeAsync(new Navigation.WalkTo(bot.Grid.GridHere(), spot, ArriveWithin: 4, Fight: false, Until: until, What: what), cancellationToken) : Task.CompletedTask;
        var fetched = 0;
        var back = BackFrom(throne);
        foreach (var (spot, n) in LedTo(throne).Select((s, n) => (s, n)))
        {
            await GoAsync(spot, "a lane away from Baal's throne, the wave behind").ConfigureAwait(false);
            await AwaitThoseLedAsync(Off, unhurt, cancellationToken).ConfigureAwait(false);
            Log($"Eve of Destruction: led to stop {n + 1}, {Here().DistanceTo(throne):F0} from the throne: {bot.Enemies(Here(), 80).Count(unhurt)} that nothing of theirs hurts in sight, "
                + $"the nearest {(Off() is { Count: > 0 } off ? $"{off.Min():F0} off, the farthest {off.Max():F0}" : "out of sight")}, {bot.Enemies(Here(), 80).Count(m => unhurt(m) && m.Position.DistanceTo(throne) <= ThroneRoom)} still in the room; {bot.ReadCorpses().Count(c => c.Position.DistanceTo(throne) <= WholeRoom + CameUp)} bodies about it.");
            while (!Off().Any(off => off <= LostThem) && FetchedAgain(throne, seen, fetched))
            {
                fetched++;
                Log($"Eve of Destruction: those led were lost {seen!.Value.DistanceTo(throne):F0} from the throne, {seen.Value.DistanceTo(Here()):F0} behind: back for them.");
                var there = seen.Value;
                await GoAsync(there, "those led away, lost on the way", () => Off().Any(off => off <= FetchedFrom)).ConfigureAwait(false);
                // (Not where they were: seen nowhere any more.)
                if (Off().Count == 0)
                    seen = null;
                else
                    await AwaitThoseLedAsync(Off, unhurt, cancellationToken).ConfigureAwait(false);
            }

            if (Off().Any(off => off <= LostThem))
                continue;
            // (None came along: no use in going on without them, nor in the long way round on the way back, unless they stand on the short one.)
            if (seen is not { } stand || stand.DistanceTo(throne) <= ThroneRoom)
                back = [back[^1]];
            break;
        }

        foreach (var spot in back)
            await GoAsync(spot, "Baal's throne, round the wave led away").ConfigureAwait(false);
        Log($"Eve of Destruction: back at the throne room, {bot.Enemies(Here(), 80).Count(m => m.Class != MonsterId.BaalThrone && m.Position.DistanceTo(throne) <= ThroneRoom)} of the wave in it.");
    }

    /// <summary>Whether a monster outside the throne room stands near enough to be fought from <paramref name="here"/>.</summary>
    internal static bool StandsBy(Point here, Point monster) => monster.DistanceTo(here) <= About;

    /// <summary>Whether a monster outside the throne room is fought before the waves from <paramref name="here"/>: as far off as it is shot <paramref name="fromAfar"/>, else one beside the character.</summary>
    // (A charging Assailant beside a Paladin at the portal "not asked for": walked on from with it behind, into fourteen more, 100 % to 65 % of the life within a second and the game
    // left; run4683 14:21:19-14:21:24, 2 January 2027.)
    internal static bool StandsBeside(bool fromAfar, Point here, Point monster) => monster.DistanceTo(here) <= (fromAfar ? About : Beside);

    private const int Beside = 15;

    /// <summary>Whether a new game is asked for its other monsters: so many <paramref name="immune"/> in the room, after <paramref name="tried"/> games left for it.</summary>
    internal static bool WantsOtherMonsters(int immune, int tried) => immune > MostImmune && tried < MostNewRooms;

    /// <summary>Whether a new game is asked for as those in the room take more than <see cref="MostTaken"/> of all their life by what their kinds took before.</summary>
    // (Of the 14 tries lost in the room before the waves on the night of 28 December 2026, Black Souls' lightning was in six, Dark Lords, Blood Lords, Hell Witches or Assailants in
    // the others. By the packs fought before, of 1,010 life: Assailants 500, Dark Lords 491, Black Souls and Blood Lords 337, Hell Witches 331, Oblivion Knights 292, Serpent Magi
    // 168, Doom Knights 80, Horadrim Ancients 68. A new game with other kinds takes a minute.)
    internal static bool TooHard(double expected, double life, int tried) => life > 0 && expected > life * MostTaken && tried < MostNewRooms;

    private const double MostTaken = 0.6;

    // One who fights from afar stops where the first of the room's monsters come into sight, on the way in, and fights from there with the corridor behind.
    // (Hopped to the middle of the room past twelve Blood Lords in the corridor, with 26 % mana: six of them and the room's own round the character three seconds later,
    // 100 % to 50 % of the life in two; run4297 02:10:12-02:10:19, 28 December 2026, and so most of the tries lost in the room that night.)
    private const int StopsAt = 32;

    // From the way in it fights those as far off as a cast and a step: farther ones are left to come, not gone after among the others.
    private const int FightsAt = RangedPositioning.CastRange + 10, WholeRoom = 40;

    // The room's doorway, south of the throne, and how far each step goes from there on. (The hop from the corridor went 39 steps, from where none of the room's was within StopsAt to
    // the middle of Hell Witches, Dark Lords and Doom Knights: 42 % of the life left 14 s later; run4299 02:39:54-02:40:09, 28 December 2026.)
    private const int Doorway = 70, StepIn = 14;

    /// <summary>Where one who fights from afar goes next on the way to <paramref name="spot"/>: to the doorway first, then a short step at a time, to see who is there.</summary>
    internal static Point NextStepIn(Point throne, Point spot, Point character)
    {
        if (character.DistanceTo(throne) > Doorway + AsideWithin)
            return new Point(spot.X, throne.Y + Doorway);
        var off = character.DistanceTo(spot);
        return off <= StepIn ? spot
            : new Point(character.X + (int)Math.Round((spot.X - character.X) * StepIn / off), character.Y + (int)Math.Round((spot.Y - character.Y) * StepIn / off));
    }

    // With less mana than the first it is filled to the second at the level's entrance, before the way in: the way through the Keep takes most of it.
    private const int LittleMana = 70, ManaForTheRoom = 90;

    // Those who followed them in are fought where the character stands, though the room is not theirs.
    private const int Followed = 22;

    /// <summary>Whether the way into the throne room ends here: one who fights from afar, and the room's monsters, or a wave's, in sight.</summary>
    // (A wave left standing too: back from town into the second, two hops to the waiting spot, 18 from it and 75 from their portal, 100 % to 34 % of the life in 7 s and the way home
    // too long; run4299 02:51:59-02:52:07, 28 December 2026.)
    internal static bool StopsOnTheWayIn(bool fromAfar, Point character, IEnumerable<Point> inTheRoom) =>
        fromAfar && inTheRoom.Any(m => m.DistanceTo(character) <= StopsAt);

    /// <summary>The waves and Baal through <paramref name="services"/>.</summary>
    public BaalWavesTactic(QuestServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <inheritdoc/>
    public int Priority => 20;

    /// <summary>True in the Throne of Destruction or the Worldstone Chamber.</summary>
    public bool CanUse(BossContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Player.Area is AreaId.ThroneOfDestruction or AreaId.WorldstoneChamber;
    }

    /// <summary>
    /// Out of the Worldstone Chamber: the waves fought until Baal's portal is open, and the portal taken. Then the boss the
    /// context tells (Baal) found and fought; true when they were killed.
    /// </summary>
    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        return await FightCore(context, cancellationToken).ConfigureAwait(false);
    }


    private async Task<bool> FightCore(BossContext context, CancellationToken cancellationToken)
    {
        var bot = _services;
        if (bot.Player().Area != AreaId.WorldstoneChamber)
        {
            await BeatTheWavesAsync(cancellationToken).ConfigureAwait(false);
        }

        bool BaalNear() => bot.ReadMonsters().Any(m => m.IsEnemy && context.IsBoss(m));
        await bot.ExploreAsync(BaalNear, cancellationToken: cancellationToken).ConfigureAwait(false);
        return await bot.KillBossAsync(m => m.IsEnemy && context.IsBoss(m), context.Name, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task LevelOnWavesAsync(Func<bool> until, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(until);
        return BeatTheWavesAsync(cancellationToken, until);
    }

    // Between two waves, once after each: to town for their dead mercenary, or for potions, while none is there to follow them out.
    // (Ysmira's mercenary died in the third wave and the mana ran out in the fifth, beside Lister's pack of Minions of Destruction: 74% to 30%
    // life on the way to the portal and 52% to 12% on the next, out of the game, and five waves to fight again; run4011 16:02:47-16:05:21, 24
    // December 2026.)
    private void ReadyForTheNextWave()
    {
        if (Progress.ReadyAfter == Progress.Leaders.Count)
            return;
        Progress.ReadyAfter = Progress.Leaders.Count;
        if (_services.Acts.BringBackMercenary?.Invoke() is { } why)
            throw new NeedTownException($"{why}; Baal's next wave is to come") { Errand = true };
        _services.StockUpFor("Baal's next wave", TimeSpan.Zero);
    }

    private void Log(string line) => QuestSteps.Log(_services.Logger, line);

    // The waves fought in the Throne of Destruction until Baal's portal is open; then through it.
    // (Them walks, fights and pick-ups nested, the wait between waves told as one, so the panel says the character waits, not the walk
    // before.)
    private async Task BeatTheWavesAsync(CancellationToken cancellationToken, Func<bool>? levelling = null)
    {
        var bot = _services;
        var clock = _services.Clock;
        DateTimeOffset Now() => clock.Time.GetUtcNow();

        // (The portal object is there from the start, before the waves: open once Baal has left their throne, seen
        // from close by. Taken for open at once, the character went for the portal with the first wave not yet out.)
        Point? throneSeen = null;
        var wavesBegun = Progress.BegunAt is not null;
        bool PortalOpen()
        {
            if (!bot.ReadObjects().Any(o => o.Class == ObjectId.BaalsPortal))
                return false;
            if (bot.UnitOf(MonsterId.BaalThrone) is { } baal)
            {
                throneSeen = baal;
                return false;
            }

            // (Or, never seen, where the map puts the throne, from within 20: there they are always in sight. After a
            // restart with their waves beaten the character cleared the empty room beside it, the portal taken for shut.)
            // (30 from the map's spot too: their waiting spot before the throne is 25 off it, and in a game whose waves were
            // beaten before a restart the character waited there 5 minutes at a time for a first wave that never came, run2902-2905.)
            return throneSeen is { } seen && bot.Player().Position.DistanceTo(seen) <= SeenFrom
                   || bot.PresetMonster(MonsterId.BaalThrone) is { } preset && bot.Player().Position.DistanceTo(preset) <= SeenFrom;
        }

        // (Baal on their throne is out of sight from the level's entrance: where the map places them, else there was
        // only standing at the entrance, fighting nothing.)
        Point? throne = bot.UnitOf(MonsterId.BaalThrone)
            ?? bot.PresetMonster(MonsterId.BaalThrone);
        Log($"Eve of Destruction: Baal's throne at {throne?.ToString() ?? "no known spot"}.");
        // The way out before the first step in, where nothing is near yet. (Hell Witches and Burning Souls round the second hop, 100 % to 19 % of the life in 22 s and no
        // portal anywhere: out of the game, and the room to clear anew; run4289 00:49:08-00:49:32, 28 December 2026.)
        await bot.OpenPortalHereAsync(cancellationToken).ConfigureAwait(false);
        if (throne is null)
            await bot.ExploreAsync(() => bot.UnitOf(MonsterId.BaalThrone) is not null, cancellationToken: cancellationToken).ConfigureAwait(false);
        // Only the monsters of the throne room, where the waves come out: the rest of the level is not worth the time (the
        // user, 15 December 2026).
        static bool Between(Point from, Point to, Point m) =>
            m.DistanceTo(from) + m.DistanceTo(to) <= from.DistanceTo(to) + 10;
        bool InTheRoom(Monster m) => m.Class != MonsterId.BaalThrone && (throne is not { } room || m.Position.DistanceTo(room) <= ThroneRoom);
        List<Monster> Unwanted() => bot.Player() is var me ? [.. _services.Enemies(me.Position, 80).Where(m => InTheRoom(m)
            && (_services.Acts.Monsters.IsImmune(me, m) || _services.Acts.Monsters.BlastTakesHalf(me, m) || _services.Acts.HealsItBack?.Invoke(me, m) == true))] : [];
        List<Monster> InRoom() => [.. _services.Enemies(bot.Player().Position, 80).Where(InTheRoom)];
        bool TooHardHere() => _services.Acts.ExpectedToTake is { } takes && TooHard(takes(InRoom()), bot.Player().GetStat(StatId.MaxLife) ?? 0, _newRooms);
        bool OtherMonstersWanted() => !wavesBegun && (WantsOtherMonsters(Unwanted().Count, _newRooms) || TooHardHere());
        void AskForOtherMonsters()
        {
            _newRooms++;
            var unwanted = Unwanted();
            if (unwanted.Count <= MostImmune && _services.Acts.ExpectedToTake is { } takes && InRoom() is { Count: > 0 } there)
                throw new TooDangerousException($"Those in Baal's throne room took {takes(there) / Math.Max(1, bot.Player().GetStat(StatId.MaxLife) ?? 0) * 100:F0}% of their life in fights before "
                    + $"({string.Join(", ", there.Select(m => bot.NameOf(m.Class)).Distinct())}): a new game, for other monsters there.");
            throw new TooDangerousException($"{unwanted.Count} monsters in Baal's throne room that no skill of the character's hurts for good, or whose blast takes half their life ({string.Join(", ", unwanted.Select(m => bot.NameOf(m.Class)).Distinct())}): "
                + "a new game, for other monsters there.");
        }

        // The waves come out before the throne: fought there until Baal has gone through their portal.
        var until = Now().AddMinutes(12);
        var lastFight = Now();
        var lastInputs = _services.InputCount;
        // (Levelling, their portal counts only once a wave's leader has been seen: from the throne room they were taken for gone
        // before any wave, and the character left after 40 s each time for a new game. 15 December 2026, 22:47.)
        // (Levelling: over once the fifth wave's leader has come out and none is left about. Baal on their throne is not in
        // sight from their spot, so they were taken for gone through their portal the moment the first wave came out: the character left
        // before it reached them, 22:54, 15 December 2026.)
        var leadersBefore = Progress.Leaders.Count;
        // Where the last walk to their waiting spot ended short of it.
        Point? endedShort = null;
        var afar = _services.Acts.Profile().Style.FightsFromAfar;
        bool InSight() => afar && bot.Player().Position is var here && StopsOnTheWayIn(afar, here, _services.Enemies(here, StopsAt).Where(InTheRoom).Select(m => m.Position));
        // The room's own, and those beside the character too: they came after it.
        // (A wave drawn down the aisle is out of the room too.)
        Func<Monster, bool> Theirs() => bot.Player().Position is var here
            ? m => InTheRoom(m) || m.Class != MonsterId.BaalThrone && StandsBeside(afar || wavesBegun, here, m.Position) : InTheRoom;
        if (afar && !wavesBegun && bot.Player() is { ManaPercent: < LittleMana } low && throne is { } seat0 && low.Position.DistanceTo(seat0) > ThroneRoom + StopsAt)
            await _services.TopUpManaAsync(ManaForTheRoom, cancellationToken).ConfigureAwait(false);
        // (Levelling too, their portal open: the waves were beaten before the character came, in the same game kept over a restart.)
        bool Over() => PortalOpen() || levelling is not null
            && Progress.Leaders.Count - leadersBefore >= 5 && !_services.Enemies(bot.Player().Position, 80).Any(m => m.Class != MonsterId.BaalThrone);
        // (Told once a wave: what is thrown is in sight for a while, and ends one wait only.)
        bool Told() => Now() - Progress.BegunAt <= LayEvery;
        bool WaveComing() => bot.ReadMissiles().Any(m => m.Name is { } name && name.StartsWith(WaveIsThrown, StringComparison.OrdinalIgnoreCase));
        DateTimeOffset? fellBack = null;
        // Thrown ahead once for each wave awaited: told by the last fight before it.
        DateTimeOffset? thrownAfter = null;
        bool HeldThere() => bot.Player().Position is var here && IsHeldThere(here,
            [.. bot.ReadMonsters().Where(m => (m.IsMercenary || m.IsPet && !TrapPlacement.IsTrapUnit(m.Class)) && m.LifePercent > 0).Select(m => m.Position)],
            [.. _services.Enemies(here, 80).Where(InTheRoom).Select(m => m.Position)]);
        // What no skill of theirs hurts, since when it has been met, asked of every monster of a fight: looked for anew four times a second at most.
        bool Unhurt(Monster m) => m.Class != MonsterId.BaalThrone && _services.Acts.Monsters.IsImmune(bot.Player(), m);
        (DateTimeOffset At, bool Is) leads = (DateTimeOffset.MinValue, false);
        DateTimeOffset? metThem = null;
        var entered = Now();
        var (unhurtBefore, backAtThem) = (0, Progress.UnhurtLife is not null);
        // The life left of them, added up, as that time began.
        var lifeThen = 0;
        bool LeadsThemAway()
        {
            if (Now() - leads.At < TimeSpan.FromMilliseconds(250))
                return leads.Is;
            if (!wavesBegun || throne is null || Progress.LedAway >= MostLedAway || _services.Acts.BlastReady?.Invoke(bot.Player()) == true)
                return false;
            var wave = _services.Enemies(bot.Player().Position, 80).Where(m => InTheRoom(m) || m.Class != MonsterId.BaalThrone && StandsBy(bot.Player().Position, m.Position)).ToList();
            var immune = wave.Count(Unhurt);
            var mercenary = bot.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0);
            var life = wave.Where(Unhurt).Sum(m => m.LifePercent ?? 0);
            // (Since the last of them fell, or the mercenary last took something off them.)
            if (metThem is null || immune < unhurtBefore || mercenary && !InVain(lifeThen, life))
                (metThem, lifeThen) = (Now(), life);
            if (immune == 0)
                metThem = null;
            unhurtBefore = immune;
            if (backAtThem && immune > 0)
            {
                backAtThem = false;
                Log($"Eve of Destruction: back with the mercenary at those only they hurt, {LifeOf(wave)} % of life left; {Progress.UnhurtLife} % in all as the character went home.");
            }

            leads = (Now(), metThem is { } met && LedAway(immune, wave.Count - immune, mercenary, Now() - met,
                raised: wave.Exists(m => Unhurt(m) && _services.Acts.Monsters.RaisesTheDead(m)), inVain: Progress.TripsInVain));
            if (leads.Is)
                Log($"Eve of Destruction: {immune} that nothing of the character's hurts, {LifeOf(wave)} % of life left, {lifeThen} % in all {(Now() - metThem)?.TotalSeconds:F0} s ago and {life} % now.");
            return leads.Is;
        }

        string LifeOf(IEnumerable<Monster> wave) => string.Join(", ", wave.Where(Unhurt).Select(m => m.LifePercent ?? 0).OrderDescending());

        // (Looked at ten times a second at most: asked of every monster of a fight.)
        (DateTimeOffset At, bool Is) saves = (DateTimeOffset.MinValue, false);
        bool SavesThem()
        {
            if (Now() - saves.At < TimeSpan.FromMilliseconds(100))
                return saves.Is;
            saves = (Now(), bot.ReadMonsters().FirstOrDefault(m => m.IsMercenary)?.LifePercent is var life and > 0 and <= MercenarySaved
                && _services.Enemies(bot.Player().Position, About).ToList() is var round
                && !StaysAllTheSame(Progress.TookThemHome, Now() - entered, round.Count(Unhurt))
                && SavesMercenary(life, round.Count, round.Count(Unhurt), new Inventory { Items = _services.ReadItems() }.TownPortalCharges()));
            return saves.Is;
        }

        void SaveThem()
        {
            if (!SavesThem())
                return;
            var at = bot.ReadMonsters().FirstOrDefault(m => m.IsMercenary)?.LifePercent ?? 0;
            var left = _services.Enemies(bot.Player().Position, 80).Where(Unhurt).ToList();
            if (left.Count == 0 || !wavesBegun)
            {
                Progress.TookThemHome = true;
                throw new NeedTownException($"The mercenary is at {at}%, about to die in Baal's throne room: to the healer with them, and back") { Errand = true };
            }

            var life = left.Sum(m => m.LifePercent ?? 0);
            Progress.TripsInVain = Progress.UnhurtLife is { } before && InVain(before, life) ? Progress.TripsInVain + 1 : 0;
            Progress.UnhurtLife = life;
            Log($"Eve of Destruction: {left.Count} that only the mercenary hurts left, {LifeOf(left)} % of life.");
            throw new NeedTownException($"The mercenary is at {at}%, and only they hurt what is left of the wave: to the healer with them, and back") { Errand = true };
        }

        bool JustFellBack() => Now() - fellBack is { } since && since <= LetsThemCome && (since <= SetsOut || !HeldThere());
        while (!Over() && Now() < until && levelling?.Invoke() != true)
        {
            if (WaveComing())
            {
                if (!Told())
                    Log("Eve of Destruction: a wave is about to come out.");
                wavesBegun = true;
                _newRooms = 0;
                Progress.BegunAt = lastFight = Now();
            }

            throne ??= bot.UnitOf(MonsterId.BaalThrone);
            if (OtherMonstersWanted())
                AskForOtherMonsters();

            // Waited for off to the side of the throne (26 east, 15 south of it), out of where the waves come out:
            // 11 in front of it, the fourth wave came out on top of them and killed them.
            // (The spot itself is off the platform's edge: walked to forever. The nearest open ground to it, and
            // near it is near enough.)
            // (16 east, 18 south since the area skill laid ahead: 26 east was out of its reach of the spot they come out at.)
            // (The open aisle straight south of the throne, 4 east and 27 south of it: kolbot's Baal.js waiting spot, 10 behind
            // where the waves come out, with nothing between. 17 east, 20 south was among the pillars: the character stuck behind one
            // as wave 2 came on and died, 23:06, 15 December 2026.) Only gone to while none is near: walking back to it with
            // the wave on them, the character never fought.
            // (Not again from where the last walk there ended short of it: that walk would end there again, and every
            // 200 ms loop would start it anew, the stop-and-start the AsideWithin above was for.)
            if (throne is { } at && WaitsAt(at, afar) is var (waits, within) && bot.Player().Position.DistanceTo(waits) is var toGo
                && _services.NearestWalkable(afar && toGo > within ? NextStepIn(at, waits, bot.Player().Position) : waits, 10) is { } aside
                && bot.Player().Position.DistanceTo(aside) > within && !(endedShort is { } end && bot.Player().Position.DistanceTo(end) <= 2)
                && !_services.Enemies(bot.Player().Position, 20).Any(InTheRoom) && !JustFellBack()
                // (Nor while they stand between them and it, or on it: got clear of the Doom Knights 20 off, the character teleported
                // straight back through them to the spot and left the game at 45 %, run2881 09:18:28.)
                && !_services.Enemies(bot.Player().Position, 80).Any(m => InTheRoom(m) && (m.Position.DistanceTo(aside) <= 15
                    || Between(bot.Player().Position, aside, m.Position))))
            {
                var from = bot.Player().Position;
                // (Within 10: closer, at the platform's edge, the last steps went nowhere, 5 to 7 s at a time.)
                await bot.WalkAsync(aside, arriveWithin: within, until: () => PortalOpen() || OtherMonstersWanted() || InSight() || SavesThem(), cancellationToken: cancellationToken).ConfigureAwait(false);
                SaveThem();
                // (Told when it ends short: where, how far off, and from where, to find what holds them there.)
                if (bot.Player().Position is var stood && stood.DistanceTo(aside) > within && !PortalOpen() && !OtherMonstersWanted() && !InSight())
                {
                    endedShort = stood;
                    Log($"Eve of Destruction: the walk to their waiting spot at {aside} ended {stood.DistanceTo(aside):F0} off it, at {stood} (from {from}); "
                        + "waiting here, not walked again from here.");
                }
            }
            // A wave's leader (Baal Subject 1 to 5, super uniques) seen: the waves have begun.
            // (Their bodies too: Baal Subject 4 was fought and killed on the walk back from town, never seen alive here.)
            if (bot.ReadMonsters().FirstOrDefault(m => m.Type == MonsterType.SuperUnique && bot.Player().Position.DistanceTo(m.Position) <= 80) is { } leader)
            {
                wavesBegun = true;
                _newRooms = 0;
                Progress.BegunAt = Now();
                // Where a wave's leader is first seen, alive and before the throne, is where the waves come out.
                if (leader.GetStat(StatId.Life) > 0 && !Progress.Leaders.Contains(leader.Id) && throne is { } t && leader.Position.DistanceTo(t) <= 25)
                {
                    Progress.Leaders.Add(leader.Id);
                    Log($"Eve of Destruction: {leader.Class} came out at {Math.Round(leader.Position.X - (double)t.X)} east, {Math.Round(leader.Position.Y - (double)t.Y)} south of the throne.");
                }
            }
            // (Asked once more, before a fight with them and not after it.)
            if (OtherMonstersWanted())
                AskForOtherMonsters();
            if (wavesBegun && !(Now() - fellBack <= OnceIn) && bot.UnitOf(MonsterId.BaalThrone) is { } sits && bot.Player().Position is var stands0
                && FallsBack(sits, stands0, afar, WaveComing(), [.. _services.Enemies(stands0, 80).Where(InTheRoom).Select(m => m.Position)],
                    _services.Acts.BlastReady?.Invoke(bot.Player()) == true)
                && _services.NearestWalkable(new Point(sits.X, sits.Y + FallsBackTo), 10) is { } aisle)
            {
                Log("Eve of Destruction: back down the aisle, out of Baal's curse; the wave is fought there.");
                await bot.WalkAsync(aisle, arriveWithin: 5, until: PortalOpen, cancellationToken: cancellationToken).ConfigureAwait(false);
                fellBack = Now();
            }

            var theirs = Theirs();
            await _services.FightNearbyAsync(JustFellBack() ? Followed : afar && !wavesBegun ? FightsAt : WholeRoom, m => theirs(m) && !LeadsThemAway() && !SavesThem(), cancellationToken: cancellationToken).ConfigureAwait(false);
            SaveThem();
            if (LeadsThemAway() && throne is { } from0)
            {
                // (Their mercenary first, who can kill them: dead, and led away each time though the gold for them was there, the mummies were back at the throne every time;
                // run4715 20:52:03-20:54:15, 2 January 2027.)
                if (!bot.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0) && _services.Acts.BringBackMercenaryNow?.Invoke() is { } fetch)
                    throw new NeedTownException($"{fetch}; only the mercenary hurts what raises the rest of Baal's wave") { Errand = true };
                Progress.LedAway++;
                (Progress.UnhurtLife, Progress.TripsInVain) = (null, 0);
                Log("Eve of Destruction: nothing of theirs hurts what raises the rest of this wave: led out of the throne room, for Baal to send the next.");
                await LeadAwayAsync(from0, Unhurt, cancellationToken).ConfigureAwait(false);
                (metThem, leads, lastFight) = (null, (Now(), false), Now());
                continue;
            }

            // The waves over (none about, Baal not in sight): up to their throne, where their portal is seen to be open. (It
            // is taken for open only from within 30 of it: after the fifth wave the character stood 40 off, waiting in silence.)
            // (From beyond those 30 only: from beyond 20 it took them off their waiting spot, 27 from the throne, and back,
            // 4 times a second and 1.2 s idle each, while their mercenary died alone, run2862, 05:37, 16 December 2026.)
            // (One who waits from afar stands 32 off: from there only once the fifth wave is out, or none has come for a while.)
            var spot = throne ?? throneSeen;
            if (wavesBegun && spot is { } seat && bot.Player().Position.DistanceTo(seat) is > 30 and var offTheThrone
                && (offTheThrone > SeenFrom || Progress.Leaders.Count - leadersBefore >= 5 || Now() - lastFight > TimeSpan.FromSeconds(15))
                && !_services.Enemies(bot.Player().Position, 80).Any(m => m.Class != MonsterId.BaalThrone)
                && bot.UnitOf(MonsterId.BaalThrone) is null)
            {
                Log($"Eve of Destruction: no monster about and Baal not in sight; up to their throne at {seat}.");
                await bot.WalkAsync(seat, arriveWithin: 15, until: PortalOpen, cancellationToken: cancellationToken).ConfigureAwait(false);
                throneSeen ??= seat;
            }
            if (!_services.Enemies(bot.Player().Position, About).Any())
            {
                // (Said, not left to the last walk: the panel read "walking to a Super Mana Potion on the ground" as the character
                // stood waiting, run2873, 16 December 2026.)
                await _steps.MarkAsync(wavesBegun ? "waiting for Baal's next wave" : "waiting for Baal's first wave", cancellationToken).ConfigureAwait(false);
                // Their belt refilled from their bag between waves: standing on their spot no walk refills it. (Run2862, 05:37, 16
                // December 2026: 0 healing in the belt and 4 Greater Healing potions in the bag, their mercenary left at 15% to
                // the Venom Lords and dead.)
                if (_services.Acts.Belt is { } belt)
                    await belt.RefillBeltWhenQuietAsync(cancellationToken).ConfigureAwait(false);
                if (!_services.Enemies(bot.Player().Position, 80).Any(InTheRoom))
                    ReadyForTheNextWave();
                // (The second wave met with half of the mana, and nothing but one hammer where it came out: run4709 19:34:19, 2 January 2027.)
                if (wavesBegun && bot.Player() is { ManaPercent: < ManaForAWave } && Progress.Leaders.Count - leadersBefore < 5)
                    _services.Acts.Precast?.Potion?.Invoke();
                // (Aldren went down the aisle as each wave was called, and threw the first hammer two seconds after it was out; run4679 13:43:23 and 13:44:03, 2 January 2027.)
                if (throne is { } out0 && thrownAfter != lastFight && Now() - lastFight >= HammersAfter && Progress.Leaders.Count - leadersBefore < 5
                    && _services.Acts.Precast?.Hammers is { CanThrow: true } hammers && !_services.Enemies(bot.Player().Position, 80).Any(InTheRoom)
                    && _services.NearestWalkable(HammersFrom(out0), 5) is { } amid)
                {
                    thrownAfter = lastFight;
                    bool There() => Over() || _services.Enemies(amid, About).Any(InTheRoom);
                    await bot.WalkAsync(amid, arriveWithin: 2, until: There, cancellationToken: cancellationToken).ConfigureAwait(false);
                    if (await hammers.ThrowAsync(amid, WhereItComesOut, There, cancellationToken).ConfigureAwait(false))
                        continue;
                }

                // The next wave comes out into their area skill, laid as it is about to, or so long before as it stays there; traps, which last, while none is about.
                if (throne is { } th && _services.Acts.Precast is { } precast && Now() - _laid > LayEvery && bot.Player() is var character
                    && (WaveComing()
                        ? await precast.LayAsync(LaidAt(th, character.Position), WhereItComesOut, cancellationToken).ConfigureAwait(false)
                        : lastFight + SoonestWave - Now() is var comesIn && comesIn > -LaidPastIt && Progress.Leaders.Count - leadersBefore < 5
                            && await precast.LayLastingAsync(LaidAt(th, character.Position), WhereItComesOut, comesIn, cancellationToken).ConfigureAwait(false)
                          || character.GetStat(StatId.Mana) >= character.GetStat(StatId.MaxMana) / 2
                            && await precast.LayTrapsAsync(LaidAt(th, character.Position), WhereItComesOut, WaveComing, cancellationToken).ConfigureAwait(false)))
                {
                    _laid = Now();
                }

                // (Before the waves only: between them the loot lies before the throne, where the next comes
                // out; the character went for it after Baal Subject 4 and wave 5's minions killed them there in a second.)
                if (!wavesBegun)
                    await bot.PickUpAsync(25, cancellationToken: cancellationToken).ConfigureAwait(false);
                // Quiet for a while: the waves wait for the throne room's own monsters to die, some out of reach
                // of the spot beside it (the character stood there 80 s with no wave): the room before the throne cleared.
                // (Only before the first wave: between waves, before the throne is where the next one comes out.)
                // (At once with some of them known to be left, by one who fights from afar: they are gone up to until they come into sight, not into their middle.)
                if (!wavesBegun && throne is { } room && Now() - lastFight is var quiet
                    && (quiet > TimeSpan.FromSeconds(8) || afar && quiet > TimeSpan.FromSeconds(1) && InRoom().Count > 0))
                {
                    Log("Eve of Destruction: no wave yet; clearing the throne room.");
                    var stands = bot.Player().Position;
                    var (to, near) = afar && InRoom().MinBy(m => stands.DistanceTo(m.Position)) is { } next ? (next.Position, FightsAt - 6) : (new Point(room.X, room.Y + 18), 6);
                    await bot.WalkAsync(to, arriveWithin: near, until: PortalOpen, cancellationToken: cancellationToken).ConfigureAwait(false);
                    await _services.FightNearbyAsync(45, InTheRoom, cancellationToken: cancellationToken).ConfigureAwait(false);
                    lastFight = Now();
                }
                // Begun, and quiet for 20 s: the wave's stragglers are elsewhere (wave 5's minions followed them to
                // their portal by the entrance and stayed there, and the character waited beside the throne with the wave never
                // over): the nearest of them sought out.
                else if (wavesBegun && Now() - lastFight > TimeSpan.FromSeconds(20)
                         && bot.Player().Position is var from && _services.Enemies(from, 200).Where(InTheRoom)
                             .MinBy(m => from.DistanceTo(m.Position)) is { } straggler)
                {
                    Log($"Eve of Destruction: no wave for 20 s; after a straggler, {straggler.Class} at {straggler.Position}.");
                    await bot.WalkAsync(straggler.Position, arriveWithin: 15, until: PortalOpen, cancellationToken: cancellationToken).ConfigureAwait(false);
                    await _services.FightNearbyAsync(30, InTheRoom, cancellationToken: cancellationToken).ConfigureAwait(false);
                    lastFight = Now();
                }
            }
            // Monsters near: a fight going on only while the character does something (any input). None for 8 s, they are
            // out of their reach from here (Baal Subject 1 and their Fallen behind a pillar, given up on: the character stood 90 s
            // beside them, then died to them with no input at all; their life, which comes back, said a fight went on).
            else if (_services.InputCount != lastInputs)
            {
                lastInputs = _services.InputCount;
                lastFight = Now();
            }
            else if (Now() - lastFight is var stood
                     // (Not one the character cannot hurt: walking up to it put them among Doom Knights, run2879 08:58; the clearer gets them clear of those.)
                     && bot.Player() is var now && _services.Enemies(now.Position, About).Where(m => m.Class != MonsterId.BaalThrone && !_services.Acts.Monsters.IsImmune(now, m))
                         .OrderBy(m => m.Type == MonsterType.SuperUnique ? 0 : 1)
                         .ThenBy(m => now.Position.DistanceTo(m.Position)).FirstOrDefault() is { } untouched
                     // (A wave is let come for a while after falling back from it.)
                     && stood > StandsAtMost(afar && !JustFellBack(), now.Position.DistanceTo(untouched.Position)))
            {
                // (Why the fight passed it by, told: a Doom Knight stood on them for 8 s, never fought, run2875, 07:13:36.)
                var me = bot.Player();
                Log($"Eve of Destruction: no input for {stood.TotalSeconds:F0} s beside {untouched.Class} at {untouched.Position} ({me.Position.DistanceTo(untouched.Position):F0} from them, "
                    + $"{(InTheRoom(untouched) ? "in" : "out of")} the throne room, {(_services.Acts.Monsters.IsImmune(me, untouched) ? "immune to their skills" : "not immune")}, life {untouched.LifePercent}%); up to it.");
                await bot.WalkAsync(untouched.Position, arriveWithin: afar && me.Position.DistanceTo(untouched.Position) > RangedPositioning.CastRange ? RangedPositioning.CastRange - 4 : 6, until: PortalOpen, cancellationToken: cancellationToken).ConfigureAwait(false);
                await _services.FightNearbyAsync(20, InTheRoom, cancellationToken: cancellationToken).ConfigureAwait(false);
                lastFight = Now();
            }
            // Only such as nothing of theirs hurts, the mercenary dead or given up on them: the waves do not come while they live. (13 s of standing by a Hell
            // Witch, 91 % to 46 % life; run4071 08:06:20-08:06:33 and 08:06:43-08:06:51, 25 December 2026.)
            else if (Now() - lastFight > TimeSpan.FromSeconds(8) && !wavesBegun && _newRooms < MostNewRooms && Unwanted().Count > 0)
            {
                AskForOtherMonsters();
            }
            // (Begun, the same: with the mercenary dead and no dead left to blow up, the next wave never comes. Achmel's four mummies and a Necromancer standing by them for minutes, until the quest's
            // own 12 were over; run4617 18:29:43-18:33:01, 1 January 2027.)
            else if (Now() - lastFight > TimeSpan.FromSeconds(8) && wavesBegun && bot.Player() is var stuck
                     && OnlyTheUnhurt([.. _services.Enemies(stuck.Position, 80).Where(InTheRoom).Select(m => _services.Acts.Monsters.IsImmune(stuck, m))],
                         bot.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0)))
            {
                if (_services.Acts.BringBackMercenary?.Invoke() is { } why)
                    throw new NeedTownException($"{why}; what is left of the wave none of the character's skills hurts") { Errand = true };
                throw new TooDangerousException("What is left of Baal's wave none of the character's skills hurts, the mercenary is dead and no corpse lies by it to blow up: a new game.");
            }

            // (A look between rounds, ended the moment the waves are over, or one is about to come out.)
            await clock.UntilAsync(() => Over() || !Told() && WaveComing(), TimeSpan.FromMilliseconds(200), "EveOfDestructionQuest.Run", cancellationToken).ConfigureAwait(false);
        }

        // Levelling: the waves beaten (or the level reached), the loot picked up; their portal is not for them. A new game brings
        // them back.
        if (levelling is not null)
        {
            Log(Over() ? "Eve of Destruction: the waves beaten, for the experience." : "Eve of Destruction: levelled on the waves.");
            await bot.PickUpAsync(40, cancellationToken: cancellationToken).ConfigureAwait(false);
            // The waves beaten, Baal themselves tried: past them the character is ready for them whatever the place's forecast said
            // (the user, 16 December 2026; the character levelled on the waves an hour with their portal open and never went in).
            if (!PortalOpen())
                return;
            Log("Eve of Destruction: the waves beaten; through their portal, to try Baal.");
            bool through = default;
            through = await bot.UseObjectAsync(ObjectId.BaalsPortal, until: () => bot.Player().Area == AreaId.WorldstoneChamber, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!through)
                return;
            bool BaalNear() => bot.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.BaalCrab);
            await bot.ExploreAsync(BaalNear, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.KillBossAsync(m => m.IsEnemy && m.Class == MonsterId.BaalCrab, "Baal", cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!PortalOpen())
            throw new NavigationStuckException("Baal's portal did not open.");
        bot.Proof("the waves beaten");
        // The waves' loot, left lying until now.
        await bot.PickUpAsync(40, cancellationToken: cancellationToken).ConfigureAwait(false);
        bool taken = default;
        taken = await bot.UseObjectAsync(ObjectId.BaalsPortal, until: () => bot.Player().Area == AreaId.WorldstoneChamber, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!taken)
            throw new NavigationStuckException("Could not take Baal's portal.");
        await bot.WaitForAreaAsync(AreaId.WorldstoneChamber, seconds: 20, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
