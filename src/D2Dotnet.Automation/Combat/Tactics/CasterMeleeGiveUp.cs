using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the staff past Normal, of what stage 35 left as the SampleBot's LegacyFightTail
// (Bot.Fight.cs), moved verbatim with its comments; the difficulty is the act's as last generated (the bot's _act), the
// melee the IAttackStrategy's. Stage 43: only for a build whose melee is a fallback (CombatStyle.MeleeIsFallback, section
// 6.3), so it can no longer gut a melee build; every built-in profile's is, so nothing changes for them.

/// <summary>Past Normal, no skill of theirs hurts the target and others are about, or a swing hardly ever hits it: not with the staff.</summary>
public sealed class CasterMeleeGiveUp : IFightTactic
{
    private readonly MonsterQueries _monsters;
    private readonly IAttackStrategy _attack;
    private readonly IActMap _acts;
    private readonly ILogger _logger;
    private readonly ICharacterProfileProvider _profiles;

    /// <summary>Leaves a target only the staff would hurt, past Normal, among others.</summary>
    /// <param name="monsters">The others about.</param>
    /// <param name="attack">Whether the attack would be the staff.</param>
    /// <param name="acts">The act's generated map.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Whether their melee is a fallback (the built-in profiles when none is given).</param>
    public CasterMeleeGiveUp(MonsterQueries monsters, IAttackStrategy attack, IActMap acts, ILogger? logger = null,
        ICharacterProfileProvider? profiles = null)
    {
        _profiles = profiles ?? CharacterProfileProvider.Default;
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(acts);
        (_monsters, _attack, _acts) = (monsters, attack, acts);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>The weapon the character wears; null: not asked, no weapon shoots.</summary>
    public Items.WeaponSkills? Weapons { get; init; }

    /// <summary>How often a swing of theirs hits it, 0 to 1 (<see cref="SkillOnTarget.ChanceToHit"/>); null: not asked, a swing is as good as another.</summary>
    public Func<MainPlayer, Monster, double>? ChanceToHit { get; init; }

    /// <summary>How many casts of what hurts it their mana pays for (<see cref="SkillMana.CastsLeft"/>); null: not asked, a potion at work is not waited for.</summary>
    public Func<MainPlayer, Monster, int?>? CastsLeft { get; init; }

    /// <summary>What the wait for a mana potion goes by; null: none is waited for.</summary>
    public World.IGameClock? Clock { get; init; }

    // How often it is looked whether the potion has brought a cast: less than a frame of the game.
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(15);

    // A swing that hits less often than this is a blow taken for nothing given, one alone or not.
    private const double WorthASwing = 0.2;

    /// <inheritdoc/>
    public int Order => 1600;

    /// <inheritdoc/>
    // (Ismail Vilehand's blows burned the mana as fast as the potions brought it, and every fight with them was over within the tick: 28 tries of the quest in half a minute, and with
    // them at 13 % the next one was a gold hunt; run4582 09:47:29-09:48:27, 31 December 2026.)
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var result = Try(context);
        if (result != TacticResult.End(FightEngine.NotFromHere) || Clock is null || !context.Player.HasState(StateId.ManaPotion) || CastsLeft?.Invoke(context.Player, context.Target) is not 0)
            return result;
        // (No cast for four seconds ends the fight as it always does.)
        await Clock.DelayAsync(Look, "CasterMeleeGiveUp.Mana", cancellationToken).ConfigureAwait(false);
        return TacticResult.Handled;
    }

    private TacticResult Try(FightContext context)
    {
        var session = context.Session;
        var (player, monster) = (context.Player, context.Target);
        var (id, name) = (session.Id, session.Name);
        var style = _profiles.For(player).Style;
        if (!style.MeleeIsFallback)
            return TacticResult.Pass;
        // Past Normal, no skill that hurts it and others about: not with the staff among them (a pack of fire immune
        // Burning Dead Mages, one fought with the staff for 11 s while the rest shot lightning: 65% to dead in one
        // read, Radament's sewers in Nightmare). Left alone, the fight goes on with the others.
        // (A bow or a crossbow in hand is shot at it from afar.)
        if (!style.SwingsWithoutSkills(_acts.KnownAct?.Difficulty) && !CastReach.ShootsWeapon(player, style, Weapons) && _attack.Melees(player, monster)
            && (_monsters.Enemies(player.Position, 15).Count(m => m.Id != monster.Id) is var others && others >= 2 || ChanceToHit?.Invoke(player, monster) < WorthASwing))
        {
            // (A staff of 6 % to hit at one of the Countess's guards, with the others coming up: 100 % to 60 % of their life in 2 s, and out of the
            // game; run4192 23:07:19-23:07:23, 26 December 2026.)
            // (Hammers that a wall ends before they come round to it, or no mana for a skill that would: not the same as one nothing hurts;
            // a Gargantuan Beast at 60 % by two hammers, run4122 23:17:42, 25 December 2026.)
            var elsewhere = _attack.CanHurt(player, monster);
            var why = elsewhere ? "none of their skills reaches it from here now" : "no skill of theirs hurts it";
            CombatLog.Line(_logger, $"{name} {id.Value}: {why} (mana {player.GetStat(StatId.Mana)}), and {others} others about{(ChanceToHit is { } hits ? $", {hits(player, monster):P0} to hit it" : "")}: not with the staff, left alone.");
            return TacticResult.End(elsewhere ? FightEngine.NotFromHere : "gave up");
        }

        return TacticResult.Pass;
    }
}
