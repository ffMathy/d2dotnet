using D2Dotnet.Data;

namespace D2Dotnet.Overlay;

/// <summary>
/// What the character has on them and the mercenary wears, as the game lays it out: each item a picture at its own place, with all there
/// is to tell of it for when the user's pointer is on it.
/// </summary>
public sealed record ItemsPanelModel
{
    /// <summary>What the character wears, each at its place of the body (<see cref="ItemIcon.X"/>: the game's number for it).</summary>
    public IReadOnlyList<ItemIcon> Worn { get; init; } = [];

    /// <summary>What the character carries, each at its cell of the inventory's grid.</summary>
    public IReadOnlyList<ItemIcon> Carried { get; init; } = [];

    /// <summary>What is in their belt, each at its column and its row from the bottom.</summary>
    public IReadOnlyList<ItemIcon> Belt { get; init; } = [];

    /// <summary>The rows their belt has.</summary>
    public int BeltRows { get; init; } = 1;

    /// <summary>What the mercenary wears, each at its place of the body.</summary>
    public IReadOnlyList<ItemIcon> Mercenary { get; init; } = [];

    /// <summary>True when the character has a mercenary.</summary>
    public bool HasMercenary { get; init; }

    /// <summary>What the character holds on the cursor, or null.</summary>
    public ItemIcon? InHand { get; init; }

    /// <summary>What the stash's tabs hold, each kind once (as far as the game has read them).</summary>
    public IReadOnlyList<Supply> Stash { get; init; } = [];

    /// <inheritdoc/>
    public bool Equals(ItemsPanelModel? other) =>
        other is not null && BeltRows == other.BeltRows && HasMercenary == other.HasMercenary && Equals(InHand, other.InHand) && Worn.SequenceEqual(other.Worn)
        && Carried.SequenceEqual(other.Carried) && Belt.SequenceEqual(other.Belt) && Mercenary.SequenceEqual(other.Mercenary) && Stash.SequenceEqual(other.Stash);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Worn.Count, Carried.Count, Belt.Count, Mercenary.Count, Stash.Count);
}

/// <summary>An item as its picture in the game's inventory.</summary>
/// <param name="About">All there is to tell of it, in the game's words.</param>
/// <param name="Picture">Its picture from the game's files, or null without.</param>
/// <param name="X">Where it is: its column, or the game's number for its place of the body.</param>
/// <param name="Y">Its row (0 for one worn).</param>
/// <param name="Width">The cells it is wide.</param>
/// <param name="Height">The cells it is high.</param>
/// <param name="Count">How many it stands for: a tome's scrolls, the keys on a ring.</param>
/// <param name="Note">A word on it, as why it is kept ("Kept for Spirit"); empty for none (see <see cref="IItemNotes"/>).</param>
public sealed record ItemIcon(ItemDescription About, ItemPicture? Picture, int X, int Y = 0, int Width = 1, int Height = 1, int Count = 1, string Note = "")
{
    /// <summary>What sits in its sockets, as pictures, in <see cref="ItemDescription.Socketed"/>'s order; null for one without.</summary>
    public IReadOnlyList<ItemPicture?> Socketed { get; init; } = [];

    /// <summary>Where it is, for a person to read ("in their bag, to be identified in town", "worn by the mercenary").</summary>
    public string Where { get; init; } = "";

    /// <summary>What is in it (the Horadric Cube's contents), each kind once.</summary>
    public IReadOnlyList<Supply> Holds { get; init; } = [];

    /// <summary>True when who has it cannot use it: a requirement is not met, or it is broken.</summary>
    public bool IsLacking => About.Requirements.Any(r => !r.Met) || About.IsIdentified && About.Facts.Any(f => f.Bad);

    /// <inheritdoc/>
    public bool Equals(ItemIcon? other) =>
        other is not null && ReferenceEquals(About, other.About) && ReferenceEquals(Picture, other.Picture) && (X, Y, Width, Height, Count) == (other.X, other.Y, other.Width, other.Height, other.Count)
        && Note == other.Note && Where == other.Where && Holds.SequenceEqual(other.Holds);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(About.Name, X, Y, Count, Note);
}

/// <summary>A kind of thing in the stash or the cube: "3 Perfect Topaz".</summary>
/// <param name="Name">Its name.</param>
/// <param name="Count">How many.</param>
/// <param name="Tone">The colour of its name.</param>
public sealed record Supply(string Name, int Count, ItemTone Tone = ItemTone.Plain);
