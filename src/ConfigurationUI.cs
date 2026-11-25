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
            if (Runner.Busy) { Notice("正在整理，请稍候。"); return; }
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
            var b = CustomUIManager.Instance.CreateWindow(Core.Id + ".areas", "智能归仓 · 储藏区", CustomUIManager.LAYER_OVERLAY, null, CustomUIManager.Style.Machinery);
            window = b.GetWindow();
            b.SetSize(900, 730).Center().SetDraggable(true).SetCloseOnEscape(true).OnClose(Clear);
            b.BeginScrollFlexible(0).BeginColumn(10, TextAnchor.UpperLeft); host = b.CurrentContainer; b.End().End();
            b.AddLabel("设置自动保存。反引号配置此区域 · Tab 整理全部物品", "status"); status = b.Last; status.SetTextColor(Muted);
            b.BeginRow(10, TextAnchor.MiddleCenter);
            b.AddButton("整理全部", () => { if (!smoke) Runner.Start(); }); ButtonStyle(b.Last, 220, 38);
            b.AddButton("完成", Close); ButtonStyle(b.Last, 160, 38); b.End();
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
            status.SetText("已保存 · " + selected.Name + "：" + Purpose(selected));
        }
        private static void Areas(CustomUIBuilder b)
        {
            b.AddHeader("选择参与归仓的位置");
            b.AddLabel("放入、拿出分别控制。专用区域有初始预设；普通箱柜保持关闭，手动设置优先。"); b.Last.SetTextColor(Muted);
            b.BeginGrid(3, 260, 102, 10);
            foreach (var entry in entries.Where(e => e.Access.Insert || e.Access.Remove)) AreaCard(b, entry);
            b.End();
            var others = entries.Where(e => !e.Access.Insert && !e.Access.Remove).ToList();
            if (others.Count > 0)
            {
                b.AddHeader("未参与的位置 · 点开后选择允许的动作");
                b.BeginGrid(3, 260, 86, 10); foreach (var entry in others) AreaCard(b, entry); b.End();
            }
            b.BeginRow(12, TextAnchor.MiddleLeft);
            b.AddButton("随身物品保护", () => { StopPick(); view = "protect"; Render(); });
            b.AddButton("上次整理结果", () => { view = "result"; Render(); }); b.End();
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
                return "售货机 · " + (entry.Access.Insert ? "收益优先补货" : "补货暂停") + (entry.Rule.Input ? "（已限定类别）" : "");
            if (!entry.Access.Insert) return entry.Access.Label;
            if (!smoke && entry.Grid != null)
            {
                if (Fridge.Smart(entry.Grid)) return Fridge.Name(Fridge.Zone(entry.Grid)) + " · 只收可增值物品" + (entry.Rule.Input ? "（已限定类别）" : "");
                if (MachineAreas.Input(entry.Grid)) return "加工优先 · " + (entry.Rule.Input ? AreaFilters.Purpose(entry.Rule, TypeName) : "按游戏规则自动补料");
            }
            return AreaFilters.Purpose(entry.Rule, TypeName);
        }
        private static void Area(CustomUIBuilder b)
        {
            InventoryEntry entry = selected;
            Rule rule = entry.Rule;
            b.BeginRow(10, TextAnchor.MiddleLeft).AddButton("‹ 所有储藏区", () => { StopPick(); view = "areas"; Render(); }); ButtonStyle(b.Last, 160, 34);
            b.AddHeader(entry.Name); b.End();
            bool fridge = !smoke && Fridge.Zone(entry.Grid) != ColdZone.None;
            bool machine = !smoke && entry.Grid != null && Vending.Machine(entry.Grid) != null;
            bool processing = !smoke && entry.Grid != null && MachineAreas.Input(entry.Grid);
            if (!smoke && Storage.OpenedSupplyCrate(entry.Grid)) b.AddLabel("物资箱已解锁：默认只允许拿出。按 Tab 将箱内物品归入已设置的区域；可手动关闭拿出。");
            if (fridge) b.AddLabel("冰箱需要补料并出成品时，请同时勾选下面两个开关。");
            b.BeginRow(20, TextAnchor.MiddleLeft);
            b.AddToggle(machine ? "允许放入（自动补货）" : fridge || processing ? "允许放入（补料）" : "允许放入", entry.Access.Insert, on => { StopPick(); entry.Access.Insert = on; PersistAccess(); });
            bool removeSupported = smoke || Storage.RemoveSupported(entry.Grid);
            b.AddToggle(removeSupported ? (fridge ? "允许拿出（成品出货）" : "允许拿出") : "允许拿出（此位置不支持）", removeSupported && entry.Access.Remove, on => { StopPick(); entry.Access.Remove = on; PersistAccess(); });
            if (!removeSupported) b.Last.SetInteractable(false);
            b.End();
            b.AddLabel("当前设置：" + Purpose(entry)); b.Last.SetTextColor(Accent);
            var last = Runner.Report;
            if (!smoke && last != null && last.Complete && last.Save == save && last.Scene == owner && last.InStore == Storage.InStore)
            { b.AddLabel("上次整理：" + Runner.AreaStatus(last, entry.Key)); b.Last.SetTextColor(Muted); }
            if (!entry.Access.Insert && !machine)
            {
                b.AddLabel("放入已关闭，智能归仓不会向这里放东西。开启后可选择收纳类别或使用专用规则。"); b.Last.SetTextColor(Muted);
                if (entry.Access.Remove) b.AddLabel(!smoke && Fridge.Smart(entry.Grid) ? "当前只开启了拿出：成品按需出货，其余保冷。开启允许放入后，也会自动补料。" : "只允许从这里拿出物品，自动寻找已经允许放入的合适位置。");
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
                b.AddHeader("加工优先 · 自动补料");
                b.AddLabel("先尝试这里，放不下或游戏不接收时，再去售货机和普通储藏区。默认按游戏规则接收原料，无需再选类别。");
                b.AddLabel("从已允许拿出的区域取料；即使原料已放在对应的日用品或材料区，也会优先补进这里。现有类别限制和右侧排除项仍然生效。"); b.Last.SetTextColor(Muted);
            }
            if (special)
            {
                b.AddButton(rule.Input ? "取消类别限制（保留排除项）" : "限定接收类别…（可选）", () =>
                {
                    if (!rule.Input) rule.Receive = new FilterNode();
                    rule.Input = !rule.Input; rule.Output = false; Persist(); Render();
                }); ButtonStyle(b.Last, 440, 34);
            }
            if (!special || rule.Input)
            {
            b.AddHeader(machine ? "允许出售的类别" : "这个区域收哪些类别？");
            b.AddLabel("可多选 · 主类别选择整组标签 · 部分选中时点击补全"); b.Last.SetTextColor(Muted);
            b.BeginGrid(3, 160, 72, 8);
            foreach (var category in CategoryGroups.All) CategoryTile(b, category);
            b.End();
            b.BeginRow(8, TextAnchor.MiddleLeft);
            b.AddButton(moreTypes ? "收起具体标签" : "展开具体标签", () => { moreTypes = !moreTypes; Render(); }); ButtonStyle(b.Last, 150, 32);
            if (!special)
            {
                b.AddButton("其它杂物", () => { AreaFilters.SetPurpose(rule, "*"); Persist(); Render(); }); ButtonStyle(b.Last, 150, 32);
                b.AddButton("清除用途", () => { rule.Input = false; rule.Output = false; if (!smoke && Storage.Fallback == entry.Key) Storage.Fallback = ""; Persist(); Render(); }); ButtonStyle(b.Last, 150, 32);
            }
            b.End();
            if (moreTypes)
            {
                foreach (var category in CategoryGroups.All)
                {
                    b.AddHeader(category.Name + " · " + CategoryGroups.Count(rule, category) + "/" + category.Tags.Length + " 已选");
                    b.BeginGrid(3, 160, 46, 7);
                    foreach (string tag in category.Tags) PurposeTile(b, tag, TypeName(tag));
                    b.End();
                }
                var grouped = new HashSet<string>(CategoryGroups.All.SelectMany(c => c.Tags));
                b.AddHeader("其它具体标签");
                b.BeginGrid(3, 160, 46, 7);
                foreach (string type in TypeHelper.ALL_TYPES_LIST.Concat(new[] { "PAWN_TICKET_ID" }).Distinct().Where(t => !grouped.Contains(t)).OrderBy(TypeName, StringComparer.Ordinal)) PurposeTile(b, type, TypeName(type));
                b.End();
            }
            FilterNode receive = AreaFilters.Simple(rule.Positive);
            if (receive != null) rule.Receive = receive;
            if (rule.Input && receive == null)
            {
                b.AddLabel("之前的自定义分类已原样保留。选择上面的用途即可改用简单分类。"); b.Last.SetTextColor(Muted);
            }
            else
            {
                b.AddButton(picking && !pickProtected && pickGroup == rule.Receive ? "停止点选" : "＋ 再指定几种物品放这里", () =>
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
            b.AddHeader(machine ? "这些物品不要上架" : "这些物品不要放进来");
            b.AddLabel("例如：收日用品，但不收电池。这里只排除此区域，不影响其它储藏区。"); b.Last.SetTextColor(Muted);
            FilterNode reject = AreaFilters.Simple(rule.Negative);
            if (reject != null && reject.Kind == "all" && reject.Children.Count == 0) reject = null;
            if (reject == null)
            {
                b.AddLabel("自定义排除已保留；当前不会改写这些设置。");
                b.AddButton("改用点选排除", () => { rule.Reject = new FilterNode(); Persist(); Render(); });
            }
            else
            {
                rule.Reject = reject;
                b.AddButton(picking && pickGroup == rule.Reject ? "停止点选" : "＋ 点选要排除的物品", () => TogglePick(rule.Reject, false));
                ButtonStyle(b.Last, 230, 36);
                ItemList(b, reject, rule.Reject, true);
                b.AddButton("按类别排除…", () => { view = "exclude-types"; ExclusionTypes(); });
                ButtonStyle(b.Last, 230, 32);
            }
            b.End().End();
            b.AddLabel("可加工原料优先补进已启用的加工区；普通物品已放对则保持原位。同种物品尽量集中，空间不足则保留原处。"); b.Last.SetTextColor(Muted);
        }
        private static void PersistAccess()
        {
            if (!IsOpen || selected == null) return;
            try
            {
                if (!smoke) { Storage.SaveAccess(selected.Grid, selected.Access); selected.Access = Storage.Access(selected.Grid); }
                status.SetText("已保存 · " + selected.Name + "：" + selected.Access.Label);
            }
            catch (Exception e)
            {
                if (!smoke) selected.Access = Storage.Access(selected.Grid);
                status.SetText("开关未保存：" + e.Message); Core.Warn("归仓动作保存失败：" + e);
            }
            // Let the native toggle finish its event before replacing its UI hierarchy.
            renderPending = true;
        }
        private static void FridgeOptions(CustomUIBuilder b, ColdZone zone)
        {
            b.AddHeader("冰箱 · " + Fridge.Name(zone));
            b.AddLabel(zone == ColdZone.Chill ? "优先收纳饮料、配给水、指定瓶装水；Nudka 烈酒优先冷冻，放不下可冷藏。" : "优先收纳指定冰淇淋与 Nudka 烈酒；冷藏满后可收仍能获得冷藏加成的饮料。");
            b.AddLabel("只选择游戏判定能获得本区加成的物品，不会把所有食品塞进来。需要供电，并由游戏在结算时施加加成。"); b.Last.SetTextColor(Muted);
            b.AddToggle("只收可增值物品（推荐）", Fridge.Smart(selected.Grid), on => { Fridge.SetSmart(selected.Grid, on); Persist(); Render(); });
            if (!Fridge.Smart(selected.Grid)) b.AddLabel("已关闭增值筛选；请在下方指定普通收纳类别。游戏自身的接收限制仍然生效。");
            b.AddLabel(selected.Access.Remove ? "两个动作均已开启：按 Tab 先按需取成品，再补料。售货机满、缺电或达到上限时，多余成品继续保冷。" : "当前只开启了放入：补入待加工物品，本区库存不被取走。需要成品上架时，同时开启允许拿出。"); b.Last.SetTextColor(Muted);
        }
        private static void VendingOptions(CustomUIBuilder b)
        {
            b.AddHeader("售货机 · 收益优先补货");
            if (!selected.Access.Insert) { b.AddLabel("自动补货已暂停。开启上方允许放入后生效；补货参数和排除物品仍可在这里设置。"); b.Last.SetTextColor(Muted); }
            b.AddLabel(Settings.VendingEnabled ? "从已允许拿出的区域按收益补货。售货机使用一套设置，与游戏模组设置中的参数同步；同种达到上限就停止，不清空机内存货。" : "售货机自动补货开关已关闭，可在游戏模组设置中开启。");
            var stock = Settings.StockSnapshot();
            StockSlider(b, "低成交率物品每种上限（0=不限）", stock.LowCap, 9, (s, v) => s.LowCap = v);
            StockSlider(b, "高成交率物品每种上限（0=不限）", stock.HighCap, 9, (s, v) => s.HighCap = v);
            StockSlider(b, "最低补货分数（0=不限制）", (int)stock.Minimum, 500, (s, v) => s.Minimum = v);
            StockSlider(b, "相对最佳候选下界 %（0=不限制）", (int)stock.Relative, 100, (s, v) => s.Relative = v);
        }
        private static void StockSlider(CustomUIBuilder b, string name, int value, int max, Action<StockOptions, int> update)
        {
            b.AddLabel(name + "：" + value); var label = b.Last;
            b.AddSlider(0, max, value, v =>
            {
                int number = Mathf.RoundToInt(v); var stock = Settings.StockSnapshot(); update(stock, number); Settings.SaveStock(stock);
                label.SetText(name + "：" + number); status.SetText("已保存 · 售货机补货设置");
            }, true); b.Last.SetPreferredSize(460, 28);
        }
        private static void CategoryTile(CustomUIBuilder b, CategoryGroup category)
        {
            int count = CategoryGroups.Count(selected.Rule, category);
            bool full = count == category.Tags.Length;
            b.AddButton((full ? "✓ " : count > 0 ? "部分 · " : "") + category.Name + "\n" + count + "/" + category.Tags.Length + " 标签", () =>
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
            b.AddButton("‹ 返回区域设置", () => { view = "area"; Render(); });
            b.AddHeader("不接收这些类别");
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
            if (leaves.Count == 0) { if (exclude) b.AddLabel("还没有排除物品"); return; }
            b.BeginGrid(exclude ? 1 : 2, exclude ? 210 : 230, 114, 7);
            foreach (var node in leaves)
            {
                FilterNode leaf = node;
                string text = leaf.Kind == "item" ? ItemName(leaf.Value) : leaf.Kind == "type" ? TypeName(leaf.Value) : leaf.Kind == "name" ? leaf.Value : "描述含「" + leaf.Value + "」";
                Action remove = () =>
                {
                    FilterNode root = exclude ? selected.Rule.Reject : selected.Rule.Receive;
                    root.Children.RemoveAll(c => c.Serialize() == leaf.Serialize()); Persist(); Render();
                };
                var namedItem = leaf.Kind == "name" && owner != null ? owner.GetAllItems().FirstOrDefault(i => i.GetDisplayName(false) == leaf.Value) : null;
                Sprite icon = leaf.Kind == "item" ? Icon(leaf.Value) : namedItem != null ? Icon(namedItem.identifier) : null;
                if (icon != null) MachineStorageCoordinator.AddChip(b, icon, text, "点击移除", remove);
                else b.AddButton(text + "\n× 点击移除", remove);
            }
            b.End();
        }
        private static string TypeName(string type)
        { if (type == "PAWN_TICKET_ID") return "典当中"; string n = TypeHelper.GetTypeDisplayName(type); return string.IsNullOrEmpty(n) || n.StartsWith("type_", StringComparison.Ordinal) ? type : n; }
        private static string ItemName(string id) { return smoke ? (id == "battery" ? "电池" : "胶带") : Storage.ItemLabel(id); }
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
            b.AddButton("‹ 所有储藏区", () => { StopPick(); view = "areas"; Render(); });
            b.AddHeader("随身物品不要自动收走");
            b.AddLabel("点选要随身保留的物品种类；只保留某一件时，也可以直接用游戏的固定标记。");
            b.AddButton(picking ? "停止点选" : "＋ 点选随身物品", () => TogglePick(null, true));
            if (smoke) return;
            foreach (string id in Storage.ProtectedIds())
            {
                string key = id;
                b.AddButton(ItemName(id) + " × 移除", () => { var list = Storage.ProtectedIds(); list.Remove(key); Storage.SaveProtected(list); Render(); });
            }
        }
        private static void Results(CustomUIBuilder b)
        {
            b.AddButton("‹ 所有储藏区", () => { view = "areas"; Render(); }); b.AddHeader("上次整理结果");
            var report = Runner.Report;
            if (report == null || !report.Complete) { b.AddLabel("按 Tab 整理后，这里会显示结果。"); return; }
            b.AddLabel(report.Summary);
            foreach (var group in report.Receipts.Where(r => r.Moved > 0).GroupBy(r => r.Target.Name))
                b.AddLabel(group.Key + "：归入 " + group.Sum(r => r.Moved) + " 件");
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
            bool valid = hit != null && GeneralHelper.IsItemEffectivelyOwned(hit) && (hit.contentWindow == null || !hit.contentWindow.isLocked);
            status.SetText(valid ? "左键选择「" + hit.GetDisplayName(false) + "」 · 右键结束" : "把窗口拖到一边，左键选择物品；右键结束。");
            if (!valid || !Input.GetMouseButtonDown(0)) return;
            Storage.RememberItem(hit);
            if (pickProtected) { var list = Storage.ProtectedIds(); if (!list.Contains(hit.identifier)) list.Add(hit.identifier); Storage.SaveProtected(list); }
            else if (pickGroup != null)
            {
                string name = hit.GetDisplayName(false) ?? hit.identifier;
                if (!pickGroup.Children.Any(c => c.Kind == "name" && c.Value == name)) { pickGroup.Children.Add(new FilterNode { Kind = "name", Value = name }); Persist(); }
            }
            Render();
        }
        internal static void ReportChanged() { if (IsOpen && view == "result") Render(); }
        internal static void Close() { StopPick(); var old = window; Clear(); if (old != null && old.IsAlive) old.Close(); }
        private static void Clear() { StopPick(); window = null; host = null; status = null; entries = null; selected = null; owner = null; save = null; smoke = false; renderPending = false; icons.Clear(); }
        internal static void Notice(string text)
        { Core.Warn(text); if (CustomUIManager.Instance != null) CustomUIManager.Window(Core.Id + ".notice", "智能归仓", CustomUIManager.LAYER_OVERLAY).SetSize(620, 240).Center().AddLabel(text).AddCloseButton(null, "close").Show(); }
#if UI_SMOKE
        internal static void SmokePreview()
        {
            if (CustomUIManager.Instance == null) return; Close(); smoke = true;
            var rule = new Rule { Input = true, DisplayName = "日用品收纳箱" }; AreaFilters.SetPurpose(rule, "HOUSEHOLD_GOOD");
            rule.Reject = new FilterNode { Children = new List<FilterNode> { new FilterNode { Kind = "item", Value = "battery" }, new FilterNode { Kind = "item", Value = "tape" } } };
            selected = new InventoryEntry { Key = "smoke", Rule = rule, Access = new AreaAccess { Insert = true } };
            entries = new List<InventoryEntry> { selected }; view = "area"; BuildWindow();
        }
#endif
    }
}
