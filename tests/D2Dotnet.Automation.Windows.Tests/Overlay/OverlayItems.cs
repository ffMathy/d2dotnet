using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Overlay;
using D2Dotnet.Overlay.Contributors;

namespace D2Dotnet.Automation.Tests.Overlays;

/// <summary>
/// What a sorceress of level 56 has on her, as the reader gives it: runewords, a rare ring, uniques, a set, charms, a jewel,
/// gems and runes, an unidentified item, her mercenary's gear and the plain things. Described with the game's tables when
/// it is installed, else with made-up descriptions of the same sizes.
/// </summary>
internal static class OverlayItems
{
    private static readonly Lazy<ItemsPanelModel> Made = new(() => GoldenGame.IsInstalled
        ? new Possessions(GoldenGame.Install!.Data, new ItemArt(GoldenGame.Install.Data, GoldenGame.Install.Files), [new SpiritNotes()]).Of(Inventory, Me, Mercenary) : Invented());

    public static ItemsPanelModel Model => Made.Value;

    public static IReadOnlyList<WishGoal> Wishes
    {
        get
        {
            var art = GoldenGame.IsInstalled ? new ItemArt(GoldenGame.Install!.Data, GoldenGame.Install.Files) : null;
            WishPart Part(string name, ItemId item, int count = 1) => new(name, count, art?.Of(item));
            return
            [
                new WishGoal("Spirit", ForMercenary: false, ItemTone.Unique)
                {
                    Has = [Part("Tal Rune", ItemId.TalRune), Part("Thul Rune", ItemId.ThulRune), Part("Ort Rune", ItemId.OrtRune)],
                    Missing = [Part("Amn Rune", ItemId.AmnRune), Part("a Crystal Sword or a Broad Sword with 4 sockets", ItemId.CrystalSword)],
                },
                new WishGoal("Amulet of fast casting", ForMercenary: false, ItemTone.Crafted) { Has = [Part("Ral Rune", ItemId.RalRune)], Missing = [Part("Perfect Topaz", ItemId.PerfectTopaz, 2)] },
                new WishGoal("Insight", ForMercenary: true, ItemTone.Unique) { Has = [Part("Ral Rune", ItemId.RalRune)], Missing = [Part("Sol Rune", ItemId.SolRune), Part("a Bardiche with 4 sockets", ItemId.Bardiche)] },
            ];
        }
    }

    public static MainPlayer Me => new()
    {
        Class = CharacterClass.Sorceress, Area = AreaId.KurastDocks, BaseStats = Stats((StatId.Level, 56, 0)),
        Stats = Stats((StatId.Strength, 90, 0), (StatId.Dexterity, 44, 0)),
    };

    public static Monster Mercenary => new()
    {
        Class = MonsterId.Guard, Stats = Stats((StatId.Level, 54, 0), (StatId.Strength, 102, 0), (StatId.Dexterity, 80, 0), (StatId.Life, 100, 0)),
    };

    public static Inventory Inventory
    {
        get
        {
            uint unit = 0;
            Item Put(ItemLocation where, int x, int y, ItemId item, ItemQuality quality, (StatId, int, int)[] stats, params (StatId, int, int)[] own) => new()
            {
                Id = new UnitId(++unit), Class = item, Info = GoldenGame.Install!.Data.Items.Find(item), Quality = quality, IsIdentified = true, Location = where,
                Position = new Point(x, y), Stats = Stats(stats), BaseStats = Stats(own),
            };
            Item At(ItemLocation where, int place, ItemId item, ItemQuality quality, (StatId, int, int)[] stats, params (StatId, int, int)[] own) => Put(where, place, 0, item, quality, stats, own);
            Item Bag(int x, int y, ItemId item, ItemQuality quality, (StatId, int, int)[] stats, params (StatId, int, int)[] own) => Put(ItemLocation.Inventory, x, y, item, quality, stats, own);
            int Cast(SkillId skill, int level) => ((int)skill << 6) + level;
            int Unique(string name) => GoldenGame.Install!.Data.UniqueItems.First(u => u.Name == name).Index;
            int Set(string name) => GoldenGame.Install!.Data.SetItems.First(u => u.Name == name).Index;
            const ItemLocation worn = ItemLocation.Equipped, his = ItemLocation.Mercenary;
            return new Inventory
            {
                Items =
                [
                    At(worn, 4, ItemId.CrystalSword, ItemQuality.Normal, [(StatId.MinDamage, 5, 0), (StatId.MaxDamage, 15, 0), (StatId.AllSkills, 2, 0), (StatId.FasterCastRate, 32, 0),
                        (StatId.FasterHitRecovery, 55, 0), (StatId.DefenseVsMissiles, 250, 0), (StatId.Vitality, 22, 0), (StatId.MaxMana, 104, 0), (StatId.AbsorbMagic, 7, 0),
                        (StatId.ColdMinDamage, 3, 0), (StatId.ColdMaxDamage, 14, 0), (StatId.ColdLength, 3, 0), (StatId.LightningMinDamage, 1, 0), (StatId.LightningMaxDamage, 50, 0),
                        (StatId.PoisonMinDamage, 154, 0), (StatId.PoisonMaxDamage, 154, 0), (StatId.PoisonLength, 5, 0), (StatId.PoisonCount, 1, 0), (StatId.LifeSteal, 7, 0), (StatId.NumSockets, 4, 0),
                        (StatId.Durability, 17, 0), (StatId.MaxDurability, 20, 0)], (StatId.MinDamage, 5, 0), (StatId.MaxDamage, 15, 0)) with { IsRuneword = true, IsSocketed = true },
                    At(worn, 5, ItemId.TowerShield, ItemQuality.Set, [(StatId.Defense, 24, 0), (StatId.ChanceToBlock, 44, 0), (StatId.AllSkills, 1, 0), (StatId.Durability, 56, 0), (StatId.MaxDurability, 60, 0),
                        (StatId.VelocityPercent, -10, 0)], (StatId.Defense, 24, 0), (StatId.ChanceToBlock, 24, 0)) with { FileIndex = Set("Sigon's Guard") },
                    At(worn, 1, ItemId.Circlet, ItemQuality.Rare, [(StatId.Defense, 28, 0), (StatId.AddSkillTab, 1, 8), (StatId.FasterCastRate, 10, 0), (StatId.Strength, 12, 0), (StatId.MaxLife, 24, 0),
                        (StatId.LightningResist, 28, 0), (StatId.ItemChargedSkill, (27 << 8) + 21, Cast(SkillId.Teleport, 3)), (StatId.Durability, 30, 0), (StatId.MaxDurability, 35, 0)], (StatId.Defense, 28, 0)),
                    At(worn, 3, ItemId.AncientArmor, ItemQuality.Magic, [(StatId.Defense, 329, 0), (StatId.MaxLife, 36, 0), (StatId.Durability, 60, 0), (StatId.MaxDurability, 60, 0), (StatId.VelocityPercent, -5, 0)], (StatId.Defense, 234, 0)),
                    At(worn, 10, ItemId.LightGauntlets, ItemQuality.Unique, [(StatId.Defense, 24, 0), (StatId.FireSkills, 1, 1), (StatId.FasterCastRate, 20, 0), (StatId.FireMinDamage, 1, 0), (StatId.FireMaxDamage, 6, 0),
                        (StatId.ManaRecoveryBonus, 25, 0), (StatId.Durability, 14, 0), (StatId.MaxDurability, 18, 0)], (StatId.Defense, 11, 0)) with { FileIndex = Unique("Magefist") },
                    At(worn, 8, ItemId.PlatedBelt, ItemQuality.Set, [(StatId.Defense, 120, 0), (StatId.DefensePerLevel, 2, 0), (StatId.MaxLife, 20, 0), (StatId.FireResist, 20, 0), (StatId.Durability, 14, 0), (StatId.MaxDurability, 24, 0)],
                        (StatId.Defense, 8, 0)) with { FileIndex = Set("Sigon's Wrap") },
                    At(worn, 6, ItemId.Ring, ItemQuality.Rare, [(StatId.FasterCastRate, 10, 0), (StatId.MaxMana, 74, 0), (StatId.Strength, 9, 0), (StatId.FireResist, 11, 0), (StatId.ColdResist, 11, 0),
                        (StatId.LightningResist, 11, 0), (StatId.PoisonResist, 11, 0), (StatId.MagicFind, 12, 0)]),
                    At(worn, 2, ItemId.Amulet, ItemQuality.Crafted, [(StatId.AddClassSkills, 2, 1), (StatId.FasterCastRate, 18, 0), (StatId.SkillOnGetHit, 5, Cast(SkillId.FrostNova, 4)), (StatId.MaxLife, 37, 0)]),
                    At(his, 4, ItemId.Bardiche, ItemQuality.Normal, [(StatId.TwoHandedMinDamage, 1, 0), (StatId.TwoHandedMaxDamage, 36, 0), (StatId.LifeSteal, 7, 0), (StatId.CrushingBlow, 25, 0), (StatId.Strength, 20, 0),
                        (StatId.Vitality, 10, 0), (StatId.ManaAfterKill, 2, 0), (StatId.NumSockets, 2, 0), (StatId.Durability, 32, 0), (StatId.MaxDurability, 50, 0)],
                        (StatId.TwoHandedMinDamage, 1, 0), (StatId.TwoHandedMaxDamage, 27, 0)) with { IsRuneword = true, IsSocketed = true },
                    Bag(0, 0, ItemId.GrandCharm, ItemQuality.Magic, [(StatId.AddSkillTab, 1, 8), (StatId.MaxLife, 27, 0)]),
                    Bag(1, 0, ItemId.SmallCharm, ItemQuality.Magic, [(StatId.FireResist, 7, 0)]),
                    Bag(1, 1, ItemId.SmallCharm, ItemQuality.Magic, [(StatId.FireResist, 7, 0)]),
                    Bag(1, 2, ItemId.Jewel, ItemQuality.Magic, [(StatId.AttackRatingPerLevel, 3, 0), (StatId.IncreasedAttackSpeed, 15, 0)]),
                    Bag(2, 0, ItemId.CrystalSword, ItemQuality.Normal, [(StatId.MinDamage, 5, 0), (StatId.MaxDamage, 15, 0), (StatId.NumSockets, 4, 0), (StatId.Durability, 20, 0), (StatId.MaxDurability, 20, 0)],
                        (StatId.MinDamage, 5, 0), (StatId.MaxDamage, 15, 0)) with { IsSocketed = true },
                    Bag(4, 0, ItemId.Ring, ItemQuality.Unique, []) with { IsIdentified = false },
                    Bag(5, 0, ItemId.AmnRune, ItemQuality.Normal, []), Bag(6, 0, ItemId.PerfectTopaz, ItemQuality.Normal, []), Bag(7, 0, ItemId.PerfectTopaz, ItemQuality.Normal, []),
                    Bag(8, 0, ItemId.TomeOfTownPortal, ItemQuality.Normal, [(StatId.Quantity, 14, 0)]), Bag(9, 0, ItemId.TomeOfIdentify, ItemQuality.Normal, [(StatId.Quantity, 9, 0)]),
                    Bag(4, 1, ItemId.Key, ItemQuality.Normal, [(StatId.Quantity, 7, 0)]), Bag(5, 1, ItemId.AntidotePotion, ItemQuality.Normal, []),
                    Bag(6, 1, ItemId.Belt, ItemQuality.Magic, []) with { IsIdentified = false },
                    Bag(6, 2, ItemId.HoradricCube, ItemQuality.Normal, []), At(ItemLocation.Cube, 0, ItemId.PerfectAmethyst, ItemQuality.Normal, []),
                    At(worn, 11, ItemId.ShortStaff, ItemQuality.Normal, [(StatId.TwoHandedMinDamage, 1, 0), (StatId.TwoHandedMaxDamage, 5, 0), (StatId.AllSkills, 1, 0), (StatId.NumSockets, 2, 0),
                        (StatId.Durability, 18, 0), (StatId.MaxDurability, 20, 0)], (StatId.TwoHandedMinDamage, 1, 0), (StatId.TwoHandedMaxDamage, 5, 0)),
                    At(his, 1, ItemId.Crown, ItemQuality.Rare, [(StatId.Defense, 41, 0), (StatId.LifeSteal, 5, 0), (StatId.FireResist, 22, 0), (StatId.Durability, 31, 0), (StatId.MaxDurability, 50, 0)], (StatId.Defense, 41, 0)),
                    At(ItemLocation.Stash, 1, ItemId.PerfectTopaz, ItemQuality.Normal, []), At(ItemLocation.Stash, 2, ItemId.PerfectTopaz, ItemQuality.Normal, []),
                    At(ItemLocation.Stash, 0, ItemId.PerfectRuby, ItemQuality.Normal, []),
                ],
                Belt = new Belt { Items = [.. Enumerable.Range(0, 8).Select(i => Put(ItemLocation.Belt, i % 4, i / 4, i < 5 ? ItemId.SuperHealingPotion : ItemId.SuperManaPotion, ItemQuality.Normal, []))], Equipped = ItemId.PlatedBelt },
            };
        }
    }

    public static StatList Stats(params (StatId Id, int Value, int Layer)[] stats) => new(stats.Select(s => new Stat(s.Id, s.Value, (ushort)s.Layer)));

    // (Without the game: an item in every slot and most cells, with the longest lines the game has and more of them than go on a screen.)
    private static ItemsPanelModel Invented()
    {
        ItemIcon Icon(string name, int lines, int x, int y = 0, int width = 1, int height = 1) => new(new ItemDescription
        {
            Name = name, Base = "Colossus Crossbow", Tone = ItemTone.Rare, State = "Ethereal (Cannot be Repaired), Socketed (3)",
            Facts = [new ItemFact("Two-Hand Damage: 132 to 264", Raised: true), new ItemFact("Durability: 14 of 50")],
            Requirements = [new ItemRequirement("Required Strength: 163", Met: true), new ItemRequirement("Required Level: 75", Met: false)],
            Modifiers = [.. Enumerable.Repeat("15% Chance to cast level 22 Corpse Explosion when you kill an enemy that has been standing there", lines)],
            Sockets = 3, Socketed = [new ItemSocket(ItemId.AmnRune, "Amn Rune")],
        }, null, x, y, width, height, Note: "Kept for Breath of the Dying") { Where = "somewhere" };
        return new ItemsPanelModel
        {
            Worn = [.. ItemsView.Slots.Keys.Order().Select(p => Icon("Storm Loop", p == 4 ? 60 : 3, p))], Mercenary = [.. ItemsView.MercenarySlots.Keys.Order().Select(p => Icon("Havoc Song", 2, p))], HasMercenary = true,
            Carried = [.. Enumerable.Range(0, 10).Select(x => Icon("Charm", 1, x, 0, 1, 3))], Belt = [.. Enumerable.Range(0, 16).Select(i => Icon("Potion", 0, i % 4, i / 4))], BeltRows = 4,
            Stash = [.. Enumerable.Range(1, 80).Select(i => new Supply($"Perfect Topaz of the kind {i}", i))],
        };
    }

    private sealed class SpiritNotes : IItemNotes
    {
        public string? NoteOf(Item item) => item.Location != ItemLocation.Inventory ? null : item.Class switch
        {
            ItemId.CrystalSword => "Kept for Spirit: it waits for a Thul Rune",
            ItemId.AmnRune => "Kept for Spirit",
            _ => null,
        };
    }
}
