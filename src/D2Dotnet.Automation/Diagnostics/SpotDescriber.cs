using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Diagnostics;

// Stage 69 (step 3) of the architecture's migration: the SampleBot's Bot.Describe (Bot.Walk.cs) moved here verbatim, its
// comments with it, reading the game's reader and the act's map (ActMapCache) as the bot did. What it returns is what
// the overlay's panel shows of a walk ("walking to Akara"): kept word for word (.claude/rules, the panel speaks to people).

/// <summary>
/// Names a spot as a player would: what is there (an NPC, an object, an item on the ground, a monster), else what the
/// map has near it (a way to another level, an NPC's or object's place), else the level the character is going through.
/// </summary>
public sealed class SpotDescriber : ISpotDescriber
{
    private readonly GameReader _reader;
    private readonly IActMap _act;

    /// <summary>Names spots from what <paramref name="reader"/> reads and the act's map of <paramref name="act"/>.</summary>
    /// <param name="reader">The monsters, objects, items on the ground and the player.</param>
    /// <param name="act">The act's generated map: its levels' exits and presets.</param>
    public SpotDescriber(GameReader reader, IActMap act)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(act);
        (_reader, _act) = (reader, act);
    }

    /// <summary>What is at a spot, by name: an NPC, an object, an item on the ground, a monster; else the spot itself.</summary>
    /// <param name="at">The spot, in subtiles.</param>
    public string Describe(Point at)
    {
        var reader = _reader;
        var names = reader.Database.Localization;
        try
        {
            // (Their mercenary follows them, so they stand by where the character goes: they name the spot only when nothing else there does.
            // The walk up to Lam Esen's tome read "walking to their mercenary", 17 December 2026. Nor their summons: "walking to DruFenris" for a potion beside a wolf.)
            var monsters = reader.ReadMonsters().Where(m => m.Position.DistanceTo(at) <= 4).ToList();
            if (monsters.Where(m => !m.IsMercenary && !m.IsPet).MinBy(m => m.Position.DistanceTo(at)) is { } who)
                return who.IsFriendlyNpc ? who.Class.ToString() : $"{(who.Type == MonsterType.Normal ? "" : who.Type + " ")}{who.Class}";
            if (reader.ReadObjects().Where(o => o.Position.DistanceTo(at) <= 4).MinBy(o => o.Position.DistanceTo(at)) is { } thing)
                return Shown(names, thing.Class) is { } called ? $"the {called}" : "something in the way";
            if (reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Ground && i.Position.DistanceTo(at) <= 3)
                    .MinBy(i => i.Position.DistanceTo(at)) is { } item)
                return item.Class == ItemId.Gold ? "gold on the ground" : $"a {item.Quality} {item.Class} on the ground";
            if (monsters.Any(m => m.IsMercenary))
                return "their mercenary";
            // The map: a way to another level, an NPC's or object's place, near the spot or else the nearest named one.
            var me = reader.ReadMainPlayer();
            if (me is not null && _act.Act.Levels.FirstOrDefault(l => l.Id == me.Area) is { } level)
            {
                var named = level.Exits.Select(e => (Name: $"the way to {names.NameOf(e.Destination)}", e.Position))
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Npc && Enum.IsDefined((MonsterId)p.ClassId))
                        .Select(p => (Name: ((MonsterId)p.ClassId).ToString(), p.Position)))
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Object && Shown(names, (ObjectId)p.ClassId) is not null)
                        .Select(p => (Name: $"the {Shown(names, (ObjectId)p.ClassId)}", p.Position)))
                    .MinBy(n => n.Position.DistanceTo(at));
                if (named.Name is { } name)
                    return named.Position.DistanceTo(at) <= 8 ? name
                        : named.Position.DistanceTo(at) <= 30 ? $"a spot near {name}"
                        : $"on through {names.NameOf(me.Area)}";
            }

            if (me is not null)
                return $"on through {names.NameOf(me.Area)}";
        }
        catch (Exception e) when (e is not AutomationInterruptedException)
        {
        }

        return "a spot ahead";
    }

    // What the game calls an object on the screen; null for one it never names (a torch on a wall is a "Dummy" in its tables), which
    // tells a person watching nothing. (The panel read "walking to the TombsWallTorchRight" in Radament's Lair, 24 December 2026.)
    private static string? Shown(D2Dotnet.Data.Localization names, ObjectId id) =>
        names[id] is { Length: > 0 } name && !name.Equals("dummy", StringComparison.OrdinalIgnoreCase) && !name.Equals("not used", StringComparison.OrdinalIgnoreCase)
            ? names.NameOf(id) : null;
}
