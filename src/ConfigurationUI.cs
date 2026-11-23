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
        internal string Name { get { return Storage.Display(Grid, Rule); } }
    }
    internal static class Editor
    {
        private static CustomUIWindow window;
        private static RectTransform host;
        private static CustomUIElement status;
        private static List<InventoryEntry> entries;
        private static InventoryEntry selected;
        private static string view = "order";
        private static bool advanced, picking, tooltipDisabled;
        private static FilterNode pickGroup;
        private static bool pickProtected;
        private static int pickFrame;
        private static EmporiumEntry owner;
        private static PlayerStore save;
        private static bool wasStore;
        private static readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>();
        internal static bool Picking { get { return picking; } }
        internal static bool IsOpen { get { return window != null && window.IsAlive && window.IsVisible; } }
        internal static void Open(GameInventory target)
        {
            if (!Core.Enabled || CustomUIManager.Instance == null || EmporiumEntry.Instance == null || PlayerStore.Instance == null) return;
            if (Runner.Busy) { Notice("正在归仓或计算预览，请等待完成。"); return; }
            Close(); Storage.Migrate(); Settings.LoadStock();
            owner = EmporiumEntry.Instance; save = PlayerStore.Instance; wasStore = Storage.InStore;
            var grids = Storage.Collect(); if (target != null && !grids.Contains(target)) grids.Add(target);
            entries = grids.Where(g => Storage.Key(g) != null).GroupBy(Storage.Key).Select(g => g.First())
                .Select(g => new InventoryEntry { Grid = g, Key = Storage.Key(g), Rule = Storage.Read(g) }).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
            selected = entries.FirstOrDefault(e => e.Grid == target);
            view = selected == null ? "order" : "edit";
            var b = CustomUIManager.Window(Core.Id + ".plan", "智能归仓 · 整理方案", CustomUIManager.LAYER_OVERLAY);
            window = b.GetWindow();
            b.SetSize(920, 760).Center().SetDraggable(true).SetCloseOnEscape(true).OnClose(Clear);
            b.BeginRow(8, TextAnchor.MiddleLeft);
            Nav(b, "取货位置", "sources"); Nav(b, "去向顺序", "order"); Nav(b, "全局保护", "protect"); Nav(b, "整批预览", "preview");
            b.End();
            b.BeginScrollFlexible(0).BeginColumn(8, TextAnchor.UpperLeft); host = b.CurrentContainer; b.End().End();
            b.AddLabel("设置随当前存档保存。Tab 归仓；反引号打开此方案。", "status"); status = b.Last;
            b.BeginRow(10, TextAnchor.MiddleCenter).AddButton("关闭", Close).End();
            b.Show(); Render();
        }
        private static void Nav(CustomUIBuilder b, string name, string destination)
        { b.AddButton(name, () => { if (!Runner.Busy) { StopPick(); view = destination; Render(); } }); }
        private static void Render()
        {
            if (!IsOpen || host == null) return;
            CustomUIBuilder.ClearContainer(host);
            var b = new CustomUIBuilder(CustomUIManager.Instance, window, host);
            if (Core.LegacyRunning) b.AddWarning("原版一键归仓仍在运行：可以配置，实际归仓暂不执行。请停用原版及其伴随补丁。");
            if (view == "sources") Sources(b);
            else if (view == "edit" && selected != null) EditRule(b);
            else if (view == "protect") Protection(b);
            else if (view == "preview") PreviewPanel(b);
            else Destinations(b);
            CustomUIBuilder.RebuildLayout(host);
        }
        private static void Persist(InventoryEntry entry)
        {
            if (entry == null || !IsOpen) return;
            Storage.Save(entry.Grid, entry.Rule);
            Storage.SaveOrder(Storage.Order());
            if (status != null && status.IsAlive) status.SetText("已保存；更改配置后请重新计算整批预览。");
        }
        private static void Sources(CustomUIBuilder b)
        {
            b.AddHeader("从哪些位置取货");
            b.AddLabel("接收位置不再同时取货，已归仓的库存保持原位。新打开的物资箱会按全局设置自动加入来源。");
            foreach (InventoryEntry e in entries)
            {
                var entry = e;
                b.BeginRow(8, TextAnchor.MiddleLeft);
                b.AddToggle(entry.Name + (entry.Rule.Input ? "（接收位置）" : !Storage.Accessible(entry.Grid, false) ? "（上锁或不可访问）" : ""),
                    entry.Rule.Output && !entry.Rule.Input, on => { entry.Rule.Output = on; Persist(entry); });
                b.Last.SetInteractable(!entry.Rule.Input);
                b.AddButton("配置此位置", () => { selected = entry; view = "edit"; Render(); });
                b.End();
            }
        }
        private static List<string> DisplayOrder()
        {
            List<string> order = Storage.Order();
            foreach (var e in entries.Where(e => e.Rule.Input)) if (!order.Contains(e.Key)) order.Add(e.Key);
            string fallback = Storage.Fallback;
            if (order.Remove(fallback)) order.Add(fallback);
            return order;
        }
        private static void Destinations(CustomUIBuilder b)
        {
            b.AddHeader("去向顺序");
            b.AddLabel("从上到下尝试；不接收或放不下，剩余数量继续往下找。不会按物品类别暗中重新排序。");
            List<string> order = DisplayOrder();
            var enabled = order.Where(key =>
            {
                var e = entries.FirstOrDefault(x => x.Key == key);
                Rule r = e == null ? Rule.Parse(ModHelper.GetModData(Core.Id, key, null)) : e.Rule;
                return r != null && r.Input;
            }).ToList();
            foreach (string key in enabled)
            {
                string k = key;
                InventoryEntry entry = entries.FirstOrDefault(e => e.Key == k);
                bool fallback = k == Storage.Fallback;
                b.BeginPanel(-1, -1, TextAnchor.UpperLeft, 8, 5, "route_" + Codec.Encode(k));
                b.AddHeader((fallback ? "兜底" : (enabled.IndexOf(k) + 1).ToString()) + " · " + (entry == null ? "当前场景不可见：" + k : entry.Name));
                if (entry != null) b.AddLabel(Summary(entry.Rule.Positive) + "；减去：" + Summary(entry.Rule.Negative) + (Vending.Machine(entry.Grid) != null ? "；按收益补货" : ""));
                b.BeginRow(6, TextAnchor.MiddleLeft);
                if (entry != null) b.AddButton("编辑接收规则", () => { selected = entry; view = "edit"; Render(); });
                if (!fallback)
                {
                    b.AddButton("上移", () => Move(k, -1)); b.Last.SetInteractable(enabled.IndexOf(k) > 0);
                    b.AddButton("下移", () => Move(k, 1)); b.Last.SetInteractable(enabled.IndexOf(k) < enabled.Count - 1 && enabled[enabled.IndexOf(k) + 1] != Storage.Fallback);
                    b.AddButton("设为兜底", () => { Storage.Fallback = k; Storage.SaveOrder(DisplayOrder()); Render(); });
                }
                else b.AddButton("改为普通接收", () => { Storage.Fallback = ""; Render(); });
                b.AddButton("移除此去向", () =>
                {
                    if (entry != null) { entry.Rule.Input = false; Persist(entry); }
                    else { Rule r = Rule.Parse(ModHelper.GetModData(Core.Id, k, null)); if (r != null) { r.Input = false; ModHelper.SetModData(Core.Id, k, r.Serialize()); } }
                    if (Storage.Fallback == k) Storage.Fallback = "";
                    Storage.SaveOrder(order.Where(x => x != k).ToList()); Render();
                });
                b.End().End();
            }
            if (string.IsNullOrEmpty(Storage.Fallback)) b.AddLabel("未设置兜底：没有位置接收的物品留在原处。");
            var choices = entries.Where(e => !e.Rule.Input).ToList();
            if (choices.Count > 0)
            {
                int index = 0;
                b.BeginRow(8, TextAnchor.MiddleLeft).AddDropdown(choices.Select(e => e.Name).ToList(), 0, v => index = v);
                b.AddButton("添加接收位置", () =>
                {
                    var entry = choices[index]; entry.Rule.Input = true; entry.Rule.Output = false;
                    entry.Rule.Receive = entry.Rule.Positive; entry.Rule.Reject = entry.Rule.Negative;
                    if (entry.Rule.Receive.Kind == "all" && !entry.Rule.Receive.Not && entry.Rule.Receive.Children.Count == 0) entry.Rule.Receive = new FilterNode();
                    Persist(entry); selected = entry; view = "edit"; Render();
                }).End();
            }
        }
        private static void Move(string key, int direction)
        {
            List<string> order = DisplayOrder();
            var active = order.Where(k => { var e = entries.FirstOrDefault(x => x.Key == k); var r = e == null ? Rule.Parse(ModHelper.GetModData(Core.Id, k, null)) : e.Rule; return r != null && r.Input; }).ToList();
            Storage.SaveOrder(OrderRules.Move(order, active, key, direction, Storage.Fallback)); Render();
        }
        private static void EditRule(CustomUIBuilder b)
        {
            InventoryEntry entry = selected;
            Rule rule = selected.Rule;
            b.AddHeader(selected.Name);
            b.AddInput("位置名称", selected.Name, text => { rule.DisplayName = text.Trim(); Persist(entry); });
            b.AddToggle("加入接收清单", rule.Input, on =>
            {
                if (on && !rule.Input && rule.Receive == null && rule.Types.Count == 0 && rule.Keywords.Count == 0) rule.Receive = new FilterNode();
                rule.Input = on; if (on) rule.Output = false;
                if (!on && Storage.Fallback == selected.Key) Storage.Fallback = "";
                Persist(selected); Render();
            });
            if (!rule.Input) { b.AddLabel("此位置尚未接收物品；可在「取货位置」将它设为来源。"); return; }
            if (rule.Receive == null) rule.Receive = rule.Positive;
            if (rule.Reject == null) rule.Reject = rule.Negative;
            b.AddLabel(Storage.Fallback == selected.Key ? "这是兜底位置：忽略接收范围，仍遵守本位置排除和原生限制。" : "先满足接收范围，再减去排除项。排除只限制此位置，物品仍可去后面的箱子。");
            b.AddToggle("展开高级条件组", advanced, on => { advanced = on; Render(); });
            if (Storage.Fallback != selected.Key)
            {
                b.BeginPanel(-1, -1, TextAnchor.UpperLeft, 10, 6, "receive");
                b.AddHeader("接收范围");
                bool all = rule.Receive.Kind == "all" && !rule.Receive.Not && rule.Receive.Children.Count == 0;
                b.AddToggle("接收全部物品", all, on => { rule.Receive = new FilterNode { Kind = on ? "all" : "any" }; Persist(selected); Render(); });
                if (!all) BuildGroup(b, rule.Receive, false, 0);
                b.End();
            }
            b.BeginPanel(-1, -1, TextAnchor.UpperLeft, 10, 6, "reject").AddHeader("从范围里减去");
            BuildGroup(b, rule.Reject, true, 0); b.End();
        }
        private static void BuildGroup(CustomUIBuilder b, FilterNode group, bool exclude, int depth)
        {
            if (!group.Group) { var old = new FilterNode { Kind = group.Kind, Value = group.Value, Not = group.Not }; group.Kind = "any"; group.Value = ""; group.Not = false; group.Children.Add(old); }
            b.BeginRow(8, TextAnchor.MiddleLeft);
            b.AddDropdown(new[] { "满足任一条件", "满足全部条件" }, group.Kind == "any" ? 0 : 1, v => { group.Kind = v == 0 ? "any" : "all"; Persist(selected); Render(); });
            if (advanced) b.AddToggle("取反整个组", group.Not, on => { group.Not = on; Persist(selected); Render(); });
            b.End();
            foreach (FilterNode node in group.Children.ToArray())
            {
                FilterNode child = node;
                b.BeginPanel(-1, -1, TextAnchor.UpperLeft, 6, 4, null);
                b.BeginRow(8, TextAnchor.MiddleLeft);
                if (child.Kind == "item") ItemChip(b, child.Value, () => { group.Children.Remove(child); Persist(selected); Render(); });
                else b.AddLabel(Summary(child));
                if (!child.Group) b.AddToggle("不满足", child.Not, on => { child.Not = on; Persist(selected); Render(); });
                b.AddButton("移除", () => { group.Children.Remove(child); Persist(selected); Render(); }); b.End();
                if (child.Group)
                {
                    if (advanced) BuildGroup(b, child, exclude, depth + 1);
                    else b.AddButton("展开此条件组", () => { advanced = true; Render(); });
                }
                b.End();
            }
            if (group.Children.Count == 0) b.AddLabel(group.Kind == "any" ? (exclude ? "没有排除项" : "尚未添加条件，暂不接收物品") : "空的全部条件组始终满足");
            List<string> types = TypeHelper.ALL_TYPES_LIST.Concat(new[] { "PAWN_TICKET_ID" }).Distinct().OrderBy(TypeName, StringComparer.Ordinal).ToList();
            int typeIndex = 0;
            b.BeginRow(8, TextAnchor.MiddleLeft).AddDropdown(types.Select(TypeName).ToList(), 0, v => typeIndex = v);
            b.AddButton(exclude ? "减去此类别" : "加入此类别", () => AddNode(group, new FilterNode { Kind = "type", Value = types[typeIndex] })).End();
            b.AddButton(picking && pickGroup == group ? "停止点选" : (exclude ? "减去具体物品（点选）" : "加入具体物品（点选）"), () => TogglePick(group, false));
            string words = "";
            b.AddInput("名称关键词（模糊匹配，可用逗号分隔）", "", text => words = text, null, text => words = text);
            b.BeginRow(8, TextAnchor.MiddleLeft);
            b.AddButton("加入名称关键词", () => { foreach (string word in Rule.Split(words)) AddNode(group, new FilterNode { Kind = "name", Value = word }, false); Persist(selected); Render(); });
            if (advanced)
            {
                b.AddButton("加入全文关键词", () => { foreach (string word in Rule.Split(words)) AddNode(group, new FilterNode { Kind = "text", Value = word }, false); Persist(selected); Render(); });
                if (depth < 8) b.AddButton("添加子条件组", () => AddNode(group, new FilterNode()));
            }
            b.End();
        }
        private static void AddNode(FilterNode group, FilterNode child, bool refresh = true)
        {
            if (!group.Children.Any(c => c.Serialize() == child.Serialize()))
            {
                group.Children.Add(child);
                if (Rule.Parse(selected.Rule.Serialize()) == null) { group.Children.Remove(child); Notice("条件过多或过深，请简化当前规则。"); return; }
            }
            if (refresh) { Persist(selected); Render(); }
        }
        private static string Summary(FilterNode node)
        {
            string text;
            if (node.Group)
                text = node.Children.Count == 0 ? (node.Kind == "all" ? "全部物品" : "无") :
                    (node.Kind == "all" ? "全部满足（" : "任一满足（") + string.Join("；", node.Children.Select(Summary).ToArray()) + "）";
            else text = (node.Kind == "type" ? "类别：" + TypeName(node.Value) : node.Kind == "item" ? "物品：" + Storage.ItemLabel(node.Value) :
                node.Kind == "name" ? "名称包含：" + node.Value : "全文包含：" + node.Value);
            return node.Not ? "不满足［" + text + "］" : text;
        }
        private static string TypeName(string type)
        { if (type == "PAWN_TICKET_ID") return "典当中"; string name = TypeHelper.GetTypeDisplayName(type); return string.IsNullOrEmpty(name) || name.StartsWith("type_", StringComparison.Ordinal) ? type : name; }
        private static void ItemChip(CustomUIBuilder b, string id, Action remove)
        {
            Sprite icon;
            if (!icons.TryGetValue(id, out icon))
            {
                GameItem item = owner.GetAllItems().FirstOrDefault(i => i.identifier == id);
                if (item != null)
                {
                    if (item.useSpriteFromMod)
                    {
                        foreach (var mod in ModLoader.Mods) if (mod.Sprites != null && mod.Sprites.TryGetValue(item.spritePath, out icon) && icon != null) break;
                    }
                    else icon = RenderHandler.LoadFromAtlas(item.spriteAtlasPath, item.spritePath);
                    if (icon != null) icons[id] = icon;
                }
            }
            if (icon == null) b.AddLabel("物品：" + Storage.ItemLabel(id));
            else MachineStorageCoordinator.AddChip(b, icon, Storage.ItemLabel(id), "点击移除本条件", remove);
        }
        private static void Protection(CustomUIBuilder b)
        {
            b.AddHeader("不参与整理的物品");
            b.AddLabel("这里保护的是整个物品种类；只想保护某一件，请用游戏的固定标记。局部排除请到对应去向编辑。");
            b.AddButton(picking && pickProtected ? "停止点选" : "点选物品加入全局保护", () => TogglePick(null, true));
            foreach (string id in Storage.ProtectedIds())
            {
                string itemId = id;
                b.BeginRow(8, TextAnchor.MiddleLeft).AddLabel(Storage.ItemLabel(id));
                b.AddButton("移除保护", () => { var list = Storage.ProtectedIds(); list.Remove(itemId); Storage.SaveProtected(list); Render(); }).End();
            }
        }
        private static void PreviewPanel(CustomUIBuilder b)
        {
            b.AddHeader("整批归仓预览");
            b.AddLabel("按当前去向顺序共同计算空间和补货库存；不会实际搬动物品。更改库存或规则后需重新计算。");
            b.AddButton(Runner.Busy ? "正在计算…" : "重新计算这一批", () => { StopPick(); Runner.Preview(); Render(); }); b.Last.SetInteractable(!Runner.Busy);
            RouteReport r = Runner.Report;
            if (r == null || r.Scene != owner || r.Save != save) return;
            if (r.Preview && (r.Revision != Storage.Revision || !r.Options.Same(Settings.StockSnapshot()))) { b.AddWarning("方案或补货参数已修改，上次预览已过期。请重新计算。"); return; }
            b.AddLabel(r.Summary);
            if (!r.Complete) return;
            foreach (RouteItem item in r.Items)
            {
                RouteItem row = item;
                b.BeginPanel(-1, -1, TextAnchor.UpperLeft, 8, 4, null).AddHeader(row.Facts.Name + " ×" + row.Units);
                foreach (var receipt in r.Receipts.Where(x => x.Item == row))
                    b.AddLabel((receipt.Target == null ? "保留" : receipt.Target.Name) + "：" + receipt.Reason + (receipt.Moved > 0 ? " ×" + receipt.Moved : ""));
                b.End();
            }
        }
        internal static void ReportChanged() { if (IsOpen && view == "preview") Render(); }
        private static void TogglePick(FilterNode group, bool protection)
        {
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
            if (!IsOpen || owner != EmporiumEntry.Instance || save != PlayerStore.Instance || wasStore != Storage.InStore) { Close(); return; }
            if (!picking) return;
            if (Input.GetKeyDown(KeyCode.Escape) || KeyBindHelper.GetKeyDown("secondary_click")) { StopPick(); Render(); return; }
            if (ItemTooltipHandler.current != null) ItemTooltipHandler.current.Disable();
            if (Time.frameCount <= pickFrame || (StoreUIManager.Instance != null && StoreUIManager.Instance.hoveringStoreUI)) return;
            GameItem hit = RenderHandler.RaycastElement<GameItem>(Input.mousePosition, null);
            bool valid = hit != null && GeneralHelper.IsItemEffectivelyOwned(hit) && (hit.contentWindow == null || !hit.contentWindow.isLocked);
            status.SetText(valid ? "点击加入：" + hit.GetDisplayName(false) : "左键点选自己的物品，右键或 Escape 结束。");
            if (!valid || !Input.GetMouseButtonDown(0)) return;
            Storage.RememberItem(hit);
            if (pickProtected) { var list = Storage.ProtectedIds(); if (!list.Contains(hit.identifier)) list.Add(hit.identifier); Storage.SaveProtected(list); Render(); }
            else if (pickGroup != null) AddNode(pickGroup, new FilterNode { Kind = "item", Value = hit.identifier });
        }
        internal static void Close() { StopPick(); var old = window; Clear(); if (old != null && old.IsAlive) old.Close(); }
        private static void Clear() { StopPick(); window = null; host = null; status = null; entries = null; selected = null; owner = null; save = null; icons.Clear(); }
        internal static void Notice(string text)
        {
            Core.Warn(text); if (CustomUIManager.Instance == null) return;
            CustomUIManager.Window(Core.Id + ".notice", "智能归仓", CustomUIManager.LAYER_OVERLAY)
                .SetSize(640, 260).Center().AddLabel(text).AddCloseButton(null, "close").Show();
        }
    }
}
