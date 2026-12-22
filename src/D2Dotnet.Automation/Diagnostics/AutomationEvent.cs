namespace D2Dotnet.Automation.Diagnostics;

/// <summary>
/// Something that happened in the automation, published on <see cref="IAutomationEvents"/> for whoever shows or keeps
/// it (the overlay, the proof trail, the log): library code never draws or takes a screenshot itself (.claude/rules/design.md,
/// principle 12).
/// </summary>
public abstract record AutomationEvent;

/// <summary>A line was logged (the bot's log: what the overlay's recent lines and events are made of).</summary>
/// <param name="Message">The line, without its time.</param>
public sealed record LogWritten(string Message) : AutomationEvent;

/// <summary>The character came into another area (the heartbeat's <c>AreaArrivalGuard</c>).</summary>
/// <param name="Area">The area the character is in now.</param>
public sealed record AreaEntered(AreaId Area) : AutomationEvent;

/// <summary>The character died (the heartbeat's <c>DeathGuard</c>, just before its <c>CharacterDiedException</c>).</summary>
/// <param name="Area">Where the character died.</param>
/// <param name="Position">Where in <paramref name="Area"/>, in subtiles.</param>
public sealed record CharacterDied(AreaId Area, Point Position) : AutomationEvent;

/// <summary>The character stayed too long in one place (the heartbeat's <c>StuckWatchdog</c>, just before it stops).</summary>
/// <param name="Message">What the stop says: where, for how long, and the step the character was on.</param>
public sealed record CharacterStuck(string Message) : AutomationEvent;

/// <summary>
/// The bot's flow gave no heartbeat for <see cref="Watchdog.HungAfter"/> while the character was in play: it awaits something that never
/// comes, and no guard can stop it, as guards run at its beats. <paramref name="Message"/> says where it was.
/// </summary>
/// <param name="Message">What the flow was in and since when, for the log and the proof trail.</param>
public sealed record FlowHung(string Message) : AutomationEvent;

/// <summary>
/// A moment worth a picture (a boss found and killed, a quest done, a death...): the proof trail takes a screenshot
/// named after it when one runs.
/// </summary>
/// <param name="Moment">The moment in a few words ("Duriel dead"), or empty for the trail's regular picture.</param>
/// <param name="LogScreenshot">Whether the screenshot's path is logged.</param>
public sealed record KeyMoment(string Moment, bool LogScreenshot = true) : AutomationEvent;

/// <summary>
/// The character took up an activity (a quest, an errand, gold farming): the overlay's panel names it at its top (stage 68 of
/// .claude/rules/design.md: the SampleBot's static Overlay.Quest, set where its goal runner tried and started one).
/// </summary>
/// <param name="Title">The activity's title, as a player would say it.</param>
public sealed record ActivityStarted(string Title) : AutomationEvent;

/// <summary>Which quest rewards the character has not collected yet, told before each activity: the overlay's panel names them.</summary>
/// <param name="Rewards">The rewards as a player says them ("Charsi's imbue"); empty: none waits.</param>
public sealed record RewardsWaiting(IReadOnlyList<string> Rewards) : AutomationEvent;

/// <summary>
/// The character aimed an attack: at a monster, or at the ground where a pack is or will be. The overlay draws a line from them to it
/// with the skill's icon, one for each kind of attack.
/// </summary>
/// <param name="Kind">How the attack reaches: a missile that flies there, a blow, or a blast all round where it lands.</param>
/// <param name="Skill">The skill cast; <see cref="SkillId.None"/> for their weapon's plain attack.</param>
/// <param name="Target">Where it goes, in subtiles of their area.</param>
public sealed record AttackAimed(AttackKind Kind, SkillId Skill, Point Target) : AutomationEvent;

/// <summary>How an attack reaches its target.</summary>
public enum AttackKind
{
    /// <summary>A missile that flies to it (a Fire Bolt, a Bone Spear, an arrow).</summary>
    Bolt,

    /// <summary>A blow of their weapon, or a skill that strikes with it.</summary>
    Melee,

    /// <summary>A blast that hits all round where it lands (a Meteor, a Frozen Orb, a Fire Ball).</summary>
    Area,
}
