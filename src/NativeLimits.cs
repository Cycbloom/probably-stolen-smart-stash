using System;

namespace SmartStash
{
    // Distinguish a per-transfer limit from total capacity retained/reserved across the batch.
    internal static class NativeLimits
    {
        private static int Max(Func<GameItem, GameInventory, SlotMarker, int> fn, GameItem item, GameInventory grid, SlotMarker slot)
        { return fn == null ? int.MaxValue : fn.InvokeAllReduce(item, grid, slot, InvokeFuncExtensions.BoolReduceMax); }
        private static int Min(Func<GameItem, GameInventory, SlotMarker, int> fn, GameItem item, GameInventory grid, SlotMarker slot)
        { return fn == null ? 0 : fn.InvokeAllReduce(item, grid, slot, InvokeFuncExtensions.BoolReduceMin); }
        internal static int Keep(GameItem item)
        {
            var grid = item.parentInventory;
            if (grid == null) return 0;
            var slot = grid.GetIncompleteItemInventorySlot(item);
            return Math.Max(0, Math.Max(Min(grid.minSlotAmountItemFunc, item, grid, slot), Min(item.minSlotAmountItemFunc, item, grid, slot)));
        }
        internal static int Capacity(GameItem item, GameInventory grid, SlotMarker slot)
        {
            if (grid.maxSlotAmountItemFunc == null && item.maxSlotAmountItemFunc == null) return 1;
            return Math.Max(0, Math.Min(Max(grid.maxSlotAmountItemFunc, item, grid, slot), Max(item.maxSlotAmountItemFunc, item, grid, slot)));
        }
        internal static int AddOnce(GameItem item, GameInventory grid, SlotMarker slot)
        { return Math.Max(0, Math.Min(Max(grid.maxSlotAddItemFunc, item, grid, slot), Max(item.maxSlotAddItemFunc, item, grid, slot))); }
    }
}
