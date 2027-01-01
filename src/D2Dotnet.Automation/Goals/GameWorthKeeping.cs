using D2Dotnet.Automation.Quests.Act4;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Goals;

/// <summary>
/// Whether leaving the game would lose something done in it, so that what begins a new one (a trip to an easier difficulty's shops, a round of
/// the Countess) waits: Baal's waves begun, a boss left hurt with a town portal standing beside it, a quest
/// broken off for town with the portal back to it open, the way to Diablo begun, or Mephisto dead and the Hell Gate not yet taken.
/// </summary>
// (Off to Normal's shops for a Broad Sword with Andariel at 56 % and the portal to it open, which the next game's has whole again: run4076 09:11:11,
// 25 December 2026. Only the Chaos Sanctuary was asked about before.)
// (And a quest broken off: out of the River of Flame for mana, the way to Diablo half cleared and the portal open, to three rounds of the Countess and
// ten minutes later over the same ground again; run4114 20:58:22; and out of the Flayer Jungle to a shop trip, run4023 20:15:58.)
public sealed class GameWorthKeeping(PortalTracker portal, RetreatOptions retreat, ChaosSanctuaryProgress chaos)
{
    /// <summary>True while a town portal of the character's stands where a boss is fought by coming back to it (<see cref="RetreatOptions.HitAndRunAreas"/>) or behind one, or while <see cref="HurtBossLeft"/> or <see cref="WavesUnderWay"/>.</summary>
    public bool BossWaits => portal.Area is { } there && (retreat.HitAndRunAreas.Contains(there) || portal.BossLevel == there || portal.IsBehindABoss(there)) || FightUnderWay || SomeOfThemFell?.Invoke() == true;

    /// <summary>True while a quest's boss was left worn down in this game, or some of Baal's waves were beaten: what a new game would have whole again.</summary>
    public bool FightUnderWay => HurtBossLeft?.Invoke() == true || WavesUnderWay?.Invoke() == true;

    /// <summary>Whether some of Baal's waves were beaten in this game and Baal is still to be, with potions or the gold for them at hand (null: not known, taken for no).</summary>
    // (Four of the second wave's five that raise the dead killed, the portal given up for the way over the ground as five stood round it, and off to the tombs of
    // Nightmare for gold with 8,175 left and a full belt: every wave whole again; run4286 00:21:39-00:21:43, 28 December 2026.)
    public Func<bool>? WavesUnderWay { get; init; }

    /// <summary>
    /// Whether some of a quest's bosses who stand together (the High Council) were killed in this game and others still live, with potions or the gold for them at hand
    /// (null: not known, taken for no). Not a fight a new draw of their enchantments is never worth, as <see cref="FightUnderWay"/> is.
    /// </summary>
    // (All but two of the Council dead, Ismail Vilehand at 13 %, and off to the Jail for gold and from there to the Countess, a new game after her: run4582 09:48:27-09:54:02, 31 December 2026.)
    public Func<bool>? SomeOfThemFell { get; init; }

    /// <summary>Whether a quest's boss, wherever they are fought, was left in this game with half of their life or less (null: not known, taken for no).</summary>
    public Func<bool>? HurtBossLeft { get; init; }

    /// <summary>
    /// Whether a boss, the open Hell Gate, or a quest broken off for town whose portal stands, is gone back to before gold is farmed: one that waits, unless what is left is only for the mercenary to hurt and they are dead, or the way there is not won without them. One the character
    /// has taken to half of their life or less is the character's to finish, whatever else was left standing for the mercenary.
    /// </summary>
    /// <param name="onlyMercenaryHurts">Whether something is left that only the mercenary hurts, or a way not won without them, and they are dead.</param>
    // (Duriel left at 14 % with the portal beside them, and the character off to the Jail for the mercenary's price: a pack immune to cold in the field had
    // been left for the mercenary; run4205 01:53:35-01:54:08, 27 December 2026.)
    // (Nor with the Hell Gate open before the character: 954 gold short for the mercenary, off to Nightmare for it 34 s after Mephisto fell, and two levels of the Durance to
    // cross again for the gate; run4373 19:39:35, 28 December 2026.)
    public bool BossBeforeGold(bool onlyMercenaryHurts) => HellGateWaits || FightUnderWay || ((BossWaits || QuestWaits) && !onlyMercenaryHurts);

    /// <summary>True while the portal stands that leads back to a quest broken off for town.</summary>
    public bool QuestWaits => portal.QuestWaits;

    /// <summary>True while a level holds a quest broken off for town in this game, whatever portal was taken since (<see cref="PortalTracker.QuestLeftIn"/>).</summary>
    public bool QuestLeft => portal.QuestLeftIn is not null;

    /// <summary>Whether Mephisto was killed in this game (null: not known, taken for no).</summary>
    public Func<bool>? MephistoDead { get; init; }

    /// <summary>Whether the character has been in the Pandemonium Fortress on this difficulty (null: not known, taken for yes).</summary>
    public Func<bool>? PandemoniumFortressReached { get; init; }

    /// <summary>True while the Hell Gate, open only in the game Mephisto died in, is the way to Act 4 and not yet taken.</summary>
    // (Off to the Countess a second after Mephisto's death: Mephisto to kill again for the gate, two more tries and the mercenary dead twice;
    // run4181 16:51:35, run4182 17:10:04-17:14:27, 26 December 2026.)
    public bool HellGateWaits => MephistoDead?.Invoke() == true && PandemoniumFortressReached?.Invoke() == false;

    /// <summary>True while the character stands where a fight begins, whichever way it went before: the way there is behind them in this game alone.</summary>
    // (An altar that took no touch on Arreat Summit, and off to Normal's shops for a shield base, the Ancients' Way to cross again: run4541 20:24:39 and run4542 20:39:19, 30 December 2026.)
    public bool StandsAtTheFight => portal.In is { } here && here.BeginsAnew();

    /// <summary>True while the game is not to be left.</summary>
    public bool Now => StandsAtTheFight || BossWaits || QuestWaits || QuestLeft || chaos.KeepsGame || HellGateWaits;
}
