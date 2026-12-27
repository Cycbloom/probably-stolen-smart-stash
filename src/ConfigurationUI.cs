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
        private static GameItem pendingPick;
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
            entries = grids.GroupBy(Storage.Key).Where(group => group.Key != null).Select(group =>
            {
                var grid = group.First();
                return new InventoryEntry { Grid = grid, Key = group.Key, Rule = Storage.Read(grid, group.Key, false),
                    Access = Storage.Access(grid, group.Key) };
            }).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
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
            b.AddLabel(Loc.Get("status_help", Settings.ConfigKeyName, Settings.StashKeyName), "status"); status = b.Last; status.SetTextColor(Muted);
            b.BeginRow(10, TextAnchor.MiddleCenter);
            b.AddButton(Loc.Get("sort_all"), () => { if (!smoke) Runner.Start(); }); ButtonStyle(b.Last, 220, 38);
            var counter = entries.FirstOrDefault(e => Storage.IsSalesCounter(e.Grid));
            if (counter != null)
            {
                b.AddButton(Loc.Get("counter_key"), () => OpenArea(counter)); ButtonStyle(b.Last, 200, 38);
            }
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
            else if (view == "counter-exclusions") CounterExclusions(b);
            else if (view == "area" && selected != null) Area(b);
            else Areas(b);
            foreach (var label in host.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true))
                if (label.fontSize < 16) label.fontSize = 16;
            CustomUIBuilder.RebuildLayout(host);
        }
        private static void CounterOptions(CustomUIBuilder b)
        {
            b.AddHeader(Loc.Get("counter_key"));
            b.AddLabel(Loc.Get("counter_key_help", Settings.CounterKeyName));
            if (smoke) return;

            long total = PlayerStore.Instance.secData?.GetTotalCrimeValue() ?? 0;
            b.AddLabel(Loc.Get("counter_crime_current", total));
            string marketSummary = MarketEvents.FormatSummary(MarketEvents.ActiveTagSummary(), TypeName, Loc.Get("counter_market_none"));
            b.AddLabel(Loc.Get("counter_market_today", marketSummary)); b.Last.SetTextColor(Accent);
            b.AddLabel(Loc.Get("counter_player_discount")); b.Last.SetTextColor(Muted);
            b.AddToggle(Loc.Get("counter_cigarette_labels"), Settings.CounterCigaretteLabels, on => Settings.CounterCigaretteLabels = on);
            CounterLimitFields.Add(b, Settings.CounterMarketDownKey, message => status?.SetText(message));
            CounterLimitFields.Add(b, Settings.CounterMarketDownThresholdKey, message => status?.SetText(message));
            CounterLimitFields.Add(b, Settings.CounterPreferMarkupKey, message => status?.SetText(message));
            CounterLimitFields.Add(b, Settings.CounterCrimeKey, message => status?.SetText(message));
            CounterLimitFields.Add(b, Settings.CounterRoundDownAutoKey, message => status?.SetText(message));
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
            b.AddButton(entry.Name + "\n" + AccessLabel(entry) + (entry.Access.Insert ? "\n" + purpose : ""), () => OpenArea(entry));
            b.Last.SetTextColor(entry.Access.Insert || entry.Access.Remove ? Accent : Muted);
        }
        private static void OpenArea(InventoryEntry entry)
        {
            StopPick(); selected = entry; moreTypes = false; view = "area"; Render();
        }
        private static string AccessLabel(InventoryEntry entry)
        {
            if (!Storage.IsSalesCounter(entry.Grid) || !entry.Access.Insert) return entry.Access.Label;
            string stock = Loc.Get("counter_allow_stock");
            return entry.Access.Remove ? stock + " · " + Loc.Get("take_out") : stock;
        }
        private static string Purpose(InventoryEntry entry)
        {
            if (Storage.IsSalesCounter(entry.Grid))
                return CounterStocking.HasSelection(entry.Rule) ? AreaFilters.Purpose(entry.Rule, TypeName) : Loc.Get("counter_by_demand");
            if (!smoke && entry.Grid != null && Vending.Machine(entry.Grid) != null)
                return WithCategoryLimit(entry, Loc.Get("vending_purpose", Loc.Get(entry.Access.Insert ? "restock_yield" : "restock_paused")));
            var feed = smoke ? null : MachineFeed.Identify(entry.Grid);
            if (feed != null && entry.Access.Insert) return feed.Title;
            if (!entry.Access.Insert) return entry.Access.Label;
            if (!smoke && entry.Grid != null)
            {
                if (Fridge.Smart(entry.Grid)) return WithCategoryLimit(entry, Loc.Get("fridge_purpose", Fridge.Name(Fridge.Zone(entry.Grid))));
                if (PackingMachine.Section(entry.Grid) == "storage")
                    return WithCategoryLimit(entry, Loc.Get("pack_input_purpose"));
                if (MachineAreas.MouseTrap(entry.Grid))
                    return entry.Rule.Input ? AreaFilters.Purpose(entry.Rule, TypeName) : Loc.Get("mousetrap_purpose");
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
            bool counter = Storage.IsSalesCounter(entry.Grid);
            bool fridge = !smoke && Fridge.Zone(entry.Grid) != ColdZone.None;
            bool machine = !smoke && entry.Grid != null && Vending.Machine(entry.Grid) != null;
            string packingSection = smoke ? "" : PackingMachine.Section(entry.Grid);
            bool packingInput = packingSection == "storage";
            bool packingOutput = packingSection == "output";
            bool processing = !smoke && entry.Grid != null && MachineAreas.Input(entry.Grid);
            bool mouseTrap = !smoke && entry.Grid != null && MachineAreas.MouseTrap(entry.Grid);
            if (!smoke && Storage.StoryBox(entry.Grid)) { b.AddLabel(Loc.Get("feed_story")); return; }
            var feed = smoke ? null : MachineFeed.Read(entry.Grid, entry.Key);
            bool fermentationBin = !smoke && MachineAreas.FermentationBin(entry.Grid);
            if (MachineFeed.PackView(entry.Grid)) b.AddLabel(Loc.Get("feed_view"));
            if (fermentationBin) b.AddLabel(Loc.Get("feed_finished"));
            else if (feed == null && !smoke && entry.Grid.GetParentItem()?.identifier == MachineFeed.Brewer)
            { b.AddLabel(Loc.Get("feed_sorted")); return; }
            if (!smoke && Storage.OpenedSupplyCrate(entry.Grid)) b.AddLabel(Loc.Get("crate_help", Settings.StashKeyName));
            if (fridge) b.AddLabel(Loc.Get("fridge_help"));
            if (mouseTrap) b.AddLabel(Loc.Get("mousetrap_help"));
            if (packingInput) b.AddLabel(Loc.Get("pack_input_help", Settings.StashKeyName));
            if (packingOutput) b.AddLabel(Loc.Get("pack_output_help", Settings.StashKeyName));
            b.BeginRow(20, TextAnchor.MiddleLeft);
            if (!packingOutput && !fermentationBin) b.AddToggle(mouseTrap ? Loc.Get("trap_activate") : counter ? Loc.Get("counter_allow_stock") : machine ? Loc.Get("put_in_restock") : fridge || processing || packingInput ? Loc.Get("put_in_refill") : Loc.Get("put_in"), entry.Access.Insert, on => { StopPick(); entry.Access.Insert = on; PersistAccess(); });
            bool removeSupported = smoke || Storage.RemoveSupported(entry.Grid);
            b.AddToggle(removeSupported ? (fridge ? Loc.Get("take_out_finished") : mouseTrap ? Loc.Get("take_out_caught") : Loc.Get("take_out")) : Loc.Get("take_out_unavailable"), removeSupported && entry.Access.Remove, on => { StopPick(); entry.Access.Remove = on; PersistAccess(); });
            if (!removeSupported) b.Last.SetInteractable(false);
            b.End();
            b.AddLabel(Loc.Get("current_purpose", Purpose(entry))); b.Last.SetTextColor(Accent);
            var last = Runner.Report;
            if (!smoke && last != null && last.Complete && last.Save == save && last.Scene == owner && last.InStore == Storage.InStore)
            { b.AddLabel(Loc.Get("area_last_run", Runner.AreaStatus(last, entry.Key))); b.Last.SetTextColor(Muted); }
            if (counter)
            {
                b.AddLabel(entry.Access.Insert ? Loc.Get("counter_area_help", Settings.CounterKeyName, Settings.StashKeyName) : Loc.Get("counter_stock_paused", Settings.CounterKeyName)); b.Last.SetTextColor(Muted);
            }
            if (packingOutput || fermentationBin) return;
            if (!entry.Access.Insert && !machine && !counter)
            {
                b.AddLabel(Loc.Get("put_in_off")); b.Last.SetTextColor(Muted);
                if (entry.Access.Remove) b.AddLabel(!smoke && Fridge.Smart(entry.Grid) ? Loc.Get("fridge_take_only") : Loc.Get("take_only"));
                return;
            }
            ColdZone zone = !smoke && entry.Grid != null ? Fridge.Zone(entry.Grid) : ColdZone.None;
            bool special = machine || processing || packingInput || zone != ColdZone.None;
            b.BeginRow(14, TextAnchor.UpperLeft);
            b.BeginPanel(526, -1, TextAnchor.UpperLeft, 12, 10, "purpose");
            if (machine) VendingOptions(b);
            if (zone != ColdZone.None) FridgeOptions(b, zone);
            if (feed != null)
            {
                b.AddHeader(feed.Title);
                if (feed.Options.Length > 1)
                {
                    foreach (string option in feed.Options)
                    {
                        b.AddToggle(Loc.Get(MachineFeed.Prefix + option), feed.Enabled(option), on =>
                        {
                            feed.Set(option, on);
                            feed.Save(entry.Key);
                            renderPending = true;
                        });
                    }
                }
                b.AddLabel(Loc.Get("processing_sources")); b.Last.SetTextColor(Muted);
                if (rule.Input)
                {
                    b.AddLabel(Loc.Get("feed_legacy", AreaFilters.Purpose(rule, TypeName)));
                    b.AddButton(Loc.Get("category_clear_limits"), () =>
                    { rule.Input = false; Persist(); Render(); });
                }
            }
            else if (processing)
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
            if (special && feed == null && (!mouseTrap || rule.Input))
            {
                b.AddButton(rule.Input ? Loc.Get("category_clear_limits") : Loc.Get("category_limit"), () =>
                {
                    if (!rule.Input) rule.Receive = new FilterNode();
                    rule.Input = !rule.Input; rule.Output = false; Persist(); Render();
                }); ButtonStyle(b.Last, 440, 34);
            }
            if (!mouseTrap && feed == null && (!special || rule.Input))
            {
            b.AddHeader(counter ? Loc.Get("counter_stock_categories") : machine ? Loc.Get("sell_categories") : Loc.Get("accept_categories"));
            b.AddLabel(Loc.Get(counter ? "counter_filter_help" : "category_help")); b.Last.SetTextColor(Muted);
            b.BeginGrid(3, 160, 72, 8);
            foreach (var category in CategoryGroups.All) CategoryTile(b, category);
            b.End();
            b.BeginRow(8, TextAnchor.MiddleLeft);
            b.AddButton(moreTypes ? Loc.Get("tags_hide") : Loc.Get("tags_show"), () => { moreTypes = !moreTypes; Render(); }); ButtonStyle(b.Last, 150, 32);
            if (!special && !counter)
            {
                b.AddButton(Loc.Get("misc"), () => { AreaFilters.SetPurpose(rule, "*"); Persist(); Render(); }); ButtonStyle(b.Last, 150, 32);
                b.AddButton(Loc.Get("purpose_clear"), () => { rule.Input = false; rule.Output = false; if (!smoke && Storage.Fallback == entry.Key) Storage.Fallback = ""; Persist(); Render(); }); ButtonStyle(b.Last, 150, 32);
            }
            if (counter && CounterStocking.HasSelection(rule))
            {
                b.AddButton(Loc.Get("counter_clear_selection"), () =>
                {
                    StopPick(); rule.Receive = new FilterNode(); rule.Input = false; rule.Output = false;
                    Persist(); Render();
                }); ButtonStyle(b.Last, 200, 32);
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
                b.AddHeader(Loc.Get("other_tags"));
                b.BeginGrid(3, 160, 46, 7);
                foreach (string type in CategoryGroups.OtherTags().OrderBy(TypeName, StringComparer.Ordinal)) PurposeTile(b, type, TypeName(type));
                b.End();
            }
            FilterNode receive = AreaFilters.Simple(rule.Positive);
            if (receive != null && (!counter || rule.Input)) rule.Receive = receive;
            if (rule.Input && receive == null)
            {
                b.AddLabel(Loc.Get("custom_preserved")); b.Last.SetTextColor(Muted);
            }
            else
            {
                b.AddButton(picking && !pickProtected && pickGroup == rule.Receive ? Loc.Get("pick_stop") : Loc.Get(counter ? "counter_pick_include" : "pick_include"), () =>
                {
                    if ((counter && !rule.Input) || rule.Receive == null || AreaFilters.Simple(rule.Receive) == null) rule.Receive = new FilterNode();
                    else rule.Receive = AreaFilters.Simple(rule.Receive);
                    rule.Receive.Kind = "any";
                    rule.Input = true; rule.Output = false; TogglePick(rule.Receive, false);
                });
                ButtonStyle(b.Last, 440, 34);
                if (receive != null && (!counter || rule.Input)) ItemList(b, receive, false);
            }
            }
            b.End();
            b.BeginPanel(270, -1, TextAnchor.UpperLeft, 12, 10, "exclude");
            b.AddHeader(machine || counter ? Loc.Get("exclude_sell") : Loc.Get("exclude_title"));
            b.AddLabel(Loc.Get(counter ? "counter_exclude_help" : "exclude_help")); b.Last.SetTextColor(Muted);
            if (counter)
            {
                b.AddButton(Loc.Get("pick_exclude"), () =>
                {
                    StopPick(); view = "counter-exclusions"; TogglePick(null, false);
                });
                ButtonStyle(b.Last, 230, 36);
                b.AddLabel(Loc.Get("counter_shared_exclusions_count", SharedStockExclusions.Read().Count)); b.Last.SetTextColor(Muted);
            }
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
                if (counter)
                    ItemList(b, reject, true, includeExactItems: false);
                else
                {
                    b.AddButton(picking && pickGroup == rule.Reject ? Loc.Get("pick_stop") : Loc.Get("pick_exclude"), () => TogglePick(rule.Reject, false));
                    ButtonStyle(b.Last, 230, 36);
                    ItemList(b, reject, true);
                }
                b.AddButton(Loc.Get("exclude_categories"), () => { view = "exclude-types"; ExclusionTypes(); });
                ButtonStyle(b.Last, 230, 32);
            }
            b.End().End();
            if (counter)
            {
                b.BeginPanel(790, -1, TextAnchor.UpperLeft, 12, 8, "counter_limits");
                CounterOptions(b);
                b.End();
            }
            else { b.AddLabel(Loc.Get("routing_help")); b.Last.SetTextColor(Muted); }
        }
        private static void PersistAccess()
        {
            if (!IsOpen || selected == null) return;
            try
            {
                if (!smoke) { Storage.SaveAccess(selected.Grid, selected.Access); selected.Access = Storage.Access(selected.Grid); }
                status.SetText(Loc.Get("saved_area", selected.Name, AccessLabel(selected)));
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
            b.AddToggle(Loc.Get("restock_hold_markup"), stock.HoldMarkupForCounter, on =>
            {
                var next = Settings.StockSnapshot(); next.HoldMarkupForCounter = on; Settings.SaveStock(next);
                status.SetText(Loc.Get("restock_saved"));
            });
            b.AddLabel(Loc.Get("restock_hold_markup_help")); b.Last.SetTextColor(Muted);
            b.AddToggle(Loc.Get("restock_rechill_warm"), stock.RechillWarmFromVending, on =>
            {
                var next = Settings.StockSnapshot(); next.RechillWarmFromVending = on; Settings.SaveStock(next);
                status.SetText(Loc.Get("restock_saved"));
            });
            b.AddLabel(Loc.Get("restock_rechill_warm_help")); b.Last.SetTextColor(Muted);
            b.AddToggle(Loc.Get("restock_recall_markup"), stock.RecallMarkupFromVending, on =>
            {
                var next = Settings.StockSnapshot(); next.RecallMarkupFromVending = on; Settings.SaveStock(next);
                status.SetText(Loc.Get("restock_saved"));
            });
            b.AddLabel(Loc.Get("restock_recall_markup_help")); b.Last.SetTextColor(Muted);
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
            var tags = CategoryGroups.AllKnownTags();
            if (Vending.Machine(selected.Grid) != null) tags = tags.Append(SharedStockExclusions.HypertechGroupKey);
            foreach (string type in tags.OrderBy(TypeName, StringComparer.Ordinal))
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
        private static void CounterExclusions(CustomUIBuilder b)
        {
            b.BeginRow(10, TextAnchor.MiddleLeft);
            b.AddButton(Loc.Get("back_to_area"), () => { StopPick(); view = "area"; Render(); });
            ButtonStyle(b.Last, 160, 34);
            b.AddButton(Loc.Get(picking ? "pick_stop" : "pick_exclude"), () => TogglePick(null, false));
            ButtonStyle(b.Last, 230, 34);
            b.End();
            b.AddHeader(Loc.Get("counter_shared_exclusions"));
            b.AddLabel(Loc.Get("counter_shared_exclusions_help")); b.Last.SetTextColor(Muted);

            var entries = SharedStockExclusions.Read();
            if (!entries.ContainsKey(SharedStockExclusions.HypertechGroupKey))
            {
                b.AddButton(Loc.Get("counter_add_hypertech_exclusion"), () => { SharedStockExclusions.AddHypertechGroup(); Render(); });
                ButtonStyle(b.Last, 240, 34);
            }
            if (entries.Count == 0) b.AddLabel(Loc.Get("no_exclusions"));
            else
            {
                b.BeginGrid(4, 192, 58, 8);
                foreach (var entry in entries.OrderBy(pair => pair.Value, StringComparer.CurrentCulture).ThenBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    string id = entry.Key;
                    string name = SharedStockExclusions.DisplayName(id, entry.Value);
                    b.AddButton(name + "\n× " + Loc.Get("remove"), () => { SharedStockExclusions.Remove(id); Render(); });
                }
                b.End();
            }

            var local = AreaFilters.Simple(selected.Rule.Negative);
            var localItems = local?.Children.Where(c => c.Kind == "item").ToList();
            if (localItems == null || localItems.Count == 0) return;
            b.AddHeader(Loc.Get("counter_local_exclusions"));
            b.BeginGrid(4, 192, 58, 8);
            foreach (var item in localItems)
            {
                string id = item.Value;
                b.AddButton(Storage.ItemLabel(id) + "\n× " + Loc.Get("remove"), () =>
                {
                    local.Children.RemoveAll(c => c.Kind == "item" && c.Value == id);
                    selected.Rule.Reject = local;
                    Persist(); Render();
                });
            }
            b.End();
        }
        private static void ItemList(CustomUIBuilder b, FilterNode simple, bool exclude, bool includeExactItems = true)
        {
            var leaves = simple.Children.Where(c => (c.Kind != "type" || exclude) && (c.Kind != "item" || includeExactItems)).ToList();
            if (leaves.Count == 0) { if (exclude && includeExactItems) b.AddLabel(Loc.Get("no_exclusions")); return; }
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
        {
            return type == SharedStockExclusions.HypertechGroupKey ? Loc.Get("counter_exclude_hypertech") : CategoryGroups.TagName(type);
        }
        private static string ItemName(string id)
        {
            if (smoke) return Loc.Get(id == "battery" ? "sample_battery" : "sample_tape");
            var current = owner == null ? null : owner.GetAllItems().FirstOrDefault(i => i.identifier == id);
            if (current != null) return current.GetDisplayName(false) ?? id;
            return Vending.IsDefaultExcludedItem(id) ? LocHelper.GetLocalizedItem("item_" + id + "_name") : SharedStockExclusions.TradeSupplyName(id) ?? Storage.ItemLabel(id);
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
            picking = false; pickGroup = null; pickProtected = false; pendingPick = null;
            if (tooltipDisabled && ItemTooltipHandler.current != null) ItemTooltipHandler.current.Enable();
            tooltipDisabled = false; if (window != null) window.closeOnEscape = true;
        }
        internal static void QueuePick(GameItem item, Vector2 position)
        {
            if (IsOpen && Time.frameCount > pickFrame && !IsOverEditor(position)) pendingPick = item;
        }
        private static bool IsOverEditor(Vector2 position)
        {
            var rect = window.Rect;
            var canvas = rect.GetComponentInParent<Canvas>();
            var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            return RectTransformUtility.RectangleContainsScreenPoint(rect, position, camera);
        }
        private static bool CanPick(GameItem item)
        {
            return item != null && !string.IsNullOrEmpty(item.identifier) && GeneralHelper.IsItemEffectivelyOwned(item)
                && (item.contentWindow == null || !item.contentWindow.isLocked);
        }
        internal static void Tick()
        {
            if (window == null) return;
            if (!IsOpen || (!smoke && (owner != EmporiumEntry.Instance || save != PlayerStore.Instance || wasStore != Storage.InStore))) { Close(); return; }
            if (renderPending) { renderPending = false; Render(); }
            if (smoke) return;
            if (!picking) return;
            if (Input.GetKeyDown(KeyCode.Escape) || KeyBindHelper.GetKeyDown(KeyBindHelper.SECONDARY_CLICK)) { StopPick(); Render(); return; }
            if (ItemTooltipHandler.current != null) ItemTooltipHandler.current.Disable();
            Vector2 pointer = Input.mousePosition;
            var hover = IsOverEditor(pointer) ? null : ItemPickInput.HoveredItem(pointer);
            status.SetText(CanPick(hover) ? Loc.Get("pick_item", hover.GetDisplayName(false)) : Loc.Get("pick_help"));

            var item = pendingPick;
            pendingPick = null;
            if (!CanPick(item)) return;

            if (view == "counter-exclusions")
            {
                SharedStockExclusions.Add(item);
                Render();
                return;
            }

            Storage.RememberItem(item);
            if (pickProtected)
            {
                var list = Storage.ProtectedIds();
                if (!list.Contains(item.identifier)) list.Add(item.identifier);
                Storage.SaveProtected(list);
            }
            else if (pickGroup != null && pickGroup.AddItem(item.identifier)) Persist();
            Render();
        }
        internal static void HotkeysChanged()
        {
            if (!IsOpen) return;
            status?.SetText(Loc.Get("status_help", Settings.ConfigKeyName, Settings.StashKeyName));
            if (view != "exclude-types") renderPending = true;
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
