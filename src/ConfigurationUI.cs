using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SmartStash
{
    internal sealed class InventoryEntry
    {
        internal GameInventory Grid;
        internal string Key;
        internal Rule Rule;
        internal AreaAccess Access = new AreaAccess();
        internal string Name { get { return Grid == null ? Rule.DisplayName : Storage.Display(Grid, Rule); } }
    }
    internal static class Editor
    {
        private static CustomUIWindow window;
        private static RectTransform host;
        private static CustomUIElement status;
        private static List<InventoryEntry> entries;
        private static InventoryEntry selected;
        private static string view;
        private static bool moreTypes, picking, tooltipDisabled, smoke, renderPending;
        private static FilterNode pickGroup;
        private static bool pickProtected;
        private static int pickFrame;
        private static EmporiumEntry owner;
        private static PlayerStore save;
        private static bool wasStore;
        private static readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>();
        internal static bool Picking { get { return picking; } }
        internal static bool IsOpen { get { return window != null && window.IsAlive && window.IsVisible; } }
        private static readonly Color Muted = new Color(.64f, .70f, .68f, 1f);
        private static readonly Color Accent = new Color(.72f, .90f, .72f, 1f);

        internal static void Open(GameInventory target)
        {
            if (!Core.Enabled || CustomUIManager.Instance == null || EmporiumEntry.Instance == null || PlayerStore.Instance == null) return;
            if (Runner.Busy) { Notice(Loc.Get("busy")); return; }
            Close(); Storage.Migrate(); Settings.LoadStock();
            owner = EmporiumEntry.Instance; save = PlayerStore.Instance; wasStore = Storage.InStore;
            var grids = Storage.Collect(); if (target != null && !grids.Contains(target)) grids.Add(target);
            entries = grids.Where(g => Storage.Key(g) != null).GroupBy(Storage.Key).Select(g => g.First())
                .Select(g => new InventoryEntry { Grid = g, Key = Storage.Key(g), Rule = Storage.Read(g), Access = Storage.Access(g) }).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
            selected = entries.FirstOrDefault(e => e.Grid == target);
            view = selected == null ? "areas" : "area";
            BuildWindow();
        }
        private static void BuildWindow()
        {
            var b = CustomUIManager.Instance.CreateWindow(Core.Id + ".areas", Loc.Get("area_title"), CustomUIManager.LAYER_OVERLAY, null, CustomUIManager.Style.Machinery);
            window = b.GetWindow();
            b.SetSize(900, 730).Center().SetDraggable(true).SetCloseOnEscape(true).OnClose(Clear);
            b.BeginScrollFlexible(0).BeginColumn(10, TextAnchor.UpperLeft); host = b.CurrentContainer; b.End().End();
            b.AddLabel(Loc.Get("status_help", Settings.ConfigKey, Settings.StashKey), "status"); status = b.Last; status.SetTextColor(Muted);
            b.BeginRow(10, TextAnchor.MiddleCenter);
            b.AddButton(Loc.Get("sort_all"), () => { if (!smoke) Runner.Start(); }); ButtonStyle(b.Last, 220, 38);
            b.AddButton(Loc.Get("done"), Close); ButtonStyle(b.Last, 160, 38); b.End();
            b.Show(); Render();
        }
        private static void Render()
        {
            if (!IsOpen || host == null) return;
            CustomUIBuilder.ClearContainer(host);
            var b = new CustomUIBuilder(CustomUIManager.Instance, window, host);
            if (view == "protect") Protection(b);
            else if (view == "result") Results(b);
            else if (view == "area" && selected != null) Area(b);
            else Areas(b);
            foreach (var label in host.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true))
                if (label.fontSize < 16) label.fontSize = 16;
            CustomUIBuilder.RebuildLayout(host);
        }
        private static void ButtonStyle(CustomUIElement element, float width, float height)
        {
            element.SetPreferredSize(width, height);
            if (element.text != null) element.text.fontSize = 19;
            element.SetTextColor(new Color(.92f, .92f, .86f, 1f));
            if (element.image != null) element.SetImageColor(new Color(.24f, .28f, .27f, 1f));
        }
        private static void Persist()
        {
            if (!IsOpen || selected == null) return;
            if (!smoke) Storage.Save(selected.Grid, selected.Rule);
            status.SetText(Loc.Get("saved_area", selected.Name, Purpose(selected)));
        }
        private static void Areas(CustomUIBuilder b)
        {
            b.AddHeader(Loc.Get("areas_header"));
            b.AddLabel(Loc.Get("areas_help")); b.Last.SetTextColor(Muted);
            b.BeginGrid(3, 260, 102, 10);
            foreach (var entry in entries.Where(e => e.Access.Insert || e.Access.Remove)) AreaCard(b, entry);
            b.End();
            var others = entries.Where(e => !e.Access.Insert && !e.Access.Remove).ToList();
            if (others.Count > 0)
            {
                b.AddHeader(Loc.Get("inactive_areas"));
                b.BeginGrid(3, 260, 86, 10); foreach (var entry in others) AreaCard(b, entry); b.End();
            }
            b.BeginRow(12, TextAnchor.MiddleLeft);
            b.AddButton(Loc.Get("protect"), () => { StopPick(); view = "protect"; Render(); });
            b.AddButton(Loc.Get("last_result"), () => { view = "result"; Render(); }); b.End();
        }
        private static void AreaCard(CustomUIBuilder b, InventoryEntry entry)
        {
            string purpose = Purpose(entry);
            b.AddButton(entry.Name + "\n" + entry.Access.Label + (entry.Access.Insert ? "\n" + purpose : ""), () => { selected = entry; moreTypes = false; view = "area"; Render(); });
            b.Last.SetTextColor(entry.Access.Insert || entry.Access.Remove ? Accent : Muted);
        }
        private static string Purpose(InventoryEntry entry)
        {
            if (!smoke && entry.Grid != null && Vending.Machine(entry.Grid) != null)
                return WithCategoryLimit(entry, Loc.Get("vending_purpose", Loc.Get(entry.Access.Insert ? "restock_yield" : "restock_paused")));
            if (!entry.Access.Insert) return entry.Access.Label;
            if (!smoke && entry.Grid != null)
            {
                if (Fridge.Smart(entry.Grid)) return WithCategoryLimit(entry, Loc.Get("fridge_purpose", Fridge.Name(Fridge.Zone(entry.Grid))));
                if (MachineAreas.MouseTrap(entry.Grid)) return entry.Rule.Input ? AreaFilters.Purpose(entry.Rule, TypeName) : Loc.Get("mousetrap_purpose");
                if (MachineAreas.Input(entry.Grid)) return Loc.Get("processing_purpose", entry.Rule.Input ? AreaFilters.Purpose(entry.Rule, TypeName) : Loc.Get("processing_default"));
            }
            return AreaFilters.Purpose(entry.Rule, TypeName);
        }
        private static string WithCategoryLimit(InventoryEntry entry, string purpose)
        {
            return entry.Rule.Input ? Loc.Get("limited_purpose", purpose) : purpose;
        }
        private static void Area(CustomUIBuilder b)
        {
            InventoryEntry entry = selected;
            Rule rule = entry.Rule;
            b.BeginRow(10, TextAnchor.MiddleLeft).AddButton(Loc.Get("all_areas"), () => { StopPick(); view = "areas"; Render(); }); ButtonStyle(b.Last, 160, 34);
            b.AddHeader(entry.Name); b.End();
            bool fridge = !smoke && Fridge.Zone(entry.Grid) != ColdZone.None;
            bool machine = !smoke && entry.Grid != null && Vending.Machine(entry.Grid) != null;
            bool processing = !smoke && entry.Grid != null && MachineAreas.Input(entry.Grid);
            bool mouseTrap = !smoke && entry.Grid != null && MachineAreas.MouseTrap(entry.Grid);
            if (!smoke && Storage.OpenedSupplyCrate(entry.Grid)) b.AddLabel(Loc.Get("crate_help"));
            if (fridge) b.AddLabel(Loc.Get("fridge_help"));
            if (mouseTrap) b.AddLabel(Loc.Get("mousetrap_help"));
            b.BeginRow(20, TextAnchor.MiddleLeft);
            b.AddToggle(machine ? Loc.Get("put_in_restock") : fridge || processing ? Loc.Get("put_in_refill") : Loc.Get("put_in"), entry.Access.Insert, on => { StopPick(); entry.Access.Insert = on; PersistAccess(); });
            bool removeSupported = smoke || Storage.RemoveSupported(entry.Grid);
            b.AddToggle(removeSupported ? (fridge ? Loc.Get("take_out_finished") : mouseTrap ? Loc.Get("take_out_caught") : Loc.Get("take_out")) : Loc.Get("take_out_unavailable"), removeSupported && entry.Access.Remove, on => { StopPick(); entry.Access.Remove = on; PersistAccess(); });
            if (!removeSupported) b.Last.SetInteractable(false);
            b.End();
            b.AddLabel(Loc.Get("current_purpose", Purpose(entry))); b.Last.SetTextColor(Accent);
            var last = Runner.Report;
            if (!smoke && last != null && last.Complete && last.Save == save && last.Scene == owner && last.InStore == Storage.InStore)
            { b.AddLabel(Loc.Get("area_last_run", Runner.AreaStatus(last, entry.Key))); b.Last.SetTextColor(Muted); }
            if (!entry.Access.Insert && !machine)
            {
                b.AddLabel(Loc.Get("put_in_off")); b.Last.SetTextColor(Muted);
                if (entry.Access.Remove) b.AddLabel(!smoke && Fridge.Smart(entry.Grid) ? Loc.Get("fridge_take_only") : Loc.Get("take_only"));
                return;
            }
            ColdZone zone = !smoke && entry.Grid != null ? Fridge.Zone(entry.Grid) : ColdZone.None;
            bool special = machine || processing || zone != ColdZone.None;
            b.BeginRow(14, TextAnchor.UpperLeft);
            b.BeginPanel(526, -1, TextAnchor.UpperLeft, 12, 10, "purpose");
            if (machine) VendingOptions(b);
            if (zone != ColdZone.None) FridgeOptions(b, zone);
            if (processing)
            {
                if (!smoke && MachineAreas.PrinterInput(entry.Grid)) PrinterUI.Options(b, entry, status, Render);
                else if (mouseTrap)
                {
                    b.AddHeader(Loc.Get("mousetrap_title"));
                    b.AddLabel(Loc.Get("mousetrap_detail"));
                    b.AddLabel(Loc.Get("mousetrap_sources")); b.Last.SetTextColor(Muted);
                }
                else
                {
                    b.AddHeader(Loc.Get("processing_title"));
                    b.AddLabel(Loc.Get("processing_help"));
                    b.AddLabel(Loc.Get("processing_sources")); b.Last.SetTextColor(Muted);
                }
            }
            if (special)
            {
                b.AddButton(rule.Input ? Loc.Get("category_clear_limits") : Loc.Get("category_limit"), () =>
                {
                    if (!rule.Input) rule.Receive = new FilterNode();
                    rule.Input = !rule.Input; rule.Output = false; Persist(); Render();
                }); ButtonStyle(b.Last, 440, 34);
            }
            if (!special || rule.Input)
            {
            b.AddHeader(machine ? Loc.Get("sell_categories") : Loc.Get("accept_categories"));
            b.AddLabel(Loc.Get("category_help")); b.Last.SetTextColor(Muted);
            b.BeginGrid(3, 160, 72, 8);
            foreach (var category in CategoryGroups.All) CategoryTile(b, category);
            b.End();
            b.BeginRow(8, TextAnchor.MiddleLeft);
            b.AddButton(moreTypes ? Loc.Get("tags_hide") : Loc.Get("tags_show"), () => { moreTypes = !moreTypes; Render(); }); ButtonStyle(b.Last, 150, 32);
            if (!special)
            {
                b.AddButton(Loc.Get("misc"), () => { AreaFilters.SetPurpose(rule, "*"); Persist(); Render(); }); ButtonStyle(b.Last, 150, 32);
                b.AddButton(Loc.Get("purpose_clear"), () => { rule.Input = false; rule.Output = false; if (!smoke && Storage.Fallback == entry.Key) Storage.Fallback = ""; Persist(); Render(); }); ButtonStyle(b.Last, 150, 32);
            }
            b.End();
            if (moreTypes)
            {
                foreach (var category in CategoryGroups.All)
                {
                    b.AddHeader(Loc.Get("category_count", category.Name, CategoryGroups.Count(rule, category), category.Tags.Length));
                    b.BeginGrid(3, 160, 46, 7);
                    foreach (string tag in category.Tags) PurposeTile(b, tag, TypeName(tag));
                    b.End();
                }
                var grouped = new HashSet<string>(CategoryGroups.All.SelectMany(c => c.Tags));
                b.AddHeader(Loc.Get("other_tags"));
                b.BeginGrid(3, 160, 46, 7);
                foreach (string type in TypeHelper.ALL_TYPES_LIST.Concat(new[] { "PAWN_TICKET_ID" }).Distinct().Where(t => !grouped.Contains(t)).OrderBy(TypeName, StringComparer.Ordinal)) PurposeTile(b, type, TypeName(type));
                b.End();
            }
            FilterNode receive = AreaFilters.Simple(rule.Positive);
            if (receive != null) rule.Receive = receive;
            if (rule.Input && receive == null)
            {
                b.AddLabel(Loc.Get("custom_preserved")); b.Last.SetTextColor(Muted);
            }
            else
            {
                b.AddButton(picking && !pickProtected && pickGroup == rule.Receive ? Loc.Get("pick_stop") : Loc.Get("pick_include"), () =>
                {
                    if (rule.Receive == null || AreaFilters.Simple(rule.Receive) == null) rule.Receive = new FilterNode();
                    else rule.Receive = AreaFilters.Simple(rule.Receive);
                    rule.Receive.Kind = "any";
                    rule.Input = true; rule.Output = false; TogglePick(rule.Receive, false);
                });
                ButtonStyle(b.Last, 440, 34);
                if (receive != null) ItemList(b, receive, rule.Receive, false);
            }
            }
            b.End();
            b.BeginPanel(270, -1, TextAnchor.UpperLeft, 12, 10, "exclude");
            b.AddHeader(machine ? Loc.Get("exclude_sell") : Loc.Get("exclude_title"));
            b.AddLabel(Loc.Get("exclude_help")); b.Last.SetTextColor(Muted);
            FilterNode reject = AreaFilters.Simple(rule.Negative);
            if (reject != null && reject.Kind == "all" && reject.Children.Count == 0) reject = null;
            if (reject == null)
            {
                b.AddLabel(Loc.Get("exclude_custom"));
                b.AddButton(Loc.Get("exclude_replace"), () => { rule.Reject = new FilterNode(); Persist(); Render(); });
            }
            else
            {
                rule.Reject = reject;
                b.AddButton(picking && pickGroup == rule.Reject ? Loc.Get("pick_stop") : Loc.Get("pick_exclude"), () => TogglePick(rule.Reject, false));
                ButtonStyle(b.Last, 230, 36);
                ItemList(b, reject, rule.Reject, true);
                b.AddButton(Loc.Get("exclude_categories"), () => { view = "exclude-types"; ExclusionTypes(); });
                ButtonStyle(b.Last, 230, 32);
            }
            b.End().End();
            b.AddLabel(Loc.Get("routing_help")); b.Last.SetTextColor(Muted);
        }
        private static void PersistAccess()
        {
            if (!IsOpen || selected == null) return;
            try
            {
                if (!smoke) { Storage.SaveAccess(selected.Grid, selected.Access); selected.Access = Storage.Access(selected.Grid); }
                status.SetText(Loc.Get("saved_area", selected.Name, selected.Access.Label));
            }
            catch (Exception e)
            {
                if (!smoke) selected.Access = Storage.Access(selected.Grid);
                status.SetText(Loc.Get("access_failed", e.Message)); Core.Warn("Could not save transfer settings: " + e);
            }
            // Let the native toggle finish its event before replacing its UI hierarchy.
            renderPending = true;
        }
        private static void FridgeOptions(CustomUIBuilder b, ColdZone zone)
        {
            b.AddHeader(Loc.Get("fridge_header", Fridge.Name(zone)));
            b.AddLabel(zone == ColdZone.Chill ? Loc.Get("fridge_chill_help") : Loc.Get("fridge_freeze_help"));
            b.AddLabel(Loc.Get("fridge_bonus_help")); b.Last.SetTextColor(Muted);
            b.AddToggle(Loc.Get("fridge_bonus_toggle"), Fridge.Smart(selected.Grid), on => { Fridge.SetSmart(selected.Grid, on); Persist(); Render(); });
            if (!Fridge.Smart(selected.Grid)) b.AddLabel(Loc.Get("fridge_manual"));
            b.AddLabel(selected.Access.Remove ? Loc.Get("fridge_both") : Loc.Get("fridge_put_only")); b.Last.SetTextColor(Muted);
        }
        private static void VendingOptions(CustomUIBuilder b)
        {
            b.AddHeader(Loc.Get("restock_title"));
            if (!selected.Access.Insert) { b.AddLabel(Loc.Get("restock_area_off")); b.Last.SetTextColor(Muted); }
            b.AddLabel(Settings.VendingEnabled ? Loc.Get("restock_detail") : Loc.Get("restock_off"));
            var stock = Settings.StockSnapshot();
            StockSlider(b, Loc.Get("restock_low"), stock.LowCap, 9, (s, v) => s.LowCap = v);
            StockSlider(b, Loc.Get("restock_high"), stock.HighCap, 9, (s, v) => s.HighCap = v);
            StockSlider(b, Loc.Get("restock_min"), (int)stock.Minimum, 500, (s, v) => s.Minimum = v);
            StockSlider(b, Loc.Get("restock_relative"), (int)stock.Relative, 100, (s, v) => s.Relative = v);
        }
        private static void StockSlider(CustomUIBuilder b, string name, int value, int max, Action<StockOptions, int> update)
        {
            b.AddLabel(Loc.Get("slider_value", name, value)); var label = b.Last;
            b.AddSlider(0, max, value, v =>
            {
                int number = Mathf.RoundToInt(v); var stock = Settings.StockSnapshot(); update(stock, number); Settings.SaveStock(stock);
                label.SetText(Loc.Get("slider_value", name, number)); status.SetText(Loc.Get("restock_saved"));
            }, true); b.Last.SetPreferredSize(460, 28);
        }
        private static void CategoryTile(CustomUIBuilder b, CategoryGroup category)
        {
            int count = CategoryGroups.Count(selected.Rule, category);
            bool full = count == category.Tags.Length;
            b.AddButton(Loc.Get("category_tile", full ? "✓ " + category.Name : count > 0 ? Loc.Get("category_partial", category.Name) : category.Name, count, category.Tags.Length), () =>
            {
                CategoryGroups.Toggle(selected.Rule, category);
                if (!smoke && Storage.Fallback == selected.Key) Storage.Fallback = "";
                Persist(); Render();
            });
            SelectionStyle(b.Last, full, count > 0 && !full);
        }
        private static void PurposeTile(CustomUIBuilder b, string type, string name)
        {
            var simple = AreaFilters.Simple(selected.Rule.Positive);
            bool on = selected.Rule.Input && simple != null && simple.Children.Any(c => c.Kind == "type" && c.Value == type);
            b.AddButton((on ? "✓  " : "") + name, () => { AreaFilters.ToggleType(selected.Rule, type); if (!smoke && Storage.Fallback == selected.Key) Storage.Fallback = ""; Persist(); Render(); });
            SelectionStyle(b.Last, on, false);
        }
        private static void SelectionStyle(CustomUIElement element, bool full, bool partial)
        {
            if (element.text != null) element.text.fontSize = 20;
            element.SetTextColor(full ? Accent : partial ? new Color(.96f, .82f, .52f, 1f) : new Color(.88f, .88f, .84f, 1f));
            if (element.image != null) element.SetImageColor(full ? new Color(.25f, .38f, .27f, 1f) : partial ? new Color(.35f, .30f, .19f, 1f) : new Color(.18f, .22f, .21f, 1f));
        }
        private static void ExclusionTypes()
        {
            if (!IsOpen) return;
            CustomUIBuilder.ClearContainer(host); var b = new CustomUIBuilder(CustomUIManager.Instance, window, host);
            b.AddButton(Loc.Get("back_to_area"), () => { view = "area"; Render(); });
            b.AddHeader(Loc.Get("excluded_categories"));
            b.BeginGrid(4, 190, 38, 6);
            foreach (string type in TypeHelper.ALL_TYPES_LIST.Concat(new[] { "PAWN_TICKET_ID" }).Distinct().OrderBy(TypeName, StringComparer.Ordinal))
            {
                string t = type; var group = selected.Rule.Reject;
                bool on = group.Children.Any(c => c.Kind == "type" && c.Value == t);
                b.AddToggle(TypeName(t), on, v =>
                {
                    group.Children.RemoveAll(c => c.Kind == "type" && c.Value == t);
                    if (v) group.Children.Add(new FilterNode { Kind = "type", Value = t }); Persist();
                });
            }
            b.End(); CustomUIBuilder.RebuildLayout(host);
        }
        private static void ItemList(CustomUIBuilder b, FilterNode simple, FilterNode ownerNode, bool exclude)
        {
            var leaves = simple.Children.Where(c => c.Kind != "type" || exclude).ToList();
            if (leaves.Count == 0) { if (exclude) b.AddLabel(Loc.Get("no_exclusions")); return; }
            b.BeginGrid(exclude ? 1 : 2, exclude ? 210 : 230, 114, 7);
            foreach (var node in leaves)
            {
                FilterNode leaf = node;
                string text = leaf.Kind == "item" ? ItemName(leaf.Value) : leaf.Kind == "type" ? TypeName(leaf.Value) : leaf.Kind == "name" ? leaf.Value : Loc.Get("filter_description", leaf.Value);
                Action remove = () =>
                {
                    FilterNode root = exclude ? selected.Rule.Reject : selected.Rule.Receive;
                    root.Children.RemoveAll(c => c.Serialize() == leaf.Serialize()); Persist(); Render();
                };
                var namedItem = leaf.Kind == "name" && owner != null ? owner.GetAllItems().FirstOrDefault(i => i.GetDisplayName(false) == leaf.Value) : null;
                Sprite icon = leaf.Kind == "item" ? Icon(leaf.Value) : namedItem != null ? Icon(namedItem.identifier) : null;
                if (icon != null) MachineStorageCoordinator.AddChip(b, icon, text, Loc.Get("remove"), remove);
                else b.AddButton(text + "\n× " + Loc.Get("remove"), remove);
            }
            b.End();
        }
        private static string TypeName(string type)
        { if (type == "PAWN_TICKET_ID") return Loc.Get("pawned"); string n = TypeHelper.GetTypeDisplayName(type); return string.IsNullOrEmpty(n) || n.StartsWith("type_", StringComparison.Ordinal) ? type : n; }
        private static string ItemName(string id)
        {
            if (smoke) return Loc.Get(id == "battery" ? "sample_battery" : "sample_tape");
            var current = owner == null ? null : owner.GetAllItems().FirstOrDefault(i => i.identifier == id);
            return current == null ? Storage.ItemLabel(id) : current.GetDisplayName(false) ?? id;
        }
        private static Sprite Icon(string id)
        {
            Sprite icon; if (icons.TryGetValue(id, out icon)) return icon;
            if (owner == null) return null;
            GameItem item = owner.GetAllItems().FirstOrDefault(i => i.identifier == id);
            if (item == null) return null;
            if (item.useSpriteFromMod)
            { foreach (var mod in ModLoader.Mods) if (mod.Sprites != null && mod.Sprites.TryGetValue(item.spritePath, out icon) && icon != null) break; }
            else icon = RenderHandler.LoadFromAtlas(item.spriteAtlasPath, item.spritePath);
            if (icon != null) icons[id] = icon; return icon;
        }
        private static void Protection(CustomUIBuilder b)
        {
            b.AddButton(Loc.Get("all_areas"), () => { StopPick(); view = "areas"; Render(); });
            b.AddHeader(Loc.Get("protect_title"));
            b.AddLabel(Loc.Get("protect_help"));
            b.AddButton(picking ? Loc.Get("pick_stop") : Loc.Get("pick_protect"), () => TogglePick(null, true));
            if (smoke) return;
            foreach (string id in Storage.ProtectedIds())
            {
                string key = id;
                b.AddButton(Loc.Get("remove_named", ItemName(id)), () => { var list = Storage.ProtectedIds(); list.Remove(key); Storage.SaveProtected(list); Render(); });
            }
        }
        private static void Results(CustomUIBuilder b)
        {
            b.AddButton(Loc.Get("all_areas"), () => { view = "areas"; Render(); }); b.AddHeader(Loc.Get("last_result"));
            var report = Runner.Report;
            if (report == null || !report.Complete) { b.AddLabel(Loc.Get("result_help")); return; }
            b.AddLabel(report.Summary);
            foreach (var group in report.Receipts.Where(r => r.Moved > 0).GroupBy(r => r.Target.Name))
                b.AddLabel(Loc.Get("result_dest", group.Key, group.Sum(r => r.Moved)));
        }
        private static void TogglePick(FilterNode group, bool protection)
        {
            if (smoke) return;
            if (picking) { StopPick(); Render(); return; }
            picking = true; pickProtected = protection; pickGroup = group; pickFrame = Time.frameCount;
            window.closeOnEscape = false;
            if (ItemTooltipHandler.current != null) { ItemTooltipHandler.current.Disable(); tooltipDisabled = true; }
            Render();
        }
        internal static void StopPick()
        {
            picking = false; pickGroup = null; pickProtected = false;
            if (tooltipDisabled && ItemTooltipHandler.current != null) ItemTooltipHandler.current.Enable();
            tooltipDisabled = false; if (window != null) window.closeOnEscape = true;
        }
        internal static void Tick()
        {
            if (window == null) return;
            if (!IsOpen || (!smoke && (owner != EmporiumEntry.Instance || save != PlayerStore.Instance || wasStore != Storage.InStore))) { Close(); return; }
            if (renderPending) { renderPending = false; Render(); }
            if (smoke) return;
            if (!picking) return;
            if (Input.GetKeyDown(KeyCode.Escape) || KeyBindHelper.GetKeyDown("secondary_click")) { StopPick(); Render(); return; }
            if (ItemTooltipHandler.current != null) ItemTooltipHandler.current.Disable();
            if (Time.frameCount <= pickFrame || (StoreUIManager.Instance != null && StoreUIManager.Instance.hoveringStoreUI)) return;
            var hit = RenderHandler.RaycastElement<GameItem>(Input.mousePosition, null);
            bool valid = hit != null && !string.IsNullOrEmpty(hit.identifier) && GeneralHelper.IsItemEffectivelyOwned(hit) && (hit.contentWindow == null || !hit.contentWindow.isLocked);
            status.SetText(valid ? Loc.Get("pick_item", hit.GetDisplayName(false)) : Loc.Get("pick_help"));
            if (!valid || !Input.GetMouseButtonDown(0)) return;
            Storage.RememberItem(hit);
            if (pickProtected) { var list = Storage.ProtectedIds(); if (!list.Contains(hit.identifier)) list.Add(hit.identifier); Storage.SaveProtected(list); }
            else if (pickGroup != null)
            {
                if (pickGroup.AddItem(hit.identifier)) Persist();
            }
            Render();
        }
        internal static void ReportChanged() { if (IsOpen && view == "result") Render(); }
        internal static void Close() { StopPick(); var old = window; Clear(); if (old != null && old.IsAlive) old.Close(); }
        private static void Clear() { StopPick(); window = null; host = null; status = null; entries = null; selected = null; owner = null; save = null; smoke = false; renderPending = false; icons.Clear(); }
        internal static void Notice(string text)
        { Core.Warn(text); if (CustomUIManager.Instance != null) CustomUIManager.Window(Core.Id + ".notice", Loc.Get("title"), CustomUIManager.LAYER_OVERLAY).SetSize(620, 240).Center().AddLabel(text).AddCloseButton(null, "close").Show(); }
#if UI_SMOKE
        internal static void SmokePreview()
        {
            if (CustomUIManager.Instance == null) return; Close(); smoke = true;
            var rule = new Rule { Input = true, DisplayName = Loc.Get("sample_box") }; AreaFilters.SetPurpose(rule, "HOUSEHOLD_GOOD");
            rule.Reject = new FilterNode { Children = new List<FilterNode> { new FilterNode { Kind = "item", Value = "battery" }, new FilterNode { Kind = "item", Value = "tape" } } };
            selected = new InventoryEntry { Key = "smoke", Rule = rule, Access = new AreaAccess { Insert = true } };
            entries = new List<InventoryEntry> { selected }; view = "area"; BuildWindow();
        }
#endif
    }
}
