namespace D2Dotnet.Automation.Items;

// Stage 39 of the architecture's migration: the SampleBot's Slot enum (ItemRules.cs), moved verbatim; the SampleBot named it
// Slot through a global using alias until stage 69.

/// <summary>Where an item is worn.</summary>
public enum GearSlot
{
    /// <summary>Not worn: potions, scrolls, gems, charms...</summary>
    None,

    /// <summary>A helm or circlet.</summary>
    Head,

    /// <summary>An amulet.</summary>
    Neck,

    /// <summary>Body armour.</summary>
    Torso,

    /// <summary>A weapon.</summary>
    Weapon,

    /// <summary>A shield (or the off hand).</summary>
    Shield,

    /// <summary>A ring (two are worn).</summary>
    Ring,

    /// <summary>A belt.</summary>
    Belt,

    /// <summary>Boots.</summary>
    Feet,

    /// <summary>Gloves.</summary>
    Gloves,
}
