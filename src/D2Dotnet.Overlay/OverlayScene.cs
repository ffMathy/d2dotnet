namespace D2Dotnet.Overlay;

// Stage 68 of the architecture's migration: what the SampleBot's Overlay kept in statics (Quest, the seven Funcs, the status's
// pipe strings, the recent events) and read on its own thread, as one frame's scene the contributors fill and the
// renderer draws. Every point is in the overlay's pixels (the game's client area's).

/// <summary>
/// What one frame of the overlay shows, filled by the <see cref="IOverlayContributor"/>s and drawn by the
/// <see cref="OverlayRenderer"/>. A part no contributor filled is not drawn.
/// </summary>
public sealed class OverlayScene
{
    /// <summary>When the frame is drawn (UTC): the events' ages are counted from it.</summary>
    public DateTime Now { get; init; }

    /// <summary>The quest (or errand) the character is on, as its title; empty before the first.</summary>
    public string Quest { get; set; } = "";

    /// <summary>What the character does now, as the activity reporter says it (the panel and the halo say it in a few words).</summary>
    public string Step { get; set; } = "";

    /// <summary>Why the character does it: the reason given for it, and the quest it serves.</summary>
    public string Why { get; set; } = "";

    /// <summary>
    /// The tasks the character is at, outermost first (the quest, a trip in it, a fight in that): the panel shows them as a tree above
    /// <see cref="Step"/>, at most <see cref="OverlayRenderer.MostLevels"/> levels deep.
    /// </summary>
    public IReadOnlyList<string> Tasks { get; set; } = [];

    /// <summary>The quest rewards the character has not collected yet ("Rewards waiting: Charsi's imbue"); empty: none.</summary>
    public string Rewards { get; set; } = "";

    /// <summary>Their life and mana, in percent: the bars of the panel and the arcs of the halo.</summary>
    public OverlayVitals? Vitals { get; set; }

    /// <summary>Their character (level, gold, stats, resistances, skills), or null when the character was not read.</summary>
    public CharacterPanelModel? Character { get; set; }

    /// <summary>What the character has on them (worn, carried, in the belt) and the mercenary wears, or null when it was not read.</summary>
    public ItemsPanelModel? Items { get; set; }

    /// <summary>What the character is after (the runewords, the gear), the one worth most first.</summary>
    public IReadOnlyList<WishGoal> Wishes { get; set; } = [];

    /// <summary>The game's panels open now: the cards keep clear of them.</summary>
    public Game.OpenMenus Menus { get; set; }

    /// <summary>How many portraits the game shows at the top left: their mercenary and each kind of their summons.</summary>
    public int Companions { get; set; }

    /// <summary>Where the character stands (for the halo round them).</summary>
    public (int X, int Y)? Me { get; set; }

    /// <summary>The monsters near them (a small red ring on each).</summary>
    public IReadOnlyList<(int X, int Y)> Enemies { get; set; } = [];

    /// <summary>The path the character walks now, from the step nearest them, the destination last.</summary>
    public IReadOnlyList<(int X, int Y)> Route { get; set; } = [];

    /// <summary>The teleport path the character follows now: where the character stands, then each landing.</summary>
    public IReadOnlyList<(int X, int Y)> Teleports { get; set; } = [];

    /// <summary>Where the character aims their attacks now, one of each kind (a line from them to each, its skill's icon at its end).</summary>
    public IReadOnlyList<OverlayTarget> Targets { get; set; } = [];

    /// <summary>The act the character is in and its quests in order, done or not (the strip along the top).</summary>
    public ActQuestStrip? ActQuests { get; set; }

    /// <summary>The last events worth a glance (kills, loot, potions, travel, trouble), newest last.</summary>
    public IReadOnlyList<OverlayEvent> Events { get; set; } = [];

    /// <summary>
    /// True when this scene draws the same picture as <paramref name="other"/>: the overlay draws a frame again only when
    /// something changed (as the SampleBot's overlay compared its lines, points and signature), or a second passed for
    /// the events' ages.
    /// </summary>
    public bool SameAs(OverlayScene? other) =>
        other is not null && Companions == other.Companions
        && Quest == other.Quest && Step == other.Step && Why == other.Why && Tasks.SequenceEqual(other.Tasks) && Rewards == other.Rewards && Equals(Character, other.Character)
        && Equals(Items, other.Items) && Wishes.SequenceEqual(other.Wishes) && Menus == other.Menus
        && Route.SequenceEqual(other.Route) && Teleports.SequenceEqual(other.Teleports) && Targets.SequenceEqual(other.Targets) && Vitals == other.Vitals && Me == other.Me
        && Enemies.SequenceEqual(other.Enemies) && Signature() == other.Signature();

    // (The old overlay's signature: the strip, the newest event and the count, and the oldest event's age in seconds.)
    private string Signature() =>
        $"{ActQuests?.Act}{string.Concat(ActQuests?.Done.Select(d => d ? '1' : '0') ?? [])}{(Events.Count > 0 ? Events[^1].At : default).Ticks}{Events.Count}{(int)(Now - (Events.Count > 0 ? Events[0].At : default)).TotalSeconds}";
}

/// <summary>Their life and mana, in percent.</summary>
/// <param name="Life">Life, 0 to 100.</param>
/// <param name="Mana">Mana, 0 to 100.</param>
public readonly record struct OverlayVitals(int Life, int Mana);

/// <summary>The act the character is in and its quests in order (by <see cref="QuestId"/>), done or not.</summary>
/// <param name="Act">The act, in words ("Act 3").</param>
/// <param name="Done">Each quest of the act, in order: true once rewarded or completed in the quest log.</param>
public sealed record ActQuestStrip(string Act, IReadOnlyList<bool> Done)
{
    /// <inheritdoc/>
    public bool Equals(ActQuestStrip? other) => other is not null && Act == other.Act && Done.SequenceEqual(other.Done);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Act, Done.Count);
}

/// <summary>An event worth a glance at the bottom left: what happened, when, and its kind's colour.</summary>
/// <param name="At">When it happened (UTC).</param>
/// <param name="Text">What happened, in a few words.</param>
/// <param name="Color">Its kind's colour (kills red, loot gold, travel teal...).</param>
public sealed record OverlayEvent(DateTime At, string Text, System.Drawing.Color Color);

/// <summary>Where the character aims an attack: a line from them to it, the skill's icon at its end.</summary>
/// <param name="Kind">How the attack reaches: a bolt, a blow, a blast all round where it lands.</param>
/// <param name="Skill">The skill; <see cref="SkillId.None"/> for their weapon's plain attack.</param>
/// <param name="From">Where the character stands, in the overlay's pixels.</param>
/// <param name="To">Where it is aimed, in the overlay's pixels.</param>
/// <param name="Icon">The skill's icon from the game's files, or null without.</param>
public sealed record OverlayTarget(Automation.Diagnostics.AttackKind Kind, SkillId Skill, (int X, int Y) From, (int X, int Y) To, Data.ItemPicture? Icon);
