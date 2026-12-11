using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    // Reservations never attach, detach, clone or modify a GameItem or a live inventory.
    internal sealed class PreviewSpace : IRouteSpace
    {
        private sealed class Reservation
        {
            internal GameItem Template;
            internal GridShape Shape;
            internal int Units, Limit;
        }
        private readonly RouteReport report;
        private readonly Dictionary<GameInventory, List<Reservation>> reservations = new Dictionary<GameInventory, List<Reservation>>();
        private readonly Dictionary<GameItem, int> stackAdds = new Dictionary<GameItem, int>();
        private readonly Dictionary<GameItem, int> sourceRemovals = new Dictionary<GameItem, int>();
        private readonly Dictionary<string, int> stockAdds = new Dictionary<string, int>();
        internal PreviewSpace(RouteReport report) { this.report = report; }
        public int Existing(RouteTarget target, string id)
        {
            var grid = (GameInventory)target.Native;
            int added; stockAdds.TryGetValue(target.Key + "\n" + id, out added);
            return added + grid.childItems.Where(i => i != null && i.parentInventory == grid && i.identifier == id).Sum(i =>
            { int removed; sourceRemovals.TryGetValue(i, out removed); return Math.Max(0, i.unitCount - removed); });
        }
        private Placement Accepted(RouteItem item, RouteTarget target, int amount)
        {
            string key = target.Key + "\n" + item.Facts.Id;
            int current; stockAdds.TryGetValue(key, out current); stockAdds[key] = current + amount;
            var native = ((NativeSource)item.Native).Item;
            int removed; sourceRemovals.TryGetValue(native, out removed); sourceRemovals[native] = removed + amount;
            return new Placement { Amount = amount };
        }
        public Placement Put(RouteItem item, RouteTarget target, int requested)
        {
            var source = (NativeSource)item.Native; var grid = (GameInventory)target.Native;
            int removed; sourceRemovals.TryGetValue(source.Item, out removed);
            requested = Math.Min(requested, Math.Max(0, source.Item.unitCount - NativeLimits.Keep(source.Item) - removed));
            requested = Math.Min(requested, source.Item.MaxNumRemove());
            if (requested <= 0) return new Placement { Reason = "reason_source_limit" };
            if (!Storage.Accessible(grid, true)) return new Placement { Reason = "reason_target_locked" };
            if (GraphUtils.FindParentEquals(grid, source.Item)) return new Placement { Reason = "reason_self" };
            var native = grid as GameGridInventory;
            if (native == null)
            {
                report.Approximate = true;
                return new Placement { Reason = "reason_special_estimate" };
            }
            if (grid.childItems.Any(i => i != null && sourceRemovals.ContainsKey(i)))
            {
                report.Approximate = true;
                return new Placement { Reason = "reason_refill_estimate" };
            }
            List<Reservation> pending;
            if (!reservations.TryGetValue(grid, out pending)) reservations[grid] = pending = new List<Reservation>();
            // Same existing-stack order as the native search, on a sorted copy (never Sort on childItems).
            foreach (GameItem stack in grid.childItems.Where(i => i != null && i.parentInventory == grid)
                .OrderBy(i => i.modifiedShape.minX).ThenBy(i => i.modifiedShape.minY))
            {
                if (!source.Item.MayStack(stack)) continue;
                int added; stackAdds.TryGetValue(stack, out added);
                var slot = grid.GetIncompleteItemInventorySlot(stack);
                int amount = Math.Min(requested, Math.Min(NativeLimits.AddOnce(stack, grid, slot), Math.Max(0, NativeLimits.Capacity(stack, grid, slot) - stack.unitCount - added)));
                if (amount <= 0) continue;
                stackAdds[stack] = added + amount; return Accepted(item, target, amount);
            }
            foreach (Reservation r in pending)
                if (source.Item.MayStack(r.Template))
                {
                    var slot = new SlotMarker { inventory = grid, item = r.Template, targetItem = r.Template, itemGridShape = r.Shape };
                    int amount = Math.Min(requested, Math.Min(NativeLimits.AddOnce(r.Template, grid, slot), Math.Max(0, r.Limit - r.Units)));
                    if (amount > 0) { r.Units += amount; return Accepted(item, target, amount); }
                }
            var builder = new GridShapeBuilder(source.Item.modifiedShape);
            // Native placement order: unflipped/flipped, orientation 0/3/2/1, then row/column.
            for (int flip = 0; flip < 2; flip++)
                for (int rotation = 0; rotation < 4; rotation++)
                    for (int y = 0; y < native.inventoryShape.height; y++)
                        for (int x = 0; x < native.inventoryShape.width; x++)
                        {
                            GridShape shape = builder.SetTransform(x, y, flip != 0, 4 - rotation).Build();
                            if (pending.Any(r => shape.Intersects(r.Shape, null))) continue;
                            SlotMarker slot = grid.TryInventorySlot(source.Item, requested, shape, source.Item.modifiedState);
                            if (slot == null || slot.numTransfer <= 0) continue;
                            int amount = Math.Min(requested, slot.numTransfer);
                            pending.Add(new Reservation { Template = source.Item, Shape = shape.Clone(), Units = amount,
                                Limit = Math.Max(amount, NativeLimits.Capacity(source.Item, grid, slot)) });
                            return Accepted(item, target, amount);
                        }
            return new Placement { Reason = "reason_native_rejection" };
        }
    }
}
