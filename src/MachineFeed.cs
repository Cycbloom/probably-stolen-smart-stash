using System;
using System.Collections.Generic;

namespace SmartStash
{
    // One current-state predicate per destination. Never persist item state across runs.
    internal sealed class MachineFeed
    {
        internal const string Prefix = "feed_";
        internal const string Brewer = "brewing_convenience_machine";
        internal readonly string Kind;
        internal readonly string[] Options;
        private readonly HashSet<string> disabled = new HashSet<string>();
        internal MachineFeed(string kind, params string[] options) { Kind = kind; Options = options; }
        internal bool Enabled(string option) { return !disabled.Contains(option); }
        internal void Set(string option, bool enabled)
        {
            if (enabled) disabled.Remove(option); else disabled.Add(option);
        }
        private string Setting(string key) { return "feed:" + Kind + ":" + key; }
        internal void Save(string key) { Storage.SaveSetting(Setting(key), string.Join(",", disabled)); }
        internal string Title
        {
            get { return Kind == "pack" ? Loc.Get("feed_pack", LocHelper.GetLocalizedOrDefault("Item", "item_" + Options[0] + "_name", Options[0])) : Loc.Get(MachineFeed.Prefix + Kind); }
        }

        internal static string Primary(string id)
        {
            if (string.IsNullOrEmpty(id) || !id.StartsWith("artisan_workshop_", StringComparison.Ordinal)) return null;
            var lookup = ModHelper.Lookup<Func<string, string>>("artisan_workshop", "packaging.primary-input.v1");
            return lookup == null ? null : lookup(id);
        }

        // Current Workshop packs expose a temporary inventory, detached from the
        // item graph. Use only the visible contents and Workshop's own add callback.
        internal static bool PackView(GameInventory grid)
        { return grid is GameGridInventory && grid.dict != null && grid.IsTag("artisan_workshop_pack_grid"); }

        internal static string ViewMaterial(GameInventory grid)
        {
            string material = null;
            foreach (var child in grid.childItems)
            {
                if (child == null || child.parentInventory != grid) continue;
                if (material != null && material != child.identifier) return null;
                material = child.identifier;
            }
            return material;
        }

        internal static MachineFeed Identify(GameInventory grid)
        {
            if (PackView(grid))
            {
                string material = ViewMaterial(grid);
                return string.IsNullOrEmpty(material) ? null : new MachineFeed("pack", material);
            }
            var owner = grid == null ? null : grid.GetParentItem();
            if (owner == null || !(grid is GameGridInventory)) return null;
            string id = owner.identifier;
            switch (id)
            {
                case "furnace":
                    return MachineAreas.Role(grid) == "input" ? new MachineFeed("furnace", "common_ore", "scrap_metal", "junk", FurnaceFlux.SmallId, FurnaceFlux.LargeId) : null;
                case "deconstructor":
                    return MachineAreas.Role(grid) == "input" ? new MachineFeed("ruins", "size0", "medium1", "medium2", "size2") : null;
                case "charging_hub":
                    return MachineAreas.Role(grid) == "hub_interior" ? new MachineFeed("charge") : null;
                case "recharger":
                    return MachineAreas.Role(grid) == "batteries" ? new MachineFeed("charge") : null;
                case Brewer:
                    switch (MachineAreas.Role(grid))
                    {
                        case "grape": return new MachineFeed("grape", "normal", "small");
                        case "bottle": return new MachineFeed("bottle");
                        case "yeast": return new MachineFeed("yeast");
                        case "water": return new MachineFeed("water");
                        default: return null;
                    }
                default:
                    string primary = Primary(id);
                    return string.IsNullOrEmpty(primary) || owner.IsTag("artisan_workshop_sealed_payload") ? null : new MachineFeed("pack", primary);
            }
        }

        internal static MachineFeed Read(GameInventory grid, string key)
        {
            var feed = Identify(grid);
            if (feed != null && feed.Options.Length > 1)
                foreach (string value in ModHelper.GetModData(Core.Id, feed.Setting(key), "").Split(','))
                    if (Array.IndexOf(feed.Options, value) >= 0) feed.Set(value, false);
            return feed;
        }
        internal bool Allows(string option)
        { return Array.IndexOf(Options, option) >= 0 && Enabled(option); }

        internal bool Matches(GameItem item)
        {
            if (item == null) return false;
            switch (Kind)
            {
                case "pack": return item.identifier == Options[0];
                case "furnace": return Allows(Primary(item.identifier) ?? MaterialCompactorHelper.MaterialIdOf(item));
                case "ruins":
                    if (!item.IsTag("RUINED_MACHINE_V2_TAG")) return false;
                    int size = RuinedMachineHelper.GetSize(item);
                    if (size != 1) return Allows("size" + size);
                    if (item.spritePath == "ruined_machine_medium1") return Allows("medium1");
                    if (item.spritePath == "ruined_machine_medium2") return Allows("medium2");
                    return Allows("medium1") && Allows("medium2");
                case "charge":
                    return item.IsTag("power_source_item") && !PowerHelper.IsDisposablePowerSource(item) &&
                        !CurrentConverterHelper.IsCurrentConverter(item) && !HypertechBatteryHelper.IsHypertechBattery(item) &&
                        !PowerHelper.IsPowerSourceFull(item);
                case "grape":
                    if (!item.IsTag("BERRY_TAG") || !item.modifiedState.dict.ContainsKey("BERRY_CONDITION_INT")) return false;
                    int grade = item.GetTagReadonly("BERRY_CONDITION_INT").GetInt();
                    // InsBerryUI shows normal for 0/1 and small for 2. The brewer's bin names differ.
                    return (grade == 0 || grade == 1) && Allows("normal") || grade == 2 && Allows("small");
                case "yeast": return item.IsTag("WINE_YEAST_TAG");
                case "bottle": return item.IsTag("WINE_CONTAINER_TAG") && !WineHelper.IsFermentingOrFinished(item) &&
                    (!item.IsTag("LIQUID_CONTAINER_TAG") || WaterHelper.GetCurrentCapacityML(item) == 0);
                case "water": return item.IsTag("LIQUID_CONTAINER_TAG") && !WineHelper.IsFermentingOrFinished(item) &&
                    WaterHelper.GetCurrentCapacityML(item) > 0;
                default: return false;
            }
        }
        internal static bool CanTake(GameInventory grid, GameItem item)
        {
            var owner = grid.GetParentItem();
            return owner == null || owner.identifier != Brewer ||
                (MachineAreas.Role(grid) == "ferment" && WineHelper.IsFermentingOrFinished(item));
        }
    }
}
