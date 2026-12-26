using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    // Reservations never attach, detach, clone or modify a GameItem or a live inventory.
    internal sealed class PreviewSpace : IIngotPuritySpace
    {
        private sealed class Reservation
        {
            internal GameItem Template;
            internal GridShape Shape;
            internal int Units, Limit;
        }
        private readonly RouteReport report;
        private Dictionary<GameInventory, List<Reservation>> reservations = new Dictionary<GameInventory, List<Reservation>>();
        private Dictionary<GameItem, int> stackAdds = new Dictionary<GameItem, int>();
        private Dictionary<GameItem, int> sourceRemovals = new Dictionary<GameItem, int>();
        private Dictionary<string, int> stockAdds = new Dictionary<string, int>();
        private Dictionary<string, int> materialAdds = new Dictionary<string, int>();
        private Dictionary<string, int> ingotAdds = new Dictionary<string, int>();
        internal PreviewSpace(RouteReport report) { this.report = report; }
        internal int ReservedArea(GameInventory grid)
        {
            List<Reservation> pending;
            return reservations.TryGetValue(grid, out pending)
                ? pending.Sum(r => r.Shape.globalWidth * r.Shape.globalHeight) : 0;
        }
        public int Existing(RouteTarget target, string id)
        {
            var grid = (GameInventory)target.Native;
            int added; stockAdds.TryGetValue(target.Key + "\n" + id, out added);
            return added + grid.childItems.Where(i => i != null && i.parentInventory == grid && i.identifier == id).Sum(i =>
            { int removed; sourceRemovals.TryGetValue(i, out removed); return Math.Max(0, i.unitCount - removed); });
        }
        public int ExistingMaterial(RouteTarget target, string materialId, bool countedInUses)
        {
            var grid = (GameInventory)target.Native;
            int added; materialAdds.TryGetValue(target.Key + "\n" + materialId, out added);
            return added + MachineAreas.CountMaterialUnits(grid, materialId, countedInUses, i =>
            { int removed; sourceRemovals.TryGetValue(i, out removed); return removed; });
        }
        public IDictionary<string, int> ExistingIngots(RouteTarget target)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var grid = target == null ? null : target.Native as GameInventory;
            if (grid != null)
            {
                foreach (var kv in MachineAreas.CountIngotPurities(grid, i => { int r; sourceRemovals.TryGetValue(i, out r); return r; }))
                    counts[kv.Key] = kv.Value;
            }
            string prefix = (target == null ? "" : target.Key) + "\n";
            foreach (var kv in ingotAdds)
            {
                if (!kv.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string purity = kv.Key.Substring(prefix.Length);
                int cur; counts.TryGetValue(purity, out cur); counts[purity] = cur + kv.Value;
            }
            return counts;
        }
        public bool CanFitBatch(RouteTarget target, IList<BatchPick> picks)
        {
            if (picks == null || picks.Count == 0) return true;
            var grid = target == null ? null : target.Native as GameInventory;
            if (grid == null) return false;
            List<Reservation> prevList;
            bool hadList = reservations.TryGetValue(grid, out prevList);
            List<Reservation> savedList = hadList
                ? prevList.Select(r => new Reservation { Template = r.Template, Shape = r.Shape.Clone(), Units = r.Units, Limit = r.Limit }).ToList()
                : null;
            var savedStackAdds = new Dictionary<GameItem, int>(stackAdds);
            var savedSourceRemovals = new Dictionary<GameItem, int>(sourceRemovals);
            var savedStockAdds = new Dictionary<string, int>(stockAdds);
            var savedMaterialAdds = new Dictionary<string, int>(materialAdds);
            var savedIngotAdds = new Dictionary<string, int>(ingotAdds);
            bool savedApprox = report.Approximate;
            try
            {
                for (int i = 0; i < picks.Count; i++)
                {
                    int left = picks[i].Count;
                    while (left > 0)
                    {
                        Placement p = Put(picks[i].Item, target, left);
                        if (p.Amount <= 0) return false;
                        left -= p.Amount;
                    }
                }
                return true;
            }
            finally
            {
                if (hadList) reservations[grid] = savedList;
                else reservations.Remove(grid);
                stackAdds = savedStackAdds;
                sourceRemovals = savedSourceRemovals;
                stockAdds = savedStockAdds;
                materialAdds = savedMaterialAdds;
                ingotAdds = savedIngotAdds;
                report.Approximate = savedApprox;
            }
        }
        private Placement Accepted(RouteItem item, RouteTarget target, int amount)
        {
            string key = target.Key + "\n" + item.Facts.Id;
            int current; stockAdds.TryGetValue(key, out current); stockAdds[key] = current + amount;
            string matId = PrinterPlanner.ItemMaterialId(item);
            if (!string.IsNullOrEmpty(matId))
            {
                int matUnits = item.UsesRemaining > 0 ? item.UsesRemaining : item.IsCompacted ? amount * item.MaterialUnits : amount;
                string mKey = target.Key + "\n" + matId;
                int mCur; materialAdds.TryGetValue(mKey, out mCur); materialAdds[mKey] = mCur + matUnits;
                if (matId == IngotPurityPolicy.MetalIngotId)
                {
                    string pKey = target.Key + "\n" + (item.IngotPurity ?? "");
                    int pCur; ingotAdds.TryGetValue(pKey, out pCur); ingotAdds[pKey] = pCur + amount;
                }
            }
            var native = ((NativeSource)item.Native).Item;
            int removed; sourceRemovals.TryGetValue(native, out removed); sourceRemovals[native] = removed + amount;
            return new Placement { Amount = amount };
        }
        private Placement PutSlot(RouteItem item, RouteTarget target, GameSlotInventory slotGrid, GameItem sourceItem, int requested)
        {
            if (slotGrid.childItem != null)
            {
                if (sourceRemovals.ContainsKey(slotGrid.childItem))
                {
                    report.Approximate = true;
                    return new Placement { Reason = "reason_refill_estimate" };
                }
                if (!sourceItem.MayStack(slotGrid.childItem))
                    return new Placement { Reason = "reason_native_rejection" };
                int added; stackAdds.TryGetValue(slotGrid.childItem, out added);
                var existingSlot = slotGrid.GetIncompleteItemInventorySlot(slotGrid.childItem);
                int stackAmount = Math.Min(requested, Math.Min(NativeLimits.AddOnce(slotGrid.childItem, slotGrid, existingSlot),
                    Math.Max(0, NativeLimits.Capacity(slotGrid.childItem, slotGrid, existingSlot) - slotGrid.childItem.unitCount - added)));
                if (stackAmount <= 0) return new Placement { Reason = "reason_native_rejection" };
                stackAdds[slotGrid.childItem] = added + stackAmount;
                return Accepted(item, target, stackAmount);
            }
            List<Reservation> pending;
            if (!reservations.TryGetValue(slotGrid, out pending)) reservations[slotGrid] = pending = new List<Reservation>();
            if (pending.Count > 0)
            {
                Reservation r = pending[0];
                if (!sourceItem.MayStack(r.Template))
                    return new Placement { Reason = "reason_native_rejection" };
                var virtualSlot = new SlotMarker { inventory = slotGrid, item = r.Template, targetItem = r.Template, itemGridShape = r.Shape };
                int stackAmount = Math.Min(requested, Math.Min(NativeLimits.AddOnce(r.Template, slotGrid, virtualSlot), Math.Max(0, r.Limit - r.Units)));
                if (stackAmount > 0) { r.Units += stackAmount; return Accepted(item, target, stackAmount); }
                return new Placement { Reason = "reason_native_rejection" };
            }
            SlotMarker slot = slotGrid.TryFindOneValidInventorySlot(sourceItem);
            if (slot == null || slot.numTransfer <= 0) return new Placement { Reason = "reason_native_rejection" };
            int amount = Math.Min(requested, slot.numTransfer);
            GridShape reservedShape = slot.itemGridShape != null ? slot.itemGridShape.Clone() : new GridShapeBuilder(1, 1).Build();
            pending.Add(new Reservation
            {
                Template = sourceItem,
                Shape = reservedShape,
                Units = amount,
                Limit = Math.Max(amount, NativeLimits.Capacity(sourceItem, slotGrid, slot))
            });
            return Accepted(item, target, amount);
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
            var slotGrid = grid as GameSlotInventory;
            if (slotGrid != null) return PutSlot(item, target, slotGrid, source.Item, requested);
            var native = grid as GameGridInventory;
            if (native == null)
            {
                report.Approximate = true;
                return new Placement { Reason = "reason_special_estimate" };
            }
            if (grid.childItems.Count != 0 && grid.childItems.Any(i => i != null && sourceRemovals.ContainsKey(i)))
            {
                report.Approximate = true;
                return new Placement { Reason = "reason_refill_estimate" };
            }
            List<Reservation> pending;
            if (!reservations.TryGetValue(grid, out pending)) reservations[grid] = pending = new List<Reservation>();
            // Same existing-stack order as the native search, on a sorted copy (never Sort on childItems).
            if (grid.childItems.Count != 0)
            {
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
                            bool occupied = false;
                            foreach (var reservation in pending)
                                if (shape.Intersects(reservation.Shape, null)) { occupied = true; break; }
                            if (occupied) continue;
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
