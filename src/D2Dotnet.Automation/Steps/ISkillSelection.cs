namespace D2Dotnet.Automation.Steps;

// Stage 69 of the architecture's migration (step 5): the SampleBot's SkillBinder.MakeLeftAttack (section 5.2's SetLeftSkill)
// behind one role. The Windows implementation is D2Dotnet.Automation.Windows.SkillSelection: the skill selection opened
// with a click on its button, its icons found in pictures of the window (what changed when it opened), each clicked in
// turn until the left skill reads Attack.

/// <summary>The game's skill selections, opened from the skill buttons on the HUD.</summary>
/// <remarks>
/// The default is D2Dotnet.Automation.Windows' <c>SkillSelection</c>, registered with the attached game.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="ISkillSelection"/></example>
public interface ISkillSelection
{
    /// <summary>
    /// Makes the plain attack the left skill when it is not (a click on their corpse with Throw on the left throws instead of
    /// picking it up). True when the left skill is Attack.
    /// </summary>
    bool MakeLeftAttack();
}
