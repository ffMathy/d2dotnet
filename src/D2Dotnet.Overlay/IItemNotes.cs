using D2Dotnet.Game;

namespace D2Dotnet.Overlay;

/// <summary>
/// A word on an item for whoever watches, shown under what the game tells of it: why it is kept ("kept for Spirit"). Register one to have it
/// shown; without any none is shown.
/// </summary>
public interface IItemNotes
{
    /// <summary>The word on <paramref name="item"/>, or null for none. Asked every two seconds for every item the character has: answer at once.</summary>
    string? NoteOf(Item item);
}
