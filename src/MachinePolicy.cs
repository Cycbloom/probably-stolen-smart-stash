using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    internal static class Vending
    {
        // Old tickets and scratchers do not all carry the native LOTTERY type.
        private static readonly string[] DefaultExcludedItems = { "gamblers_coin", "lottery_ticket_old", "scratcher", "scratcher_stack" };
        private static readonly string[] DefaultExcludedTypes = { "LOTTERY", "DOCUMENT" };

        internal static void SeedExclusions(GameInventory grid, string key, Rule rule, bool preview = false)
        {
            string marker = "vending_exclusions_v2:" + key;
            if (ModHelper.GetModDataBool(Core.Id, marker, false)) return;

            string oldMarker = "vending_exclusions_v1:" + key;
            bool hasInitialDefaults = ModHelper.GetModDataBool(Core.Id, oldMarker, false);
            IEnumerable<string> items = SharedStockExclusions.TradeSupplies;
            IEnumerable<string> types = new[] { "ACCESS_CARD", SharedStockExclusions.HypertechGroupKey };
            if (!hasInitialDefaults)
            {
                items = items.Concat(DefaultExcludedItems);
                types = types.Concat(DefaultExcludedTypes);
            }

            var previous = rule.Reject;
            AreaFilters.MergeExclusions(rule, items, types);
            if (Rule.Parse(rule.Serialize()) == null)
            {
                rule.Reject = previous;
                Core.Warn("Vending exclusions could not be added to an oversized rule: " + key);
                return;
            }
            if (preview) return;
            Storage.Save(grid, rule);
            if (!hasInitialDefaults) ModHelper.SetModDataBool(Core.Id, oldMarker, true);
            ModHelper.SetModDataBool(Core.Id, marker, true);
        }

        internal static void AddStockTags(GameItem item, List<string> types)
        {
            if (SharedStockExclusions.IsHypertech(item.identifier, item.IsTag))
                types.Add(SharedStockExclusions.HypertechGroupKey);
        }

        internal static bool IsDefaultExcludedItem(string id)
        {
            return Array.IndexOf(DefaultExcludedItems, id) >= 0;
        }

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
