using D2Dotnet.Automation.Characters;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// What defence is worth, in the needs of them, of each class and of the mercenary (DefenseNeeds); the mercenary's needs; and the
// level an item's affixes ask.
public sealed partial class GearEvaluator
{
    // The mercenary weighed for while none is known: the guides' usual hire.
    private const MonsterId UsualMercenary = MonsterId.Guard;

    private DefenseNeeds Defenses => _defenses ??= new DefenseNeeds(_data, _profiles);

    private DefenseNeeds? _defenses;

    // Where the character was when asked for last, whose monsters they meet too; and the mercenary asked for last.
    private ActId? _act;
    private (MonsterId Kind, int Level) _mercenary = (UsualMercenary, 0);
    private GearNeeds? _mercenaryNeeds;

    private (MonsterId, int, ActId?, Difficulty, ResistWorth)? _mercenaryAsked;

    // What a percent of life stolen is worth to the mercenary, in life points: they drink no potion and heals only by theirs
    // hits, so the guides put leech first on their gear ("the most important option for mercenaries on their helms is life
    // steal": invenglobal.com/articles/15240; maxroll.gg/d2/resources/mercenary dresses every hireling in a leech helm,
    // Andariel's Visage or Vampire Gaze). 10 a percent makes Andariel's 10% worth about a polearm's damage.
    internal const double MercenaryLifeStealWorth = 10;

    internal GearNeeds MercenaryNeeds(Monster mercenary)
    {
        _mercenary = (mercenary.Class, mercenary.GetStat(StatId.Level) ?? 0);
        return MercenaryNeeds();
    }

    // A fighter with no build: the Barbarian's needs before they had a build (no skills, no pages, no element, not a caster).
    internal GearNeeds MercenaryNeeds()
    {
        // (Asked again for every item weighed for them: the hirelings' table looked through each time took 55 ms of the wishes.)
        // (They go where the character goes: the resistances the monsters ahead hurt with weigh for them as for them.)
        var resist = _theirs?.Needs.Resist ?? ResistWorth.Usual;
        var asked = (_mercenary.Kind, _mercenary.Level, _act, Hardest, resist);
        if (_mercenaryNeeds is { } known && _mercenaryAsked == asked)
            return known;
        _mercenaryAsked = asked;
        var defense = Defenses.For(_mercenary.Kind, _mercenary.Level, _act, Hardest);
        if (_mercenaryNeeds is { } same && same.Difficulty == Hardest && same.Defense == defense && same.Resist == resist)
            return same;
        var generic = Profiles.Generic(CharacterClass.Barbarian);
        return _mercenaryNeeds = new GearNeeds
        {
            Class = CharacterClass.Barbarian,
            Caster = generic.UsesMana,
            Skills = new Dictionary<SkillId, double>(),
            SkillTabs = new Dictionary<int, double>(),
            SpellElement = null,
            ElementSkills = 0,
            Difficulty = Hardest,
            LifePerVitality = generic.LifePerVitality,
            ManaPerEnergy = generic.ManaPerEnergy,
            Defense = defense,
            Resist = resist,
            LifeStealWorth = MercenaryLifeStealWorth,
            CrushedLife = Defenses.CrushedLife(_mercenary.Kind, _mercenary.Level, Hardest),
        };
    }

    // (Asked of every item owned, again and again: an item's affixes never change.)
    private int AffixesAsk(Item item, CharacterClass? of)
    {
        if (item.Affixes is not { } affixes)
            return 0;
        if (_affixesAsk.Count > 2000)
            _affixesAsk.Clear();
        return _affixesAsk.GetOrAdd((item.Id, item.Class, affixes.RarePrefix, affixes.RareSuffix, affixes.MagicPrefix, affixes.MagicSuffix, of), static (_, ask) => ask.Names.RequiredLevel(ask.Item, ask.Of),
            (Names: _data.ItemNames, Item: item, Of: of));
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(UnitId, ItemId, int, int, int, int, CharacterClass?), int> _affixesAsk = [];

    // What a runeword asks: the highest of its base's and its runes'. (Told by its stats, a search of every runeword: asked
    // of every base the runeword planner weighs, again and again, so kept by the item and its stats.)
    private int RunewordAsk(Item item)
    {
        if (_runewordAsk.Count > 2000)
            _runewordAsk.Clear();
        return _runewordAsk.GetOrAdd((item.Class, item.Stats), static (_, ask) => ask.Catalog.MadeIn(ask.Item) is { } word ? ask.Catalog.RequiredLevel(word, ask.Item) : 0,
            (Catalog: _data.RunewordCatalog, Item: item));
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(ItemId, StatList), int> _runewordAsk = [];

    private DefenseWorth DefenseFor(MainPlayer player)
    {
        _act = Defenses.ActOf(player.Area);
        return Defenses.For(player, Hardest);
    }
}
