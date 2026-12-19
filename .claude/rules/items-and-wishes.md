---
paths:
  - "src/**/Items/**"
  - "src/**/Town/**"
  - "src/D2Dotnet/Data/**"
  - "tests/**/Items/**"
  - "tests/**/Town/**"
---

# Items: one answer to "does she want this", and how bag, stash, crafts and defence are judged

- **The wish list**: `IWishList` (`WishList`) is the one answer to "does she want this, and why". It asks the plans there
  are (gear, runewords, cube, imbue, restock, crafts, former gear) and adds none of its own. Whatever picks up, stashes,
  swaps, sells, drops, cubes or buys asks it. `WantedGuard` stands before the two clicks an item is lost by (the shop's and
  the ground's) and refuses one that is wanted; a test fails when another file clicks there. A quest item comes before
  any treasure (a treasure gives way to it; runewords, quest items, tomes and the cube never do).
- **Bag and stash**: `Items/Packing` is pure: `GridPacker` puts an item where most of what she finds still fits after it
  (over the sizes she really finds, `find-sizes.csv`) and finds the fewest moves that make room; `ItemMover` clicks them.
  `StashService` fills every page before laying one out anew, and lays every page out anew before something neither the
  wish list nor `IOutfits.Keeps` wants makes way for a better find; with stash and bag full, a better treasure trades places
  with the worse one in the stash, and the worse is sold. The stash keeps `StashService.ParkingReserve` cells free for
  parking (the cube's rejuvenations); a treasure of no use never takes them, and while they are not free the least such
  treasures on her own page are sold (run3602: every page full, no rejuvenation, driven from Terror's End again and again). A town visit leaves her with charms, the cube, tomes and keys,
  the restock plan's potions and what a quest's reward waits for.
- **Crafting** (the Horadric Cube's orange items, for her and the mercenary): recipes and affixes from the game's tables
  (`CraftRecipes`, `AffixTables`); `CraftPlanner` rolls every recipe she has a spare rune for in every base she or he can wear
  and asks the outfits (`OutfitPlanner.Trial`) what each is worth, worth it from 4 points a craft on average; worked out
  beside play on fixed seeds, kept until her level, points, outfits or worth change. Ingredients are wishes
  (`WishKind.Craft`). Nothing is gambled. `ItemCrafter` crafts after the runewords. Sources: maxroll.gg crafted items,
  diablobytes crafting guide, invenglobal 15220, d2r-lootgoblin HoradricArts.
- **What defence is worth** (`DefenseNeeds`, in every outfit's score): the share of the act's monsters' blows that miss by
  it, of the wearer's life, by the game's chance to hit (`HitChance`), weighed over the whole outfit as each point saves
  less than the one before; for the mercenary by his own life and defence (`Hirelings`). Sources: maxroll.gg hit-chance
  mechanics, purediablo 1133.
- **What the game will not let on** (`RefusedGear`): what a magic, rare or crafted item's affixes ask counts as its required
  level; a piece refused anyway is not tried again, in later games neither, until the one who tried it has gained a level.
