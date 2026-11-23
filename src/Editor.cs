using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SmartStash
{
    internal static class Editor
    {
        private static CustomUIWindow window;
        private static GameInventory grid;
        private static Rule rule;
        private static RectTransform chips;
        private static CustomUIElement keywordInput, pickButton, status;
        private static EmporiumEntry owner;
        private static PlayerStore save;
        private static bool wasStore, picking, tooltipDisabled;
        private static int pickFrame;
        private static readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>();
        internal static bool Picking { get { return picking; } }
        internal static bool IsOpen { get { return window != null && window.IsAlive && window.IsVisible; } }

        internal static void Open(GameInventory target)
        {
            if (!Core.Enabled || target == null || CustomUIManager.Instance == null) return;
            if (Runner.Busy) { Notice("归仓正在执行，请等待完成后再配置。"); return; }
            if (Storage.Key(target) == null) { Notice("这个临时格子没有可持久保存的标识。"); return; }
            Close();
            Storage.Migrate(); Settings.LoadStock();
            grid = target; rule = Storage.Read(target); owner = EmporiumEntry.Instance; save = PlayerStore.Instance; wasStore = Storage.InStore;
            CustomUIBuilder b = CustomUIManager.Window(Core.Id + ".rules", "智能归仓 · " + Storage.Name(target), CustomUIManager.LAYER_OVERLAY);
            window = b.GetWindow();
            b.SetSize(860, 730).Center().SetDraggable(true).SetCloseOnEscape(true).OnClose(Clear);
            b.BeginScrollFlexible(0);
            if (Core.LegacyRunning) b.AddWarning("原版一键归仓仍在运行；新版可编辑配置，搬运暂不执行。切换时请停用原版及两个伴随补丁。");
            b.BeginPanel(-1, -1, TextAnchor.UpperLeft, 10, 6, "participation");
            b.AddHeader("参与方式");
            b.AddToggle("作为输出方（从这里取出）", rule.Output, v => { rule.Output = v; Persist(); });
            b.AddToggle("作为输入方（向这里放入）", rule.Input, v => { rule.Input = v; Persist(); });
            b.AddLabel("可以同时输入和输出。只搬运本场景内自己的物品；固定物品、上锁容器和正在参与归仓的容器本体会保留。");
            b.End();
            b.BeginPanel(-1, -1, TextAnchor.UpperLeft, 10, 6, "priority");
            b.AddHeader("优先级");
            b.AddInput("整数；越高越先接收", rule.Priority.ToString(), text =>
            {
                int value;
                if (int.TryParse(text, out value)) { rule.Priority = value; Persist(); }
            });
            b.End();
            b.BeginPanel(-1, -1, TextAnchor.UpperLeft, 10, 6, "types");
            b.AddHeader("物品类型");
            b.AddLabel("点击循环：不限制此类型 → 勾选归入 → × 排除。排除优先，只影响这个位置。");
            b.BeginGrid(4, 185, 30, 5);
            foreach (string type in CollectTypes(rule))
            {
                string t = type;
                string name = TypeName(t);
                int state = rule.ExcludedTypes.Contains(t) ? 2 : rule.Types.Contains(t) ? 1 : 0;
                CustomUIElement cell = null;
                b.AddToggle(state == 2 ? "× " + name : name, state == 1, ignored =>
                {
                    state = (state + 1) % 3;
                    rule.Types.Remove(t); rule.ExcludedTypes.Remove(t);
                    if (state == 1) rule.Types.Add(t);
                    if (state == 2) rule.ExcludedTypes.Add(t);
                    cell.SetBool(state == 1, false).SetText(state == 2 ? "× " + name : name); Persist();
                }, "type_" + t);
                cell = b.Last;
                cell.SetTooltip(t);
            }
            b.End().End();
            b.BeginPanel(-1, -1, TextAnchor.UpperLeft, 10, 6, "keywords");
            b.AddHeader("关键词");
            CustomUIElement mode = null;
            b.AddToggle(rule.Or ? "与类型：或（任一条件满足）" : "与类型：且（两类条件都需满足）", rule.Or, v =>
            { rule.Or = v; mode.SetText(v ? "与类型：或（任一条件满足）" : "与类型：且（两类条件都需满足）"); Persist(); });
            mode = b.Last;
            b.AddInput("关键词（逗号或分号分隔；同组内任意命中）", string.Join(", ", rule.Keywords.ToArray()), text =>
            { rule.Keywords = Rule.Split(text); Persist(); RebuildChips(); }, "keywords");
            keywordInput = b.Last;
            b.AddToggle("关键词匹配全部内容（名称、ID、简介、类型和标签）", rule.AllText, v => { rule.AllText = v; Persist(); });
            b.BeginRow(8, TextAnchor.MiddleLeft);
            b.AddButton("＋ 点选物品加入", TogglePick); pickButton = b.Last;
            b.AddButton("清空关键词", () => { rule.Keywords.Clear(); UpdateKeywords(); });
            b.End();
            b.BeginColumn(6, TextAnchor.UpperLeft); chips = b.CurrentContainer; b.End();
            b.AddLabel("点选时可拖开此窗口，连续左键选自己的物品；右键或 Escape 结束点选。点击物品块移除。");
            b.End();
            b.BeginPanel(-1, -1, TextAnchor.UpperLeft, 10, 6, "exclusions");
            b.AddHeader("排除关键词");
            b.AddInput("命中后不进入此位置；留空则只使用类型 ×", string.Join(", ", rule.ExcludedKeywords.ToArray()), text =>
            { rule.ExcludedKeywords = Rule.Split(text); Persist(); });
            b.AddToggle("排除关键词匹配全部内容", rule.ExcludeAllText, v => { rule.ExcludeAllText = v; Persist(); });
            b.AddLabel("排除条件也使用上方的且/或开关。正向条件全空＝接收所有；排除条件全空＝不排除任何物品。");
            b.End();
            if (Vending.Machine(grid) != null)
                b.AddLabel("此位置是售货机。启用收益补货后，会跨输出箱统一比较货物；阈值与同类上限在设置 → 模组 → 智能归仓中调整。");
            b.End();
            b.AddLabel("改动即时保存到当前存档；原版规则保留。", "status"); status = b.Last;
            b.BeginRow(10, TextAnchor.MiddleCenter);
            b.AddButton("应用设置", () => { Persist(); StopPick(); });
            b.AddButton("关闭", Close); b.End();
            b.Show(); RebuildChips();
        }

        private static void Persist()
        {
            if (grid == null || rule == null) return;
            Storage.Save(grid, rule);
            if (status != null && status.IsAlive) status.SetText("设置已保存；下次归仓使用当前规则。");
        }
        private static List<string> CollectTypes(Rule r)
        {
            var types = new HashSet<string>(r.Types.Concat(r.ExcludedTypes), StringComparer.Ordinal);
            foreach (GameItem item in EmporiumEntry.Instance.GetAllItems())
                foreach (string type in item.GetGameItemType()) types.Add(type);
            // Include the game's catalog, including types not currently owned.
            foreach (string type in TypeHelperTypes()) types.Add(type);
            types.Remove("PAWN_TICKET_ID");
            return new[] { "PAWN_TICKET_ID" }.Concat(types.OrderBy(TypeName, StringComparer.Ordinal)).ToList();
        }
        private static IEnumerable<string> TypeHelperTypes()
        {
            return TypeHelper.ALL_TYPES_LIST;
        }
        private static string TypeName(string type)
        {
            if (type == "PAWN_TICKET_ID") return "典当中";
            string label = TypeHelper.GetTypeDisplayName(type);
            return string.IsNullOrEmpty(label) || label.StartsWith("type_", StringComparison.Ordinal) ? type : label;
        }
        private static void UpdateKeywords()
        {
            if (keywordInput != null) keywordInput.SetString(string.Join(", ", rule.Keywords.ToArray()), false);
            Persist(); RebuildChips();
        }
        private static void RebuildChips()
        {
            if (chips == null || !IsOpen || rule == null) return;
            CustomUIBuilder.ClearContainer(chips);
            CustomUIBuilder b = new CustomUIBuilder(CustomUIManager.Instance, window, chips);
            b.BeginGrid(4, 170, 124, 6);
            foreach (string word in rule.Keywords.ToArray())
            {
                string keyword = word;
                Sprite icon;
                if (!icons.TryGetValue(keyword, out icon))
                {
                    GameItem item = EmporiumEntry.Instance.GetAllItems().FirstOrDefault(i => i.GetDisplayName(false) == keyword || i.identifier == keyword);
                    icon = item == null ? null : ResolveIcon(item);
                    if (icon != null) icons[keyword] = icon;
                }
                Action remove = () => { rule.Keywords.Remove(keyword); UpdateKeywords(); };
                if (icon != null) MachineStorageCoordinator.AddChip(b, icon, keyword, "点击移除：" + keyword, remove);
                else b.AddButton(keyword + " ×", remove);
            }
            b.End(); CustomUIBuilder.RebuildLayout(chips);
        }
        private static Sprite ResolveIcon(GameItem item)
        {
            if (item.useSpriteFromMod)
            {
                foreach (LoadedMod mod in ModLoader.Mods)
                {
                    Sprite result;
                    if (mod.Sprites != null && mod.Sprites.TryGetValue(item.spritePath, out result)) return result;
                }
                return null;
            }
            return RenderHandler.LoadFromAtlas(item.spriteAtlasPath, item.spritePath);
        }
        private static void TogglePick()
        {
            if (picking) { StopPick(); return; }
            picking = true; pickFrame = Time.frameCount;
            window.closeOnEscape = false;
            pickButton.SetText("停止点选");
            if (ItemTooltipHandler.current != null) { ItemTooltipHandler.current.Disable(); tooltipDisabled = true; }
        }
        internal static void StopPick()
        {
            picking = false;
            if (tooltipDisabled && ItemTooltipHandler.current != null) ItemTooltipHandler.current.Enable();
            tooltipDisabled = false;
            if (window != null) window.closeOnEscape = true;
            if (pickButton != null && pickButton.IsAlive) pickButton.SetText("＋ 点选物品加入");
        }
        internal static void Tick()
        {
            if (grid == null) return;
            if (!IsOpen || owner != EmporiumEntry.Instance || save != PlayerStore.Instance || wasStore != Storage.InStore)
            { Close(); return; }
            if (!picking) return;
            if (Input.GetKeyDown(KeyCode.Escape) || KeyBindHelper.GetKeyDown("secondary_click")) { StopPick(); return; }
            if (ItemTooltipHandler.current != null) ItemTooltipHandler.current.Disable();
            if (Time.frameCount <= pickFrame || (StoreUIManager.Instance != null && StoreUIManager.Instance.hoveringStoreUI)) return;
            GameItem hit = RenderHandler.RaycastElement<GameItem>(Input.mousePosition, null);
            bool valid = hit != null && GeneralHelper.IsItemEffectivelyOwned(hit) && (hit.contentWindow == null || !hit.contentWindow.isLocked);
            if (status != null) status.SetText(valid ? "点击加入关键词：" + hit.GetDisplayName(false) : "左键点选自己的物品，右键结束点选。");
            if (valid && Input.GetMouseButtonDown(0))
            {
                string name = hit.GetDisplayName(false);
                if (!string.IsNullOrEmpty(name) && !rule.Keywords.Contains(name))
                {
                    rule.Keywords.Add(name);
                    Sprite icon = ResolveIcon(hit); if (icon != null) icons[name] = icon;
                    UpdateKeywords();
                }
            }
        }
        internal static void Close()
        {
            StopPick();
            CustomUIWindow old = window;
            Clear();
            if (old != null && old.IsAlive) old.Close();
        }
        private static void Clear()
        {
            StopPick(); window = null; grid = null; rule = null; owner = null; save = null;
            chips = null; keywordInput = pickButton = status = null;
            icons.Clear();
        }
        internal static void Notice(string text)
        {
            Core.Warn(text);
            if (CustomUIManager.Instance == null) return;
            var b = CustomUIManager.Window(Core.Id + ".notice", "智能归仓", CustomUIManager.LAYER_OVERLAY);
            b.SetSize(620, 240).Center().AddLabel(text).AddCloseButton(null, "close").Show();
        }
    }
}
