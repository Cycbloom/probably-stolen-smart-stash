namespace SmartStash
{
    internal static class Vending
    {
        internal static GameItem Machine(GameInventory grid)
        {
            var scene = EmporiumEntry.Instance;
            var slot = scene == null ? null : scene.vendingMachineElement;
            return Machine(grid, slot == null ? null : slot.childItem);
        }
        // Native vending machines need not carry VENDING_MACHINE_TAG. Use their actual shop slot.
        internal static GameItem Machine(GameInventory grid, GameItem installed)
        { return grid != null && installed != null && VendingMachineHelper.GetVendingInventory(installed) == grid ? installed : null; }
        internal static float Multiplier(GameItem item, int price)
        {
            if (item.IsGameItemType("MODULE") || item.IsGameItemType("NODE") || item.IsGameItemType("GUN_MOD") || item.IsGameItemType("CHEMICAL_SUPPLIES")) return .15f;
            if (item.IsGameItemType("LUXURY_ITEM")) return .165f;
            if (item.IsGameItemType("MATERIAL")) return .33f;
            if (item.IsGameItemType("ENERGY_CELL") || item.IsGameItemType("TOOL")) return .5f;
            if (item.IsGameItemType("FOOD") || item.IsGameItemType("WATER_RATION") || item.IsGameItemType("BREVAGE") || item.IsGameItemType("PROCESSED_FOOD") || item.IsGameItemType("TREAT")) return 1.5f;
            return price > 200 ? .25f : price >= 100 ? .5f : 1f;
        }
        internal static bool Powered(GameInventory grid)
        { GameItem machine = Machine(grid); return machine != null && MachineHelper.CanPower(machine); }
    }
}
