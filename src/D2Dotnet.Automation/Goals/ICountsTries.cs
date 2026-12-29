using D2Dotnet.Automation.Activities;

namespace D2Dotnet.Automation.Goals;

/// <summary>A level policy that knows how often the tries of an activity ended in flight or death.</summary>
internal interface ICountsTries
{
    /// <summary>The tries of <paramref name="activity"/> that drove the character out, as it stands now.</summary>
    int DrivenOut(IActivity activity);
}
