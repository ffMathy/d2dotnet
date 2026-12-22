using D2Dotnet.Data;

namespace D2Dotnet.Overlay;

/// <summary>Something the character is after, as the wish card shows it: what, what of it the character has, and what is still missing.</summary>
/// <param name="What">What the character is after ("Spirit", "the locked chests").</param>
/// <param name="ForMercenary">True when it is the mercenary's.</param>
/// <param name="Tone">The colour of its name: what it will be once the character has it.</param>
public sealed record WishGoal(string What, bool ForMercenary, ItemTone Tone = ItemTone.Plain)
{
    /// <summary>What the character has for it.</summary>
    public IReadOnlyList<WishPart> Has { get; init; } = [];

    /// <summary>What is still missing.</summary>
    public IReadOnlyList<WishPart> Missing { get; init; } = [];

    /// <inheritdoc/>
    public bool Equals(WishGoal? other) =>
        other is not null && What == other.What && ForMercenary == other.ForMercenary && Tone == other.Tone && Has.SequenceEqual(other.Has) && Missing.SequenceEqual(other.Missing);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(What, ForMercenary, Has.Count, Missing.Count);
}

/// <summary>A thing a goal takes: "Tal Rune", "a Crystal Sword with 4 sockets".</summary>
/// <param name="Name">What it is.</param>
/// <param name="Count">How many.</param>
/// <param name="Picture">Its picture from the game's files, or null without.</param>
public sealed record WishPart(string Name, int Count = 1, ItemPicture? Picture = null);
