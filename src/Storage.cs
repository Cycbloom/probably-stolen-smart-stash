using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    internal static class Storage
    {
        internal static bool InStore
        {
            get
            {
                return EmporiumEntry.Instance != null && !TransitUI.IsOpen &&
                    (MapUIManager.Instance == null || !MapUIManager.Instance.IsOutside) &&
                    PlayerStore.Instance != null && (int)PlayerStore.Instance.playerLocation == 0;
            }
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
        internal static string Key(GameInventory grid)
        {
            if (grid == null) return null;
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

        internal static Rule Read(GameInventory grid)
        {
            string key = Key(grid);
            Rule r = key == null ? null : Rule.Parse(ModHelper.GetModData(Core.Id, key, null));
            if (r != null) return r;
            // Import on first use too: supports enabling the new mod mid-session.
            string old = key == null ? null : ModHelper.GetModData(Core.LegacyId, key, null);
            if (old != null)
            {
                r = Rule.FromLegacy(old, ModHelper.GetModData(Core.LegacyId, "x:" + key, null), ModHelper.GetModData(Core.LegacyId, "m:" + key, null));
                Save(grid, r); return r;
            }
            return new Rule { Output = Settings.CrateOutput && UnlockedCrate(grid) };
        }
        internal static void Save(GameInventory grid, Rule rule)
        {
            string key = Key(grid);
            if (key == null) throw new InvalidOperationException("临时位置没有可保存的标识。");
            ModHelper.SetModData(Core.Id, key, rule.Serialize());
        }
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
            if (imported > 0) Core.Log("已复制 " + imported + " 个旧位置规则（含排除与且/或）；原数据保留。");
        }
        internal static bool UnlockedCrate(GameInventory grid)
        {
            GameItem p = grid.GetParentItem();
            return p != null && p.IsTag("LOCKED_CONTAINER_TAG") && !p.IsTag("LOU_TOY_BOX_TAG") &&
                !p.GetTagReadonly("LOCK_STATUS").GetBool() && (p.contentWindow == null || !p.contentWindow.isLocked);
        }
        internal static bool Accessible(GameInventory grid, bool input)
        {
            if (grid == null || (input ? grid.IsInsertLocked() : grid.IsRemoveLocked())) return false;
            GameItem p = grid.GetParentItem();
            int depth = 0;
            while (p != null)
            {
                if (++depth > 64 || !GeneralHelper.IsItemEffectivelyOwned(p) ||
                    (p.contentWindow != null && p.contentWindow.isLocked) ||
                    (p.IsTag("LOCKED_CONTAINER_TAG") && p.GetTagReadonly("LOCK_STATUS").GetBool())) return false;
                GameInventory parentGrid = p.parentInventory;
                if (parentGrid == null) break;
                if (parentGrid.IsRemoveLocked()) return false;
                p = parentGrid.GetParentItem();
            }
            return true;
        }
        internal static List<GameInventory> Collect()
        {
            var result = new List<GameInventory>();
            Action<GameInventory> add = g => { if (g != null && !result.Contains(g)) result.Add(g); };
            if (InStore)
            {
                foreach (var pair in Roots()) if (pair.Value != "afterhour") add(pair.Key);
                foreach (GameItem item in EmporiumEntry.Instance.GetAllItems())
                    foreach (GameInventory grid in Grids(item)) add(grid);
            }
            // Outside the shop only visible windows/afterhour inventory are considered.
            if (WindowsHandler.current != null && WindowsHandler.current.visibleWindows != null)
                foreach (PixelWindow window in WindowsHandler.current.visibleWindows.ToArray())
                    if (window != null && window.IsVisible())
                        foreach (GameInventory grid in GraphUtils.FindChildrenType<GameInventory>(window, null, null)) add(grid);
            return result;
        }
        internal static string Name(GameInventory grid)
        {
            GameItem p = grid.GetParentItem();
            return p == null ? (Key(grid) ?? "临时格子") : p.GetDisplayName(false) + " / " + (grid.identifier ?? "格子");
        }
    }
}
