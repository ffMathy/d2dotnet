using System.Collections.Immutable;

namespace D2Dotnet.Automation.Items.Packing;

/// <summary>
/// The sizes of what the character finds, as often as the character finds them, and the same runs of finds drawn from them each time: what a
/// layout is tried with.
/// </summary>
internal sealed class FindSizes
{
    // The finds of one run, more than any grid holds; and how many runs a layout is tried with.
    private const int Length = 64, Runs = 24;

    /// <summary>The sizes with how often each was found.</summary>
    public FindSizes(IReadOnlyList<(int Width, int Height, int Count)> sizes)
    {
        ArgumentOutOfRangeException.ThrowIfZero(sizes.Count);
        Sizes = [.. sizes.OrderBy(s => s.Width).ThenBy(s => s.Height)];
        // (Not System.Random: its numbers may change with the runtime, and a layout must be the same one each time.)
        var state = 0x9E3779B97F4A7C15UL;
        Sequences = [.. Enumerable.Range(0, Runs).Select(_ => Draw(ref state, Length))];
    }

    /// <summary>The sizes and their counts.</summary>
    public ImmutableArray<(int Width, int Height, int Count)> Sizes { get; }

    /// <summary>Runs of finds.</summary>
    public ImmutableArray<ImmutableArray<(int Width, int Height)>> Sequences { get; }

    /// <summary>A run of finds drawn with a seed.</summary>
    public ImmutableArray<(int Width, int Height)> Draw(ulong seed, int length) => Draw(ref seed, length);

    private ImmutableArray<(int Width, int Height)> Draw(ref ulong state, int length)
    {
        var total = (ulong)Sizes.Sum(s => s.Count);
        var run = ImmutableArray.CreateBuilder<(int, int)>(length);
        for (var i = 0; i < length; i++)
        {
            state += 0x9E3779B97F4A7C15UL;
            var mixed = (state ^ (state >> 30)) * 0xBF58476D1CE4E5B9UL;
            mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EBUL;
            var at = (long)((mixed ^ (mixed >> 31)) % total);
            foreach (var (width, height, count) in Sizes)
            {
                if ((at -= count) >= 0)
                    continue;
                run.Add((width, height));
                break;
            }
        }

        return run.MoveToImmutable();
    }
}
