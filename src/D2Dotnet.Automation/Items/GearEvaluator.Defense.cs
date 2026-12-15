using D2Dotnet.Automation.Characters;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// What defence is worth, in the needs of her, of each class and of the mercenary (DefenseNeeds); the mercenary's needs; and the
// level an item's affixes ask.
public sealed partial class GearEvaluator
{
    // The mercenary weighed for while none is known: the guides' usual hire.
    private const MonsterId UsualMercenary = MonsterId.Guard;

    private DefenseNeeds Defenses => _defenses ??= new DefenseNeeds(_data, _profiles);

    private DefenseNeeds? _defenses;

    // Where she was when asked for last, whose monsters he meets too; and the mercenary asked for last.
    private ActId? _act;
    private (MonsterId Kind, int Level) _mercenary = (UsualMercenary, 0);
    private GearNeeds? _mercenaryNeeds;

    private (MonsterId, int, ActId?, Difficulty)? _mercenaryAsked;

    internal GearNeeds MercenaryNeeds(Monster mercenary)
    {
        _mercenary = (mercenary.Class, mercenary.GetStat(StatId.Level) ?? 0);
        return MercenaryNeeds();
    }

    // A fighter with no build: the Barbarian's needs before he had a build (no skills, no pages, no element, not a caster).
    internal GearNeeds MercenaryNeeds()
    {
        // (Asked again for every item weighed for him: the hirelings' table looked through each time took 55 ms of the wishes.)
        var asked = (_mercenary.Kind, _mercenary.Level, _act, Difficulty);
        if (_mercenaryNeeds is { } known && _mercenaryAsked == asked)
            return known;
        _mercenaryAsked = asked;
        var defense = Defenses.For(_mercenary.Kind, _mercenary.Level, _act, Difficulty);
        if (_mercenaryNeeds is { } same && same.Difficulty == Difficulty && same.Defense == defense)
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
            Difficulty = Difficulty,
            LifePerVitality = generic.LifePerVitality,
            ManaPerEnergy = generic.ManaPerEnergy,
            Defense = defense,
        };
    }

    // (Asked of every item owned, again and again: an item's affixes never change.)
    private int AffixesAsk(Item item)
    {
        if (item.Affixes is not { } affixes)
            return 0;
        if (_affixesAsk.Count > 2000)
            _affixesAsk.Clear();
        return _affixesAsk.GetOrAdd((item.Id, item.Class, affixes.RarePrefix, affixes.RareSuffix, affixes.MagicPrefix, affixes.MagicSuffix), static (_, ask) => ask.Names.RequiredLevel(ask.Item),
            (Names: _data.ItemNames, Item: item));
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(UnitId, ItemId, int, int, int, int), int> _affixesAsk = [];

    private DefenseWorth DefenseFor(MainPlayer player)
    {
        _act = Defenses.ActOf(player.Area);
        return Defenses.For(player, Difficulty);
    }
}
