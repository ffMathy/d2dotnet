using D2Dotnet;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Game;

// Stage 36 of docs/architecture.md: ICombat is the library's Combat.IAttackStrategy, ClassCombat its SkillTableAttack (the
// Sorceress table unchanged) with the Meteor's rules its SorceressMeteorTactics (also the walk's IPackOpener), moved
// verbatim and built in Bot.Combat.cs. These statics forward to it (deleted at stage 69).

/// <summary>The class's attack skills and the skills bound to keys (the library's SkillTableAttack).</summary>
internal static class ClassCombat
{
    /// <summary>The attack skills of the class, strongest first (none for a class without a table yet).</summary>
    public static IReadOnlyList<SkillId> AttackSkillsOf(CharacterClass characterClass) => SkillTableAttack.AttackSkillsOf(characterClass);

    // (Stage 20: the library's SkillCaster.KeyFor; a forwarder until stage 69.)
    internal static int? KeyFor(Bot bot, SkillId skill) => bot.Caster.KeyFor(skill);

    /// <summary>The one list of skills the bot binds to hotkeys (SkillTableAttack.SkillsToBind).</summary>
    public static IReadOnlyList<SkillId> SkillsToBind(CharacterClass characterClass) => SkillTableAttack.SkillsToBind(characterClass);

    /// <summary>
    /// The one list the bot binds (stage 41 of docs/architecture.md): her class's attack skills, the skills her ways of
    /// moving cast (the movement's, Teleport) and the Tome of Town Portal.
    /// </summary>
    /// <remarks>Stage 43: what her profile casts (the attack skills, then her buffs and summons), as the profile is the bot's.</remarks>
    public static IReadOnlyList<SkillId> SkillsToBind(Bot bot) =>
        SkillTableAttack.SkillsToBind(bot.Profile, bot.Movement.RequiredSkills);
}
