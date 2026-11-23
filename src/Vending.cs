using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    internal static class Vending
    {
        internal static GameItem Machine(GameInventory grid)
        {
            GameItem p = grid.GetParentItem();
            return p != null && VendingMachineHelper.GetVendingInventory(p) == grid ? p : null;
        }
        internal static float Multiplier(GameItem item, int price)
        {
            if (item.IsGameItemType("MODULE") || item.IsGameItemType("NODE") || item.IsGameItemType("GUN_MOD") || item.IsGameItemType("CHEMICAL_SUPPLIES")) return .15f;
            if (item.IsGameItemType("LUXURY_ITEM")) return .165f;
            if (item.IsGameItemType("MATERIAL")) return .33f;
            if (item.IsGameItemType("ENERGY_CELL") || item.IsGameItemType("TOOL")) return .5f;
            if (item.IsGameItemType("FOOD") || item.IsGameItemType("WATER_RATION") || item.IsGameItemType("BREVAGE") || item.IsGameItemType("PROCESSED_FOOD") || item.IsGameItemType("TREAT")) return 1.5f;
            return price > 200 ? .25f : price >= 100 ? .5f : 1f;
        }
        internal static IEnumerable<Move> Moves(Target target, List<SourceItem> sources)
        {
            // Group by actual item instance: equal IDs with different quality/price/filters stay distinct.
            // Duplicate decay and hard caps remain shared by identifier.
            var candidates = new List<SourceItem>();
            foreach (SourceItem source in sources)
            {
                if (source.Source != target.Grid && Runner.Available(source) && target.Matches(source) &&
                    !HopperHelper.IsHopper(source.Item) && VendingMachineHelper.GetVendingPrice(source.Item) > 0) candidates.Add(source);
                yield return null;
            }
            double top;
            double floor = StockRules.Floor(candidates.Select(s => Candidate(s, target.Grid)).ToList(), Settings.Minimum, Settings.Relative, out top);
            int filled = 0;
            var blocked = new HashSet<SourceItem>();
            // Execute one unit at a time and recompute against real inventory after the native move.
            // A failed shape fit does not consume budget or prevent a different candidate from fitting.
            while (true)
            {
                StockCandidate choice = StockRules.Select(candidates.Where(s => !blocked.Contains(s) && Runner.Available(s))
                    .Select(s => Candidate(s, target.Grid)).ToList(), floor);
                if (choice == null) break;
                SourceItem best = (SourceItem)choice.Source;
                if (target.Grid.TryFindOneValidInventorySlot(best.Item) == null) { blocked.Add(best); yield return null; continue; }
                int before = Count(target.Grid, best.Item.identifier);
                yield return new Move { Target = target, Source = best, Amount = 1 };
                int moved = Count(target.Grid, best.Item.identifier) - before;
                if (moved <= 0) blocked.Add(best);
                else filled += moved;
            }
            Core.Log(Storage.Name(target.Grid) + "：补货 " + filled + " 件；本批最高 " + top.ToString("0.##") + "，下界 " + floor.ToString("0.##") + "，同类上限 " + Settings.LowCap + "/" + Settings.HighCap + "。");
        }
        private static StockCandidate Candidate(SourceItem s, GameInventory grid)
        {
            int price = VendingMachineHelper.GetVendingPrice(s.Item);
            float mult = Multiplier(s.Item, price);
            return new StockCandidate { Id = s.Item.identifier, Available = Math.Min(s.Remaining, s.Item.unitCount), Existing = Count(grid, s.Item.identifier),
                Cap = mult <= .5f ? Settings.LowCap : Settings.HighCap, BaseScore = price * mult, Source = s };
        }
        private static int Count(GameInventory grid, string id)
        {
            return grid.childItems.Where(i => i != null && i.parentInventory == grid && i.identifier == id).Sum(i => i.unitCount);
        }
    }
}
