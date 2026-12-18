using System.Text.Json;
using D2Dotnet.Files;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved from the SampleBot's StashPanel.Slots, LoadSlots and SlotCentre (StashPanel.cs:19-63) at stage 21 of
// .claude/rules/design.md: the mutable static the bot set at start (Program.cs:79) is now an immutable layout read once
// from the install and given to the stash panel (section 8.1: a StashLayout singleton built from the game's files).

/// <summary>
/// The slots of the stash's gems, materials and runes tabs (Reign of the Warlock), from the stash's HD layout file.
/// </summary>
public sealed class StashLayout
{
    /// <summary>The stash's HD layout file (not the controller one).</summary>
    public const string File = "data/global/ui/layouts/bankexpansionlayouthd.json";

    private StashLayout(IReadOnlyDictionary<string, (int X, int Y, int Width, int Height)> slots) => Slots = slots;

    /// <summary>A layout with no slots (the file was not there): nothing is stacked.</summary>
    public static StashLayout Empty { get; } = new(new Dictionary<string, (int X, int Y, int Width, int Height)>());

    /// <summary>
    /// The slots of the gems, materials and runes tabs (Reign of the Warlock): each item code's slot, a rectangle in
    /// the left panel's reference pixels (bankexpansionlayouthd.json's AdvancedStashSlotWidget). A gem or rune put
    /// anywhere on its tab goes to its slot, where the kind stacks; one is taken back by a click on the slot.
    /// </summary>
    public IReadOnlyDictionary<string, (int X, int Y, int Width, int Height)> Slots { get; }

    /// <summary>The stash layout of the install's files (<see cref="File"/>); <see cref="Empty"/> when it is not there.</summary>
    public static StashLayout From(IGameFileProvider files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return Parse(files.ReadFile(File));
    }

    /// <summary>Reads the slots from the stash's layout file (the HD one, not the controller one).</summary>
    /// <param name="layout">The file's bytes; null when it is not there, which gives <see cref="Empty"/>.</param>
    public static StashLayout Parse(byte[]? layout)
    {
        if (layout is null)
            return Empty;
        var slots = new Dictionary<string, (int X, int Y, int Width, int Height)>();
        using var document = JsonDocument.Parse(layout, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });
        void Walk(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (element.TryGetProperty("type", out var type) && type.GetString() == "AdvancedStashSlotWidget"
                    && element.TryGetProperty("fields", out var fields) && fields.TryGetProperty("itemCode", out var code)
                    && fields.TryGetProperty("rect", out var rect))
                    slots.TryAdd(code.GetString()!, (rect.GetProperty("x").GetInt32(), rect.GetProperty("y").GetInt32(),
                        rect.GetProperty("width").GetInt32(), rect.GetProperty("height").GetInt32()));
                foreach (var property in element.EnumerateObject())
                    Walk(property.Value);
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in element.EnumerateArray())
                    Walk(child);
            }
        }

        Walk(document.RootElement);
        return new StashLayout(slots);
    }

    /// <summary>The centre of the item's slot in the gems, materials or runes tab, if it has one.</summary>
    public (int X, int Y)? SlotCentre(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Info?.Code is { } code && Slots.TryGetValue(code.Trim(), out var r) ? (r.X + r.Width / 2, r.Y + r.Height / 2) : null;
    }
}
