using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>A weapon and a shield weighed, and worn, as the pair of hands they are, against a two-handed weapon.</summary>
public sealed class PairOfHandsTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    [GoldenFact]
    public void A_shield_that_is_nothing_alone_beside_a_staff_is_clearly_better_with_a_weapon()
    {
        var gear = Gear();
        var (leaf, sword, shield) = (Leaf(), Weapon("bsd", 2, allSkills: 1), Pledge(3));
        Assert.Null(gear.Gain(shield, Character(), [leaf]));
        Assert.False(gear.IsUpgrade(sword, Character(), [leaf], 8));
        Assert.Equal([sword, shield], gear.PairOfHands(Character(), [leaf], [shield, sword]));
        // Not one half, nor beside a one-handed weapon (the shield is worn by itself then).
        Assert.Empty(gear.PairOfHands(Character(), [leaf], [shield]));
        Assert.Empty(gear.PairOfHands(Character(), [sword with { Location = ItemLocation.Equipped }], [shield, sword with { Id = new UnitId(5) }]));
        // Nor with a shield of no use: the staff stays on.
        Assert.Empty(gear.PairOfHands(Character(), [leaf], [sword, Weapon("sml", 4, allSkills: 0)]));
        // Nor with a quest's weapon.
        Assert.Empty(gear.PairOfHands(Character(), [leaf], [shield, Weapon("qf2", 7, allSkills: 1)]));
        // Their Spirit needs no partner: it goes on first, and the shield then by itself.
        var spirit = Made("Spirit", "bsd", 6, GemSlot.Weapon, 4);
        Assert.Empty(gear.PairOfHands(Character(), [leaf], [spirit, shield]));
        Assert.True(gear.IsUpgrade(shield, Character(), [spirit with { Location = ItemLocation.Equipped }], 8));
        Assert.True(gear.GainOf([spirit, shield], Character(), [leaf]) > gear.Gain(spirit, Character(), [leaf]) + 100);
    }

    [GoldenFact]
    public void No_pair_takes_the_bow_from_them_who_shoots()
    {
        var archer = Profiles.FireSorceress with { Class = CharacterClass.Amazon, Build = "Archer", Skills = new SkillTable([SkillId.MultipleShot]) };
        var gear = GearEvaluator.FromProfiles(Data, new CharacterProfileProvider([archer]));
        var character = Character() with
        {
            Class = CharacterClass.Amazon, Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.MultipleShot] = new SkillPoints { Level = 20 } },
            BaseStats = new StatList([new Stat(StatId.Level, 59), new Stat(StatId.Strength, 100), new Stat(StatId.Dexterity, 150)]),
        };
        Item[] pair = [Weapon("bsd", 2, allSkills: 0), Pledge(3)];
        Assert.Empty(gear.PairOfHands(character, [Weapon("sbw", 1, allSkills: 0) with { Location = ItemLocation.Equipped }], pair));
        // (Beside a staff, no weapon for their arrows either, the pair is clearly better.)
        Assert.Equal(2, gear.PairOfHands(character, [Weapon("cst", 1, allSkills: 0) with { Location = ItemLocation.Equipped }], pair).Count);
    }

    [GoldenFact]
    public void Ancients_Pledge_is_planned_with_the_weapon_the_character_has_and_not_without()
    {
        Item[] runes = [Rune(ItemId.RalRune), Rune(ItemId.OrtRune), Rune(ItemId.TalRune)];
        var game = new ItemsGame { Player = Character(), Inventory = new Inventory { Items = [.. runes, Leaf()] } };
        var planner = new RunewordPlanner(game.Reader, Data, Gear(), new MemorySockets(), () => game.Player!, new EverLater());
        var @base = RunewordPlanner.Planned(Data.FindItem("lrg")!, 3) with { Id = new UnitId(8), IsSocketed = true, Location = ItemLocation.Inventory };
        Assert.Null(planner.BestFor(@base));
        var sword = Weapon("bsd", 2, allSkills: 1) with { Location = ItemLocation.Stash };
        game.Inventory = new Inventory { Items = [.. runes, Leaf(), sword] };
        var plan = planner.BestFor(@base);
        Assert.Equal(("Ancients' Pledge", sword.Id), (plan?.Runeword.Name, plan?.Partner?.Id));
        Assert.EndsWith(" together with the Broad Sword the character has", plan!.ToString(), StringComparison.Ordinal);
    }

    [GoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_weapon_goes_on_first_and_the_staff_comes_back_when_the_shield_does_not(bool shieldGoesOn)
    {
        var game = new FakeGame
        {
            Player = Character(), Menus = new OpenMenus { Inventory = true },
            Inventory = new Inventory { Items = [Leaf(), Weapon("bsd", 2, allSkills: 1) with { Position = new Point(0, 0) }, Pledge(3) with { Position = new Point(2, 0) }] },
        };
        var hands = new Hands(game, shieldGoesOn);
        await using var provider = TestHost.Over(game, s => s.AddSingleton(Data).AddSingleton<IGameInput>(hands).AddSingleton<IClientArea>(new Window())
            .AddSingleton(new DataFolder(Directory.CreateTempSubdirectory("pair").FullName)));
        provider.GetRequiredService<GearEvaluator>().Difficulty = Difficulty.Nightmare;
        hands.Learn(provider.GetRequiredService<GameUi>(), provider.GetRequiredService<InventoryPanel>());
        Assert.Equal(shieldGoesOn, await provider.GetRequiredService<GearWearer>().WearPairAsync(provider.GetRequiredService<GameUi>()));
        ItemId[] worn = [ItemId.BroadSword, shieldGoesOn ? ItemId.LargeShield : Leaf().Class];
        Assert.Equal(worn, hands.Worn);
        // Their staff is kept for now, not sold at the same visit; back in hand it is no former gear.
        Assert.Equal(shieldGoesOn, provider.GetRequiredService<FormerGear>().Holds(game.Inventory.Items.Single(i => i.Id == Leaf().Id)));
    }

    // ---- Fixture ----

    private static GearEvaluator Gear()
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        gear.Difficulty = Difficulty.Nightmare;
        return gear;
    }

    private static MainPlayer Character() => new()
    {
        Class = CharacterClass.Sorceress, IsMainPlayer = true, Name = "Them", Area = AreaId.Harrogath,
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 59)]),
        BaseStats = new StatList([new Stat(StatId.Level, 59), new Stat(StatId.Strength, 55), new Stat(StatId.Dexterity, 50)]),
    };

    private static Item Made(string runeword, string code, uint id, GemSlot slot, int sockets) => Data.RunewordCatalog.Simulate(
        Data.Runewords.First(r => r.Name == runeword), RunewordPlanner.Planned(Data.FindItem(code)!, sockets), slot) with
    {
        Id = new UnitId(id), Location = ItemLocation.Inventory,
    };

    private static Item Leaf() => Made("Leaf", "cst", 1, GemSlot.Weapon, 2) with { Location = ItemLocation.Equipped };

    private static Item Pledge(uint id) => Made("Ancients' Pledge", "lrg", id, GemSlot.Shield, 3);

    private static Item Weapon(string code, uint id, int allSkills)
    {
        var info = Data.FindItem(code)!;
        return new Item
        {
            Id = new UnitId(id), Class = info.Id, Info = info, Quality = ItemQuality.Magic, IsIdentified = true, Location = ItemLocation.Inventory,
            Stats = new StatList(allSkills > 0 ? [new Stat(StatId.AllSkills, allSkills)] : []),
        };
    }

    private static Item Rune(ItemId rune) =>
        new() { Id = new UnitId(100 + (uint)rune), Class = rune, Info = Data.Items.Find(rune), Quality = ItemQuality.Normal, Location = ItemLocation.Stash };

    private sealed class Window : IClientArea
    {
        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 2560, 1440);
    }

    /// <summary>The game's answer to the clicks: an item picked up from its cell, worn at a click beside the cells (what it replaces onto the cursor), put back into them.</summary>
    private sealed class Hands(FakeGame game, bool shieldGoesOn) : IGameInput
    {
        private readonly Dictionary<(int X, int Y), UnitId> _cells = [];
        private (int X, int Y) _aim;

        public List<ItemId> Worn { get; } = [];

        private Action<Item> _aimAt = _ => { };
        private bool _learning;

        public void Learn(GameUi ui, InventoryPanel panel)
        {
            _aimAt = item => ui.ClickRightPanel(panel.CentreOf(item));
            foreach (var item in game.Inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList())
                Learn(item);
        }

        // Where the bot clicks for the item as it lies.
        private void Learn(Item item)
        {
            _learning = true;
            _aimAt(item);
            _learning = false;
            _cells[_aim] = item.Id;
        }

        public void AimAt((int X, int Y) screen) => _aim = screen;

        public void LeftClick()
        {
            if (_learning)
                return;
            var held = game.Inventory.Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);
            if (_cells.TryGetValue(_aim, out var there))
            {
                if (held is null)
                {
                    Put(i => i.Id == there ? i with { Location = ItemLocation.Cursor } : i);
                    return;
                }

                // Where the cell's own item was: what is held goes there.
                var at = game.Inventory.Items.First(i => i.Id == there).Position;
                var put = held with { Location = ItemLocation.Inventory, Position = at };
                Put(i => i.Id == held.Id ? put : i);
                Learn(put);
            }
            else if (held is not null && (shieldGoesOn || held.Class != ItemId.LargeShield))
            {
                var shield = held.Class == ItemId.LargeShield;
                Put(i => i.Id == held.Id ? i with { Location = ItemLocation.Equipped }
                    : i.Location == ItemLocation.Equipped && !shield ? i with { Location = ItemLocation.Cursor } : i);
                Worn.Add(held.Class);
            }
        }

        private void Put(Func<Item, Item> change) => game.Inventory = new Inventory { Items = [.. game.Inventory.Items.Select(change)] };

        public void RightClick()
        {
        }

        public void ShiftLeftClick()
        {
        }

        public void RightClickStandingStill()
        {
        }

        public void PressKey(int virtualKey)
        {
        }

        public void ShiftPressKey(int virtualKey)
        {
        }

        public void TypeText(string text)
        {
        }

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }
}
