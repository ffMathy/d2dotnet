using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the fight of one monster (Combat.FightEngine, its FightSession
// and FightContext) and its first tactics (LightningDodge, FireStep, ImmuneTarget, CurseEvasion, SummonerPriority,
// BossKite, DiabloBeamDodge, AvoidRetaliation) moved at stage 35, before what they still ask of the SampleBot: the mana
// rule of the casts (Bot.CanCast, the profile's at stage 44), the teleport and the walk to a spot (Bot.TeleportTo and
// MoveTo, the movement's TeleportMobility and WalkMobility, which the composition root will hand over), the trail's
// pictures (Bot.Proof, Screenshot), the survival check with its repairs and mercenary (Bot.DrinkIfNeeded), the
// mercenary's kind (TownChores.CheckMercenaryKind, the Town stages) and the skill the class's combat chose last
// (ClassCombat.Selected; since stage 36 the bot's IAttackStrategy, SkillTableAttack.Selected). The SampleBot's Bot implements it; it goes when the last of these
// moves.

/// <summary>What the fight of one monster and its tactics still borrow from the SampleBot's bot.</summary>
public interface ILegacyFight
{
    /// <summary>
    /// True when she has <paramref name="skill"/> and the mana for it (Teleport also keeping the mana for the fight's
    /// casts, unless <paramref name="fleeing"/>).
    /// </summary>
    bool CanCast(MainPlayer player, SkillId skill, bool fleeing);

    /// <summary>Teleports to <paramref name="point"/>; true once she has moved.</summary>
    /// <param name="point">Where to.</param>
    /// <param name="quick">Without waiting for the landing to settle.</param>
    /// <param name="fleeing">Out of a danger: the mana kept for the fight's casts is spent on it too.</param>
    bool TeleportTo(Point point, bool quick, bool fleeing);

    /// <summary>Walks to <paramref name="point"/>; true when she got there, or nearer.</summary>
    bool MoveTo(Point point);

    /// <summary>A picture in the trail, named after the moment (logged unless <paramref name="log"/> is false).</summary>
    void Proof(string moment, bool log);

    /// <summary>A screenshot, named after the reason.</summary>
    void Screenshot(string reason);

    /// <summary>The survival check (with the repairs and the mercenary before it), at each tick of a fight.</summary>
    void DrinkIfNeeded(MainPlayer player);

    /// <summary>Checks the mercenary is of the kind she keeps (TownChores.CheckMercenaryKind).</summary>
    void CheckMercenaryKind();

    /// <summary>The skill the class's combat last chose, or null (for the fight's closing line).</summary>
    SkillId? SelectedAttack { get; }
}
