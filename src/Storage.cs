using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    internal static class Storage
    {
        internal static int Revision;
        internal static bool InStore
        {
            get
            {
                return EmporiumEntry.Instance != null && !TransitUI.IsOpen &&
                    (MapUIManager.Instance == null || !MapUIManager.Instance.IsOutside) &&
                    PlayerStore.Instance != null && (int)PlayerStore.Instance.playerLocation == 0;
            }
        }
        internal static bool IsSalesCounter(GameInventory grid)
        {
            return grid != null && grid == EmporiumEntry.Instance?.backInvinvElement;
        }
        internal static Dictionary<GameInventory, string> Roots()
        {
            var result = new Dictionary<GameInventory, string>();
            EmporiumEntry e = EmporiumEntry.Instance;
            if (e == null) return result;
            Action<GameInventory, string> add = (g, key) => { if (g != null) result[g] = key; };
            add(e.invElement, "root"); add(e.backInvinvElement, "backInv"); add(e.frontInvinvElement, "frontInv");
            add(e.hiddenElement, "hidden"); add(e.showcaseElement, "showcase"); add(e.afterhourInventory, "afterhour");
            add(e.hirelingInv, "hireling"); add(e.responseInventory, "response"); add(e.responseInventoryClosable, "responseClosable");
            return result;
        }

        internal static List<GameGridInventory> Grids(GameItem item)
        {
            var grids = GraphUtils.FindChildrenType<GameGridInventory>(item, null, null);
            if (item.contentWindow != null && item.contentWindow.childElement is GameGridInventory)
                grids.Add((GameGridInventory)item.contentWindow.childElement);
            // Legacy keys used this ordering. Only immediate owner grids are configurable here.
            return grids.Where(g => g != null && g.GetParentItem() == item).Distinct()
                .OrderBy(g => g.identifier ?? "", StringComparer.Ordinal).ThenBy(g => g.widthPixels).ThenBy(g => g.heightPixels).ToList();
        }
        internal static List<GameSlotInventory> TrapSlots(GameItem item)
        {
            if (item == null || (!item.IsTag(RatTrap.MOUSE_TRAP_TAG) && item.identifier != "mouse_trap"))
                return new List<GameSlotInventory>();
            var slots = GraphUtils.FindChildrenType<GameSlotInventory>(item, null, null);
            var primary = RatTrap.GetTrapSlot(item);
            if (primary != null && !slots.Contains(primary)) slots.Add(primary);
            return slots.Where(s => s != null && s.GetParentItem() == item).Distinct()
                .OrderBy(s => s.identifier ?? "", StringComparer.Ordinal).ThenBy(s => s.GetType().Name, StringComparer.Ordinal).ToList();
        }
        internal static string Key(GameInventory grid)
        {
            if (grid == null) return null;
            if (MachineFeed.PackView(grid))
            {
                string material = MachineFeed.ViewMaterial(grid);
                return string.IsNullOrEmpty(material) ? null : "r:workshop_pack:" + material;
            }
            string root;
            if (Roots().TryGetValue(grid, out root)) return "r:" + root;
            GameItem parent = grid.GetParentItem();
            if (parent != null && parent.uniqueId != 0)
            {
                var gg = grid as GameGridInventory;
                int index = gg == null ? -1 : Grids(parent).IndexOf(gg);
                if (index >= 0) return "i:" + parent.uniqueId + ":" + index;
                var others = GraphUtils.FindChildrenType<GameInventory>(parent, null, null)
                    .Where(g => !(g is GameGridInventory) && g.GetParentItem() == parent)
                    .OrderBy(g => g.identifier ?? "", StringComparer.Ordinal).ThenBy(g => g.GetType().Name, StringComparer.Ordinal).ToList();
                index = others.IndexOf(grid);
                if (index >= 0) return "i:" + parent.uniqueId + ":n" + index;
            }
            return !string.IsNullOrEmpty(grid.identifier) ? "r:" + grid.identifier : null;
        }

        internal static Rule Read(GameInventory grid, bool preview = false)
        { return Read(grid, Key(grid), preview); }
        internal static Rule Read(GameInventory grid, string key, bool preview)
        {
            string current = key == null ? null : ModHelper.GetModData(Core.Id, key, null);
            Rule r = Rule.Parse(current);
            if (r != null) { if (r.Input) r.Output = false; return ReadAreaRule(grid, key, r, preview); }
            if (current != null)
            {
                Core.Warn("Invalid storage rule. Sorting disabled for area: " + key);
                return new Rule { Receive = new FilterNode(), Reject = new FilterNode() };
            }
            // Import on first use too: supports enabling the new mod mid-session.
            string old = key == null ? null : ModHelper.GetModData(Core.LegacyId, key, null);
            if (old != null)
            {
                r = Rule.FromLegacy(old, ModHelper.GetModData(Core.LegacyId, "x:" + key, null), ModHelper.GetModData(Core.LegacyId, "m:" + key, null));
                if (r.Input) r.Output = false;
                Save(grid, r); return ReadAreaRule(grid, key, r, preview);
            }
            return ReadAreaRule(grid, key, new Rule(), preview);
        }
        private static Rule ReadAreaRule(GameInventory grid, string key, Rule rule, bool preview)
        {
            if (IsSalesCounter(grid)) CounterPreferences.Migrate(grid, rule);
            else if (key != null && Vending.Machine(grid) != null) Vending.SeedExclusions(grid, key, rule, preview);
            return rule;
        }
        internal static void Save(GameInventory grid, Rule rule)
        {
            string key = Key(grid);
            if (key == null) throw new InvalidOperationException(Loc.Get("storage_key_missing"));
            string raw = rule.Serialize();
            if (Rule.Parse(raw) == null) throw new InvalidOperationException(Loc.Get("storage_rule_invalid"));
            if (ModHelper.GetModData(Core.Id, key, null) != raw) { ModHelper.SetModData(Core.Id, key, raw); Revision++; }
        }
        internal static string Display(GameInventory grid, Rule rule)
        {
            if (!string.IsNullOrEmpty(rule.DisplayName)) return rule.DisplayName;
            string key = Key(grid);
            switch (key)
            {
                case "r:root": return Loc.Get("storage_main");
                case "r:backInv": return Loc.Get("storage_back");
                case "r:frontInv": return Loc.Get("storage_front");
                case "r:hidden": return Loc.Get("storage_hidden");
                case "r:showcase": return Loc.Get("storage_showcase");
                case "r:afterhour": return Loc.Get("storage_after_hours");
                case "r:hireling": return Loc.Get("storage_hireling");
            }
            return Name(grid);
        }
        internal static List<string> Order()
        {
            var order = Codec.ReadList(ModHelper.GetModData(Core.Id, "route_order", ""));
            var remaining = new List<KeyValuePair<string, Rule>>();
            foreach (string key in ModHelper.GetModDataKeys(Core.Id))
            {
                if (!(key.StartsWith("r:", StringComparison.Ordinal) || key.StartsWith("i:", StringComparison.Ordinal)) || order.Contains(key)) continue;
                Rule rule = Rule.Parse(ModHelper.GetModData(Core.Id, key, null));
                if (rule != null && rule.Input) remaining.Add(new KeyValuePair<string, Rule>(key, rule));
            }
            // Legacy priority is used only to seed the visible list, never as a second runtime sort.
            return OrderRules.AppendMissing(order, remaining.Select(p => new KeyValuePair<string, int>(p.Key, p.Value.Priority)));
        }
        internal static void SaveOrder(List<string> order) { SaveSetting("route_order", Codec.List(order.Distinct())); }
        internal static string Fallback
        {
            get { return ModHelper.GetModData(Core.Id, "fallback", ""); }
            set { SaveSetting("fallback", value ?? ""); }
        }
        internal static List<string> ProtectedIds()
        { return Codec.ReadList(ModHelper.GetModData(Core.Id, "protected_ids", "")); }
        internal static void SaveProtected(IEnumerable<string> ids)
        { SaveSetting("protected_ids", Codec.List(ids.Distinct())); }
        internal static bool StoryBox(GameInventory grid)
        {
            for (int depth = 0; grid != null && depth < 64; depth++)
            {
                var owner = grid.GetParentItem();
                if (owner == null) return false;
                if (owner.IsTag("LOU_TOY_BOX_TAG")) return true;
                grid = owner.parentInventory;
            }
            return grid != null;
        }
        internal static AreaAccess Access(GameInventory grid)
        { return Access(grid, Key(grid)); }
        internal static AreaAccess Access(GameInventory grid, string key)
        {
            if (key == null || StoryBox(grid)) return new AreaAccess();
            string saved = ModHelper.GetModData(Core.Id, "access:" + key, null);
            var preset = saved == null ? AreaAccess.Initial(Fridge.Smart(grid), Vending.Machine(grid) != null, MachineAreas.Output(grid), OpenedSupplyCrate(grid)) : null;
            if (preset != null && (IsSalesCounter(grid) || PackingMachine.Section(grid) == "storage")) preset.Insert = true;
            var access = AreaAccess.Resolve(saved, preset);
            if (MachineFeed.PackView(grid)) access.Remove = false;
            if (grid.GetParentItem()?.identifier == MachineFeed.Brewer)
            {
                access.Remove &= MachineAreas.FermentationBin(grid);
                access.Insert &= MachineFeed.Identify(grid) != null;
            }
            return access;
        }
        private const string StolenLockId = "LOCK_ID_STOLEN";

        internal static bool OpenedSupplyCrate(GameInventory grid)
        {
            var item = grid == null ? null : grid.GetParentItem();
            if (item == null || item.contentWindow == null || item.contentWindow.childElement != grid) return false;
            if (!item.IsTag(LockHelper.LOCKED_CONTAINER_TAG))
                return item.IsGameItemType("SUPPLY_CRATE") && Accessible(grid, false);
            if (item.GetTagReadonly(LockHelper.LOCK_STATUS).GetBool()) return false;
            // UnlockContainer removes SUPPLY_CRATE; the original card lock remains on the empty case.
            switch (LockHelper.GetLock(item))
            {
                case LockHelper.LOCK_ID_SEC: case LockHelper.LOCK_ID_COMMAND: case LockHelper.LOCK_ID_MED:
                case LockHelper.LOCK_ID_SUP: case LockHelper.LOCK_ID_SER: case LockHelper.LOCK_ID_SCI: case LockHelper.LOCK_ID_ENG:
                case StolenLockId:
                    return Accessible(grid, false);
                default: return false;
            }
        }
        internal static void SaveAccess(GameInventory grid, AreaAccess access)
        {
            string key = Key(grid);
            if (key == null) throw new InvalidOperationException(Loc.Get("storage_key_missing"));
            string raw = access.Serialize(); SaveSetting("access:" + key, raw);
            if (ModHelper.GetModData(Core.Id, "access:" + key, null) != raw) throw new InvalidOperationException(Loc.Get("storage_access_failed"));
        }
        internal static bool RemoveSupported(GameInventory grid)
        {
            if (MachineFeed.PackView(grid) || StoryBox(grid)) return false;
            var item = grid.GetParentItem();
            string role = MachineAreas.Role(grid);
            bool mouseTrap = MachineAreas.MouseTrap(grid);
            bool output = MachineAreas.Output(grid) || (role.Length == 0 && grid.IsInsertLocked() && !grid.IsRemoveLocked());
            return AreaPolicy.SafeSource(true, MachineAreas.Input(grid) || (item != null && item.IsGameItemType("MACHINE")), output, Vending.Machine(grid) != null, Fridge.Zone(grid) != ColdZone.None, mouseTrap);
        }
        internal static bool IsContainerBody(GameItem item)
        { return item != null && (item.IsTag("LOU_TOY_BOX_TAG") || item.IsGameItemType("STORAGE") || item.IsGameItemType("MACHINE") || item.IsTag("LOCKED_CONTAINER_TAG") || item.IsGameItemType("SUPPLY_CRATE")); }
        internal static void SaveSetting(string key, string value)
        { if (ModHelper.GetModData(Core.Id, key, "") != value) { ModHelper.SetModData(Core.Id, key, value); Revision++; } }
        internal static void RememberItem(GameItem item)
        { ModHelper.SetModData(Core.Id, "label:" + Codec.Encode(item.identifier), item.GetDisplayName(false)); }
        internal static string ItemLabel(string id)
        { return ModHelper.GetModData(Core.Id, "label:" + Codec.Encode(id), id); }
        internal static void Migrate()
        {
            int imported = 0;
            foreach (string key in ModHelper.GetModDataKeys(Core.LegacyId))
            {
                if (!(key.StartsWith("r:", StringComparison.Ordinal) || key.StartsWith("i:", StringComparison.Ordinal))) continue;
                if (ModHelper.HasModData(Core.Id, key)) continue;
                string raw = ModHelper.GetModData(Core.LegacyId, key, null);
                if (Rule.Parse(raw) == null) continue;
                Rule r = Rule.FromLegacy(raw, ModHelper.GetModData(Core.LegacyId, "x:" + key, null), ModHelper.GetModData(Core.LegacyId, "m:" + key, null));
                ModHelper.SetModData(Core.Id, key, r.Serialize()); imported++;
            }
            foreach (string key in new[] { "min_score", "rel_floor", "cap_low", "cap_high" })
                if (!ModHelper.HasModData(Core.Id, key) && ModHelper.HasModData("sdjybn.vendingrestock", key))
                    ModHelper.SetModData(Core.Id, key, ModHelper.GetModData("sdjybn.vendingrestock", key, "0"));
            if (!ModHelper.GetModDataBool(Core.Id, "area_mode_v1", false))
            {
                string oldFallback = Fallback;
                if (!string.IsNullOrEmpty(oldFallback))
                {
                    Rule r = Rule.Parse(ModHelper.GetModData(Core.Id, oldFallback, null));
                    if (r != null && r.Input) { r.Receive = new FilterNode { Kind = "all" }; ModHelper.SetModData(Core.Id, oldFallback, r.Serialize()); }
                    Fallback = "";
                }
                ModHelper.SetModDataBool(Core.Id, "area_mode_v1", true); Revision++;
            }
            if (imported > 0) Core.Log("Imported " + imported + " legacy area rules. The original data is retained.");
        }
        internal static bool Accessible(GameInventory grid, bool input)
        {
            if (grid == null || (input ? grid.IsInsertLocked() : grid.IsRemoveLocked())) return false;
            GameItem p = grid.GetParentItem();
            int depth = 0;
            while (p != null)
            {
                if (++depth > 64 || p.IsTag("LOU_TOY_BOX_TAG") || !GeneralHelper.IsItemEffectivelyOwned(p) ||
                    (p.contentWindow != null && p.contentWindow.isLocked && !EmbeddedBackpack(p)) ||
                    (p.IsTag("LOCKED_CONTAINER_TAG") && p.GetTagReadonly("LOCK_STATUS").GetBool())) return false;
                GameInventory parentGrid = p.parentInventory;
                if (parentGrid == null) break;
                if (parentGrid.IsRemoveLocked()) return false;
                p = parentGrid.GetParentItem();
            }
            return true;
        }
        private static bool EmbeddedBackpack(GameItem item)
        {
            if (!(item.IsTag("BACKPACK_TAG") || item.IsTag("backpack") || item.IsGameItemType("BACKPACK_TAG"))) return false;
            var slot = item.parentInventory as GameSlotInventory;
            var body = item.contentWindow == null ? null : item.contentWindow.childElement as GraphNodeStorage;
            if (slot == null || !slot.stealUI || slot.childItem != item || body == null || !slot.children.Contains(body)) return false;
            // stealUI locks the old standalone window while exposing the same content under the slot.
            // Require that actual public graph link, and never reinterpret a physical lock as UI state.
            TagState state;
            if (item.modifiedState.dict.TryGetValue(LockHelper.LOCK_STATUS, out state) && state.GetBool()) return false;
            return !item.modifiedState.dict.TryGetValue(SecuredContainerHelper.LOCK_TYPE, out state) || string.IsNullOrEmpty(state.GetString());
        }
        internal static List<GameInventory> Collect()
        {
            var result = new List<GameInventory>();
            Action<GameInventory> add = g => { if (g != null && !result.Contains(g)) result.Add(g); };
            if (InStore)
            {
                foreach (var pair in Roots()) if (pair.Value != "afterhour") add(pair.Key);
                foreach (GameInventory grid in ItemGrids(EmporiumEntry.Instance.GetAllItems(), EmporiumEntry.Instance.GetAllOwnedItems(false, false))) add(grid);
            }
            // Outside the shop only visible windows/afterhour inventory are considered.
            if (WindowsHandler.current != null && WindowsHandler.current.visibleWindows != null)
                foreach (PixelWindow window in WindowsHandler.current.visibleWindows.ToArray())
                    if (window != null && window.IsVisible())
                        foreach (GameInventory grid in GraphUtils.FindChildrenType<GameInventory>(window, null, null)) add(grid);
            return result;
        }
        internal static List<GameInventory> ItemGrids(IEnumerable<GameItem> all, IEnumerable<GameItem> owned)
        {
            // Shop fixtures may be supplied by another mod's owned-item query rather than native roots.
            // Keep the actual bag's grids and IDs; never assign the fixture's mounting slot to the bag.
            return all.Concat(owned).Where(i => i != null).Distinct()
                .SelectMany(i => Grids(i).Cast<GameInventory>().Concat(TrapSlots(i).Cast<GameInventory>()))
                .Distinct().ToList();
        }
        internal static string Name(GameInventory grid)
        {
            if (MachineFeed.PackView(grid)) return MachineFeed.Identify(grid)?.Title ?? Loc.Get("storage_temp");
            GameItem p = grid.GetParentItem();
            ColdZone zone = Fridge.Zone(grid);
            if (zone != ColdZone.None) return p.GetDisplayName(false) + " / " + Fridge.Name(zone);
            string packingSection = PackingMachine.Section(grid);
            if (packingSection == "storage") return p.GetDisplayName(false) + " / " + Loc.Get("pack_input");
            string panel = MachineAreas.Role(grid);
            if (panel == "batteries" || panel == "hub_interior")
                return p.GetDisplayName(false) + " / " + Loc.Get("feed_charge");
            if (p?.identifier == MachineFeed.Brewer && (panel == "normal" || panel == "small" || panel == "other" || panel == "ferment" || MachineFeed.Identify(grid) != null))
                return p.GetDisplayName(false) + " / " + Loc.Get(MachineFeed.Prefix + panel);
            string role = MachineAreas.Label(panel);
            if (p != null && role.Length == 0 && MachineAreas.MouseTrap(grid)) role = MachineAreas.Label("trap");
            if (p != null && role.Length == 0 && MachineAreas.ExternalOutput(grid)) role = MachineAreas.Label("output");
            if (p != null && role.Length > 0) return p.GetDisplayName(false) + " / " + role;
            return p == null ? (Key(grid) ?? Loc.Get("storage_temp")) : p.GetDisplayName(false) + " / " + (grid.identifier ?? Loc.Get("storage_slot"));
        }
    }
}
