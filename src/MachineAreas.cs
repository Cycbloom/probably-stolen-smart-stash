using System.Collections.Generic;

namespace SmartStash
{
    internal static class MachineAreas
    {
        internal static string Role(GameInventory grid)
        {
            if (grid == null) return "";
            GameItem owner = grid.GetParentItem();
            if (owner == null || owner.contentWindow == null) return "";
            return FindRole(owner.contentWindow.childElement, grid, owner.identifier == MachineFeed.Brewer);
        }
        private static string FindRole(PixelElement element, GameInventory grid, bool brewer)
        {
            var panel = element as MachineryPanel;
            if (panel != null)
            {
                var stores = new List<GraphNodeStorage>();
                panel.CollectStorage(stores);
                if (!stores.Contains(grid)) return "";
                if (brewer && panel.role == "supplies" && stores.Count == 2)
                    return stores[0] == grid ? "yeast" : "water";
                return panel.role ?? "";
            }
            var row = element as MachineryPanelRow;
            if (row != null)
                foreach (var child in row.Panels)
                {
                    string role = FindRole(child, grid, brewer);
                    if (role.Length != 0) return role;
                }
            var stack = element as MachineryStack;
            if (stack != null)
                foreach (var child in stack.elements)
                {
                    string role = FindRole(child, grid, brewer);
                    if (role.Length != 0) return role;
                }
            return "";
        }
        internal static GameInventory ConfigTarget(GameItem hit, GameInventory hovered)
        {
            if (hit != null && (hit.IsTag(RatTrap.MOUSE_TRAP_TAG) || hit.identifier == "mouse_trap"))
            {
                var slot = RatTrap.GetTrapSlot(hit);
                if (MouseTrap(slot)) return slot;
            }
            return hovered ?? hit?.parentInventory;
        }
        internal static bool MouseTrap(GameInventory grid)
        {
            if (grid == null) return false;
            GameItem owner = grid.GetParentItem();
            if (owner == null || !(owner.IsTag(RatTrap.MOUSE_TRAP_TAG) || owner.identifier == "mouse_trap")) return false;
            return grid is GameSlotInventory && (grid.IsTag(RatTrap.MOUSE_TRAP_TAG) || Role(grid) == "trap");
        }
        internal static bool ExternalOutput(GameInventory grid)
        {
            if (grid == null) return false;
            GameItem owner = grid.GetParentItem();
            return owner != null && ExternalOutput(owner.identifier, grid.identifier, grid.GetType().FullName);
        }
        internal static bool ExternalOutput(string ownerId, string gridId, string gridTypeName = "")
        {
            return (ownerId == "arr_auto_rat_ranch" && gridId == "arr_meat_0") ||
                (ownerId == "auto_fish_farm" && gridTypeName == "AutoFishFarm.FishFarmProductVault");
        }
        internal static bool Input(GameInventory grid) { string role = Role(grid); return role == "input" || role == "ingredients" || MouseTrap(grid) || MachineFeed.Identify(grid) != null; }
        internal static bool Output(GameInventory grid) { return Role(grid) == "output" || ExternalOutput(grid) || FermentationBin(grid); }
        internal static bool FermentationBin(GameInventory grid)
        { return grid?.GetParentItem()?.identifier == MachineFeed.Brewer && Role(grid) == "ferment"; }
        internal static bool FurnaceInput(GameInventory grid)
        {
            if (!Input(grid)) return false;
            GameItem owner = grid.GetParentItem();
            return owner != null && owner.identifier == "furnace";
        }
        internal static bool PrinterInput(GameInventory grid)
        {
            if (!Input(grid)) return false;
            GameItem owner = grid.GetParentItem();
            return owner != null && owner.IsTag(MachinePrinter.PRINTER_TAG);
        }
        internal static GameItem PrinterChip(GameInventory grid)
        {
            if (!PrinterInput(grid)) return null;
            GameItem owner = grid.GetParentItem();
            var row = owner == null || owner.contentWindow == null ? null : owner.contentWindow.childElement as MachineryPanelRow;
            if (row == null) return null;
            foreach (var panel in row.Panels)
            {
                if (panel.role != "chip") continue;
                var stores = new List<GraphNodeStorage>(); panel.CollectStorage(stores);
                foreach (var store in stores)
                {
                    var slot = store as GameSlotInventory;
                    if (slot != null) return slot.childItem;
                }
            }
            return null;
        }
        internal static PrinterConfig ReadPrinter(GameInventory grid)
        {
            string key = Storage.Key(grid);
            if (key == null) return new PrinterConfig();
            return PrinterConfig.Parse(ModHelper.GetModData(Core.Id, "printer:" + key, null));
        }
        internal static void SavePrinter(GameInventory grid, PrinterConfig config)
        {
            string key = Storage.Key(grid);
            if (key != null && config != null) Storage.SaveSetting("printer:" + key, config.Serialize());
        }
        internal static string ActiveRecipeId(GameItem chip)
        {
            if (chip == null) return "";
            return (ProgrammableChipHelper.IsProgrammableChip(chip)
                ? ProgrammableChipHelper.GetActiveId(chip) : chip.identifier) ?? "";
        }
        internal static List<PrinterIngredient> ExtractPrinterRecipe(GameItem chip, out string recipeKey)
        {
            recipeKey = ActiveRecipeId(chip);
            var result = new List<PrinterIngredient>();
            // A programmable chip can retain copied ingredient tags after deselection.
            if (string.IsNullOrWhiteSpace(recipeKey)) return result;
            var required = MachineProgressHelper.GetAdditionalRequiredItems(chip);
            if (required != null)
            {
                var byId = new Dictionary<string, PrinterIngredient>();
                for (int i = 0; i < required.Count; i++)
                {
                    string id = required[i].Item1;
                    int count = required[i].Item2;
                    if (string.IsNullOrEmpty(id) || count <= 0) continue;
                    PrinterIngredient ing;
                    if (!byId.TryGetValue(id, out ing))
                    {
                        ing = new PrinterIngredient
                        {
                            ItemId = id,
                            BaseCount = 0,
                            CountedInUses = MachineProgressHelper.IsRequiredItemCountedInUses(chip, id)
                        };
                        byId[id] = ing;
                        result.Add(ing);
                    }
                    ing.BaseCount += count;
                }
            }
            return result;
        }
        internal static void ConfigureTargets(List<RouteTarget> targets)
        {
            if (targets == null) return;
            foreach (RouteTarget target in targets)
            {
                var grid = target.Native as GameInventory;
                target.Furnace = FurnaceInput(grid);
                target.MouseTrap = MouseTrap(grid);
                target.Printer = PrinterInput(grid);
                if (target.Printer)
                {
                    target.PrinterSpec = ReadPrinter(grid);
                    string rKey;
                    target.PrinterRecipe = ExtractPrinterRecipe(PrinterChip(grid), out rKey);
                    target.PrinterRecipeKey = rKey;
                    RouteTarget bound = target;
                    target.PrinterPrepareItem = PrepareSingleItem;
                    target.PrinterExistingMaterial = (matId, uses) => CountMaterialUnits(bound.Native as GameInventory, matId, uses, null);
                    target.PrinterExistingIngots = () => CountIngotPurities(bound.Native as GameInventory, null);
                    target.PrinterCanFitBatch = picks => new PreviewSpace(new RouteReport { Preview = true }).CanFitBatch(bound, picks);
                }
            }
        }
        internal static void PrepareSingleItem(RouteItem item)
        {
            if (item == null || !string.IsNullOrEmpty(item.MaterialId)) return;
            var source = item.Native as NativeSource;
            GameItem g = source == null ? null : source.Item;
            if (g == null) return;
            MaterialCompactorHelper.Kind compacted = MaterialCompactorHelper.KindOfCompacted(g);
            if (compacted != null && !string.IsNullOrEmpty(compacted.materialId))
            {
                item.MaterialId = compacted.materialId;
                item.IsCompacted = true;
                item.MaterialUnits = System.Math.Max(0, MaterialCompactorHelper.GetCount(g));
            }
            else
            {
                item.MaterialId = g.identifier ?? "";
                item.IsCompacted = false;
                item.MaterialUnits = 1;
            }
            if (g.IsTag("USE_COUNT_ITEM_TAG"))
                item.UsesRemaining = System.Math.Max(0, g.ReadTagInt("CURRENT_USE_COUNT_INT"));
            if (item.MaterialId == IngotPurityPolicy.MetalIngotId && g.IsTag("INGOT_PURITY_TAG"))
            {
                item.IngotPurity = g.GetTagReadonly("INGOT_PURITY_TAG").GetString() ?? "";
                ItemFeature feat = g.FindItemFeatureByID("INGOT_PURITY_TAG");
                item.IngotDiscovered = feat != null && feat.IsFeatureDiscovered();
            }
        }
        internal static int CountMaterialUnits(GameInventory grid, string materialId, bool countedInUses, System.Func<GameItem, int> removedUnits)
        {
            if (grid == null || string.IsNullOrEmpty(materialId)) return 0;
            int total = 0;
            foreach (GameItem item in grid.childItems)
            {
                if (item == null || item.parentInventory != grid) continue;
                int removed = removedUnits == null ? 0 : removedUnits(item);
                int liveUnits = System.Math.Max(0, item.unitCount - removed);
                if (liveUnits <= 0) continue;
                if (countedInUses)
                {
                    if (item.identifier == materialId && item.IsTag("USE_COUNT_ITEM_TAG"))
                        total += System.Math.Max(0, item.ReadTagInt("CURRENT_USE_COUNT_INT"));
                }
                else if (item.identifier == materialId)
                {
                    total += liveUnits;
                }
                else
                {
                    MaterialCompactorHelper.Kind compacted = MaterialCompactorHelper.KindOfCompacted(item);
                    if (compacted != null && compacted.materialId == materialId)
                        total += MaterialCompactorHelper.GetCount(item);
                }
            }
            return total;
        }
        internal static Dictionary<string, int> CountIngotPurities(GameInventory grid, System.Func<GameItem, int> removedUnits)
        {
            var counts = new Dictionary<string, int>(System.StringComparer.Ordinal);
            if (grid == null) return counts;
            foreach (GameItem item in grid.childItems)
            {
                if (item == null || item.parentInventory != grid || item.identifier != IngotPurityPolicy.MetalIngotId) continue;
                int removed = removedUnits == null ? 0 : removedUnits(item);
                int liveUnits = System.Math.Max(0, item.unitCount - removed);
                if (liveUnits <= 0) continue;
                string purity = item.IsTag("INGOT_PURITY_TAG") ? (item.GetTagReadonly("INGOT_PURITY_TAG").GetString() ?? "") : "";
                int cur;
                counts.TryGetValue(purity, out cur);
                counts[purity] = cur + liveUnits;
            }
            return counts;
        }
        internal static string Label(string role)
        {
            switch (role) { case "input": return Loc.Get("machine_input"); case "ingredients": return Loc.Get("machine_ingredients"); case "output": return Loc.Get("machine_output"); case "module": return Loc.Get("machine_module"); case "power": return Loc.Get("machine_power"); case "trap": return Loc.Get("machine_trap"); default: return ""; }
        }
    }
}
