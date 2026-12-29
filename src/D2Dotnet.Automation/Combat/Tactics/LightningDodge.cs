using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration: the first rule of Bot.Fight's loop (Bot.Fight.cs), moved verbatim with its comment;
// the dodge itself is the HazardService's (stage 34).

/// <summary>Lightning coming at them: out of its way first, up to 40 times a fight.</summary>
public sealed class LightningDodge : IFightTactic
{
    private readonly HazardService _hazards;

    /// <summary>Dodges the lightning <paramref name="hazards"/> sees.</summary>
    public LightningDodge(HazardService hazards)
    {
        ArgumentNullException.ThrowIfNull(hazards);
        _hazards = hazards;
    }

    /// <summary>Their build, whose style says whether they fight at arm's length (null: they dodge always).</summary>
    public ICharacterProfileProvider? Profiles { get; init; }

    // From so near, in subtiles, one who fights at arm's length goes in to a boss rather than out of its lightning.
    private const double InRatherThanOut = 12;

    // Whose lightning is a beam along the line to them, not the sparks a lightning enchanted one throws when hit: between those a shot is cast first.
    // (Four dodges and one spell in 5 s before Geleb Flamefinger: run4223 05:55:07-05:55:12, 27 December 2026.)
    private static bool Beams(Monster monster) => monster.Type is MonsterType.Unique or MonsterType.SuperUnique && !MonsterQueries.ShocksWhenHit(monster);

    /// <inheritdoc/>
    public int Order => 100;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var monster = context.Target;
        // One who fights at arm's length is safest beside the boss: its lightning is for those further off, and the way out of it leads to where
        // it is thrown and back in through it. (Diablo: some 40 life a second in 15 s beside them, 100 to 220 a second dodging to 12 off and
        // walking in again, five rounds and hardly a hammer thrown, run3966 00:24-00:25 and run3967 00:34-00:35, 24 December 2026. The beam
        // does not touch one at melee range since the expansion: diablo2.diablowiki.net/Diablo.)
        // (So is one whose spell reaches a few steps only: CastReach.GoesInside.)
        if (monster.Type is MonsterType.Unique or MonsterType.SuperUnique && (Profiles?.For(context.Player).Style.FightsFromAfar == false || CastReach.GoesInside(context.Reach, monster))
            && context.Player.Position.DistanceTo(monster.Position) <= InRatherThanOut)
        {
            return TacticResult.Pass;
        }

        // Nor the few bolts one throws when hit, for one who casts from close by and resists lightning: every cast lets some loose, and the way out
        // of them leads to where the cast does not reach. (Fifteen dodges in 54 s of the Ancients, ten casts between them; run4090
        // 12:53:20-12:54:14, 25 December 2026.)
        // (A quarter resisted is enough for sparks: at 48 % six ways out of them in 36 s among Infector of Souls and eleven Venom Lords, some 20 casts in that time, and the last
        // of them 12 steps off the portal, where the character died; run4390 00:10:40-00:11:10, 29 December 2026.)
        if (CastReach.FromCloseBy(context.Reach) && MonsterQueries.ShocksWhenHit(monster) && _hazards.StandsSparks(context.Player))
            return TacticResult.Pass;

        // Nor what is resisted, for one who can only fight from nearby, with monsters there (HazardService.FightsHere).
        if (_hazards.ResistsLightning(context.Player) && _hazards.FightsHere(context.Player))
            return TacticResult.Pass;

        // Standing in fire (a fire wall, burning ground): out of it before anything else, a few times a fight.
        // Lightning coming at them: out of its way first (it hits very hard: Diablo's beam, Storm Casters).
        if (session.LightningDodges < 40 && (await _hazards.DodgeLightningAsync(context.Player, Beams(monster) ? monster : null, cancellationToken: cancellationToken).ConfigureAwait(false)))
        {
            session.LightningDodges++;
            return TacticResult.Handled;
        }

        return TacticResult.Pass;
    }
}
