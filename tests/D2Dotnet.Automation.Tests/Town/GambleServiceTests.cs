using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Town;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>The gambling's rule: when the character gambles, at whose menu row, and what of the gambler's goods pays for them.</summary>
public sealed class GambleServiceTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    [Theory]
    [InlineData(3_200_000, false, true)]
    [InlineData(1_000_000, false, false)]
    [InlineData(999_999, false, false)]
    [InlineData(3_200_000, true, false)]
    public void The_character_gambles_only_above_the_gold_kept_and_while_saving_up_for_nothing(int gold, bool savingUp, bool gambles) =>
        Assert.Equal(gambles, GambleService.WorthAVisit(gold, new GamblingOptions().KeepGold, savingUp));

    [Fact]
    public void A_million_is_kept_by_default() => Assert.Equal(1_000_000, new GamblingOptions().KeepGold);

    [Theory]
    [InlineData(MonsterId.Gheed, 1)]
    [InlineData(MonsterId.Jamella, 1)]
    [InlineData(MonsterId.Elzix, 2)]
    [InlineData(MonsterId.Alkor, 2)]
    [InlineData(MonsterId.Drehya, 2)]
    public void Gamble_is_found_in_each_gamblers_menu(MonsterId gambler, int row) => Assert.Equal(row, GambleService.GambleOption(gambler));

    [Fact]
    public void The_panel_names_gamblers_and_kinds_as_a_player_does()
    {
        Assert.Equal("Anya", GambleService.NameOf(MonsterId.Drehya));
        Assert.Equal("an amulet", GambleService.Describe(ItemId.Amulet));
        Assert.Equal("a ring", GambleService.Describe(ItemId.Ring));
    }

    [Fact]
    public void A_slot_can_gain_unless_a_unique_set_or_runeword_fills_it()
    {
        Assert.True(GambleService.SlotCanGain(GearSlot.Neck, []));
        Assert.True(GambleService.SlotCanGain(GearSlot.Neck, [Worn(ItemId.Amulet, ItemQuality.Rare)]));
        Assert.False(GambleService.SlotCanGain(GearSlot.Neck, [Worn(ItemId.Amulet, ItemQuality.Unique)]));
        Assert.False(GambleService.SlotCanGain(GearSlot.Head, [Worn(ItemId.Diadem, ItemQuality.Magic) with { IsRuneword = true }]));
        // (Two rings: either hand that holds no treasure, or one empty.)
        Assert.True(GambleService.SlotCanGain(GearSlot.Ring, [Worn(ItemId.Ring, ItemQuality.Unique)]));
        Assert.True(GambleService.SlotCanGain(GearSlot.Ring, [Worn(ItemId.Ring, ItemQuality.Unique), Worn(ItemId.Ring, ItemQuality.Magic)]));
        Assert.False(GambleService.SlotCanGain(GearSlot.Ring, [Worn(ItemId.Ring, ItemQuality.Unique), Worn(ItemId.Ring, ItemQuality.Set)]));
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Barbarian)]
    [InlineData(CharacterClass.Paladin)]
    public void Amulets_circlets_and_rings_are_gambled_for_any_class_and_no_weapon_or_armour(CharacterClass characterClass)
    {
        var gear = new GearEvaluator(Data, _ => null);
        var character = Character(characterClass, 69);
        var goods = new[] { Goods(ItemId.Ring), Goods(ItemId.Diadem), Goods(ItemId.Amulet), Goods(ItemId.ShortSword), Goods(ItemId.QuiltedArmor) };

        var chosen = GambleService.Choose(gear, character, [], goods).Select(g => g.Class).ToList();

        Assert.Equal([ItemId.Amulet, ItemId.Diadem, ItemId.Ring], chosen);
    }

    [GoldenFact]
    public void A_slot_held_by_a_unique_is_not_gambled_for()
    {
        var gear = new GearEvaluator(Data, _ => null);
        var worn = new[] { Worn(ItemId.Amulet, ItemQuality.Unique) with { Info = Data.Items.Find(ItemId.Amulet) } };

        var chosen = GambleService.Choose(gear, Character(CharacterClass.Necromancer, 69), worn, [Goods(ItemId.Amulet), Goods(ItemId.Ring)]).Select(g => g.Class);

        Assert.Equal([ItemId.Ring], chosen);
    }

    [GoldenTheory]
    [InlineData(MonsterId.Guard, ItemId.Pike)]
    [InlineData(MonsterId.Rogue2, ItemId.ShortBow)]
    [InlineData(MonsterId.Act5Hireling2Hand, ItemId.ShortSword)]
    public void The_mercenary_is_gambled_for_in_their_own_slots_by_their_hireling_kind(MonsterId kind, ItemId weapon)
    {
        var gear = new GearEvaluator(Data, _ => null);
        var stash = new GearStashPolicy(gear, new SellPolicy(Data, gear));
        var them = Them(kind);
        var goods = new[] { Goods(ItemId.Helm), Goods(ItemId.LeatherArmor), Goods(weapon), Goods(ItemId.Ring), Goods(ItemId.Amulet) };

        var chosen = GambleService.ChooseForMercenary(stash, them, [], goods).Select(g => g.Class).ToHashSet();

        Assert.Equal(new[] { ItemId.Helm, ItemId.LeatherArmor, weapon }.Order(), chosen.Order());
    }

    [GoldenFact]
    public void A_mercenary_slot_held_by_a_unique_or_a_better_base_is_not_gambled_for()
    {
        var gear = new GearEvaluator(Data, _ => null);
        var stash = new GearStashPolicy(gear, new SellPolicy(Data, gear));
        var unique = Worn(ItemId.Cap, ItemQuality.Unique) with { Info = Data.Items.Find(ItemId.Cap), Location = ItemLocation.Mercenary };
        var armour = Worn(ItemId.LeatherArmor, ItemQuality.Rare) with
        {
            Info = Data.Items.Find(ItemId.LeatherArmor), Location = ItemLocation.Mercenary,
            Stats = new StatList([new Stat(StatId.LifeSteal, 8), new Stat(StatId.FireResist, 30)]),
        };

        var chosen = GambleService.ChooseForMercenary(stash, Them(MonsterId.Guard), [unique, armour], [Goods(ItemId.Helm), Goods(ItemId.LeatherArmor), Goods(ItemId.Pike)]);

        Assert.Equal([ItemId.Pike], chosen.Select(g => g.Class));
    }

    private static Monster Them(MonsterId kind) => new()
    {
        Id = new UnitId(9), Class = kind,
        Stats = new StatList([new Stat(StatId.Level, 70), new Stat(StatId.Strength, 150), new Stat(StatId.Dexterity, 150), new Stat(StatId.Life, Monster.FullLife)]),
    };

    private static Item Worn(ItemId id, ItemQuality quality) =>
        new() { Id = new UnitId(500 + (uint)id), Class = id, Quality = quality, IsIdentified = true, Location = ItemLocation.Equipped };

    private static Item Goods(ItemId id) =>
        new() { Id = new UnitId(1000 + (uint)id), Class = id, Quality = ItemQuality.Normal, Info = Data.Items.Find(id), Location = ItemLocation.Vendor };

    private static MainPlayer Character(CharacterClass characterClass, int level) => new()
    {
        Class = characterClass, IsMainPlayer = true, Name = "Them",
        BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, 60), new Stat(StatId.Dexterity, 60)]),
    };
}
