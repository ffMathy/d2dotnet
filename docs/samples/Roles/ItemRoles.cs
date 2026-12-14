using D2Dotnet.Automation.Items;
using D2Dotnet.Game;

namespace D2Dotnet.Docs.Samples.Roles;

internal static class ItemRoles
{
    #region ICarriedItems
    public static bool ReadyToGo(ICarriedItems carried) =>
        carried.TownPortals() > 2 && carried.KeysCarried() > 0 && carried.LowestDurability() > 0.2;
    #endregion

    #region IWishList
    // What a find is wanted for, and what is sold: anything not on the list.
    public static string Say(IWishList wishes, Item item) => wishes.For(item) is { } wish ? $"kept: {wish.Reason}" : "to be sold";

    public static string StillWanted(IWishList wishes) => string.Join(", ", wishes.Open.Select(w => $"{w.What} {w.Reason}"));
    #endregion

    #region IItemWorth
    // A weapon's worth to a fighter counted double when the stash must choose.
    public sealed class WeaponsFirst(IItemWorth worth, IItemEvaluator gear) : IItemWorth
    {
        public double WorthOf(Item item, MainPlayer player) =>
            worth.WorthOf(item, player) * (gear.SlotOf(item) == GearSlot.Weapon ? 2 : 1);
    }
    #endregion

    #region ICountessTargets
    // The runeword a few Countess runs would finish, if any is worth them.
    public static string? Target(ICountessTargets targets) =>
        targets.CountessTarget(Difficulty.Nightmare, minGain: 50, maxRuns: 10) is { } target
            ? $"{target.Plan.Runeword.Name}, about {target.Runs:F0} runs"
            : null;
    #endregion

    #region ICursorClearer
    public static Task EmptyHandedAsync(ICursorClearer cursor, CancellationToken cancellationToken) =>
        cursor.ClearCursorAsync(cancellationToken);
    #endregion

    #region IItemEvaluator
    // What an item would add to what she wears; null when she has no use for its slot.
    public static bool IsWorthWearing(IItemEvaluator items, Item item, MainPlayer player, IReadOnlyList<Item> worn) =>
        items.CanWear(player, item) && items.Gain(item, player, worn) > 0;
    #endregion

    #region IRewardAnvil
    // Charsi's imbue: any rare-to-be she carries that is plain enough.
    public static Task<bool> ImbueAsync(IRewardAnvil anvil, CancellationToken cancellationToken) =>
        anvil.AnvilAsync(QuestId.Act1ToolsOfTheTrade, MonsterId.Charsi, "Charsi's imbue", item => item.Quality == ItemQuality.Normal, cancellationToken);
    #endregion

    #region IRoomMaker
    // Room for a two by three item, her potions kept.
    public static Task RoomForArmourAsync(IRoomMaker room, CancellationToken cancellationToken) =>
        room.MakeRoomForAsync(width: 2, height: 3, keepPotions: true, cancellationToken: cancellationToken);
    #endregion

    #region ISocketBases
    // Whether Larzuk's reward has a base to go to now.
    public static bool ToLarzuk(ISocketBases bases) => bases.ForLarzuk() is not null;
    #endregion

    #region IImbueBases
    // Whether a trip to Charsi is worth making now.
    public static bool ToCharsi(IImbueBases bases) => bases.ForCharsi() is not null;
    #endregion

    #region IStashPolicy
    public static bool KeepForLater(IStashPolicy stash, Item item) => stash.IsTreasure(item) || stash.IsCharm(item);
    #endregion

    #region IWeaponSwap
    // Khalim's Will in hand for the orb, then her own weapon again.
    public static async Task SmashAsync(IWeaponSwap weapons, Func<Task> smash, CancellationToken cancellationToken)
    {
        var old = await weapons.WearInHandAsync(ItemId.KhalimsWill, cancellationToken);
        await smash();
        await weapons.WearOldWeaponAsync(ItemId.KhalimsWill, old, cancellationToken);
    }
    #endregion
}
