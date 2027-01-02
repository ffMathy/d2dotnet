using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Combat;

// The aura held in a fight, asked by the attack and by the upkeep alike: that of the profile, but the one that takes the dead while one that raises them stands by whom no skill of theirs hurts.
// ("The redeemed monster cannot be resurrected or used by monsters like Fallen Shamans, Greater Mummies": diablo-archive.fandom.com/wiki/Redemption_(Diablo_II), read 2 January 2027. Ninety-one
// cold mages killed in twelve minutes of Baal's second wave, each up again some 14 s after it fell, and not one of the six mummies hurt; run4679 13:44-13:56, 2 January 2027.)
internal static class FightAura
{
    // So many bodies within its reach begin it, and it is held until none is left; a raiser counts from as far as it raises them from about the character.
    internal const int Bodies = 2, RaiserWithin = 35;

    internal static SkillId? For(CharacterProfile profile, MainPlayer player, MonsterQueries? monsters, GameReader? reader)
    {
        if (profile.RestAura is { } takes && monsters is not null && reader is not null && !player.Area.IsTown()
            && player.Skills.TryGetValue(takes, out var points) && points.Learned > 0
            && monsters.Enemies(player.Position, RaiserWithin).Any(m => monsters.RaisesTheDead(m) && monsters.IsImmune(player, m))
            && About(reader, player.Position) >= (player.RightSkill == takes ? 1 : Bodies))
            return takes;
        return profile.AuraFor(player);
    }

    // The bodies within the reach of the aura that takes them.
    internal static int About(GameReader reader, Point at) =>
        reader.ReadCorpses().Count(c => c.Mode == CorpseExplosionFollowUp.DeadMode && !c.IsPet && !c.IsMercenary && c.Position.DistanceTo(at) <= ProfileBuffs.RestReach);
}
