namespace D2Dotnet.Automation.Goals;

/// <summary>An activity that knows of something it will need from town: it says so before the town visit that comes before it.</summary>
public interface INeedsFromTown
{
    /// <summary>Notes what the visit is to bring (the mercenary, for a boss only they can hurt).</summary>
    void BeforeTown();
}
