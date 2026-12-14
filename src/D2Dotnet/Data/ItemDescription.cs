namespace D2Dotnet.Data;

/// <summary>The colour the game writes an item's name in.</summary>
public enum ItemTone
{
    /// <summary>White: a plain item.</summary>
    Plain,

    /// <summary>Grey: a plain item with sockets, or an ethereal one.</summary>
    Socketed,

    /// <summary>Blue: magic.</summary>
    Magic,

    /// <summary>Yellow: rare.</summary>
    Rare,

    /// <summary>Green: of a set.</summary>
    Set,

    /// <summary>Gold: a unique, a runeword or a quest item.</summary>
    Unique,

    /// <summary>Orange: crafted, or a rune.</summary>
    Crafted,
}

/// <summary>Who an item is described for: what its requirements are held against and what its per-level stats are worked out with.</summary>
/// <param name="Level">The level; null when not known (a per-level stat is then told for one level).</param>
/// <param name="Strength">The strength with gear; null when not known (then taken as enough).</param>
/// <param name="Dexterity">The dexterity with gear; null when not known (then taken as enough).</param>
/// <param name="Class">The class; null for a mercenary.</param>
public sealed record ItemReader(int? Level = null, int? Strength = null, int? Dexterity = null, Game.CharacterClass? Class = null)
{
    /// <summary>How many pieces of a set (setitems.txt's <c>set</c>) are worn, for the bonuses they bring; null: none.</summary>
    public Func<string, int>? WornOfSet { get; init; }

    /// <summary>Whether a piece of a set is worn, for the list of them; null: none is.</summary>
    public Func<SetItemInfo, bool>? WearsPiece { get; init; }
}

/// <summary>A plain fact of an item ("Defense: 148").</summary>
/// <param name="Text">It, in the game's words.</param>
/// <param name="Raised">True when the item's magic raised it above its base (blue on the game's tooltip).</param>
/// <param name="Bad">True for what is wrong with the item (broken, not identified).</param>
public sealed record ItemFact(string Text, bool Raised = false, bool Bad = false);

/// <summary>Something an item asks of who uses it ("Required Strength: 156").</summary>
/// <param name="Text">It, in the game's words.</param>
/// <param name="Met">False when the reader lacks it (red on the game's tooltip).</param>
public sealed record ItemRequirement(string Text, bool Met);

/// <summary>What an item of a set gives once more of the set is worn ("+20 to Life (2 Items)").</summary>
/// <param name="Text">It, in the game's words.</param>
/// <param name="Active">True when as many are worn.</param>
public sealed record ItemSetBonus(string Text, bool Active);

/// <summary>A piece of a set, as the tooltip of any piece of it lists them.</summary>
/// <param name="Name">Its name ("Sigon's Guard").</param>
/// <param name="Worn">True when it is worn (green on the game's tooltip, red when not).</param>
public sealed record ItemSetPiece(string Name, bool Worn);

/// <summary>A filled socket.</summary>
/// <param name="Item">What sits in it.</param>
/// <param name="Name">Its name ("Tal Rune").</param>
public sealed record ItemSocket(ItemId Item, string Name);

/// <summary>An item told whole, as the game's tooltip has it and in the game's words: <see cref="ItemDescriber.Describe"/>.</summary>
public sealed record ItemDescription
{
    /// <summary>Its name ("Spirit", "Storm Loop", "Grand Charm").</summary>
    public required string Name { get; init; }

    /// <summary>Its base item ("Monarch"); equal to <see cref="Name"/> when it has no other name.</summary>
    public required string Base { get; init; }

    /// <summary>The colour of its name.</summary>
    public ItemTone Tone { get; init; }

    /// <summary>The set it is of ("Sigon's Complete Steel"); empty when none.</summary>
    public string Set { get; init; } = "";

    /// <summary>False when what it gives is not known yet.</summary>
    public bool IsIdentified { get; init; } = true;

    /// <summary>What is done with a charm or a thing for sockets ("Keep in Inventory to Gain Bonus"); empty for anything else.</summary>
    public string Hint { get; init; } = "";

    /// <summary>The kind of weapon ("Staff Class"); empty for anything else.</summary>
    public string WeaponClass { get; init; } = "";

    /// <summary>"Ethereal (Cannot be Repaired), Socketed (4)", what of it holds; empty when neither does.</summary>
    public string State { get; init; } = "";

    /// <summary>True for an ethereal one.</summary>
    public bool IsEthereal { get; init; }

    /// <summary>The set's pieces, in the set's order; empty when it is of none.</summary>
    public IReadOnlyList<ItemSetPiece> SetPieces { get; init; } = [];

    /// <summary>Defense, damage, block, durability, quantity.</summary>
    public IReadOnlyList<ItemFact> Facts { get; init; } = [];

    /// <summary>Class, dexterity, strength, level: in the game's order.</summary>
    public IReadOnlyList<ItemRequirement> Requirements { get; init; } = [];

    /// <summary>What it gives, a line each, in the game's order.</summary>
    public IReadOnlyList<string> Modifiers { get; init; } = [];

    /// <summary>What it gives with more of its set worn.</summary>
    public IReadOnlyList<ItemSetBonus> SetBonuses { get; init; } = [];

    /// <summary>How many sockets it has.</summary>
    public int Sockets { get; init; }

    /// <summary>What sits in its sockets, in order, as far as it is known.</summary>
    public IReadOnlyList<ItemSocket> Socketed { get; init; } = [];

    /// <summary>True when there is nothing to tell but its name and number: a potion, a scroll, a key.</summary>
    public bool IsPlain => IsIdentified && Modifiers.Count + Requirements.Count + Sockets + SetBonuses.Count == 0 && !Facts.Any(f => f.Bad);
}
