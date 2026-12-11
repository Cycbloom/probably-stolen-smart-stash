using HarmonyLib;
using System;
using System.Reflection;
using UnityEngine;

namespace SmartStash
{
    // The loader installs attribute patches. Every entry checks Enabled for hot disable.
    [HarmonyPatch(typeof(ItemContextHandler), "TryOpenSortMenu")]
    internal static class MenuOpenPatch
    {
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void BeforeOpen()
        { try { MenuButton.Remove(); } catch (Exception e) { Core.Warn("归仓菜单清理失败：" + e.Message); } }
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Postfix(bool __result, PixelWindow ___sortWindow, GameGridInventory ___currentInventory, RichTextElement ___buttonSortBigStart, RenderHandler.ColorPalette ___textColor)
        {
            if (!Core.Enabled || !__result) return;
            try { MenuButton.Attach(___sortWindow, ___currentInventory, ___buttonSortBigStart, ___textColor); }
            catch (System.Exception e) { Core.Warn("归仓菜单入口失败；可使用配置快捷键：" + e.Message); }
        }
    }
    [HarmonyPatch(typeof(ItemContextHandler), "TriggerButton")]
    internal static class MenuClickPatch
    {
        private static bool Prefix(RichTextElement __0, PixelWindow ___sortWindow)
        {
            if (!Core.Enabled || !MenuButton.IsButton(__0)) return true;
            GameInventory grid = MenuButton.Grid;
            if (___sortWindow != null) ___sortWindow.Hide();
            Editor.Open(grid);
            return false;
        }
    }
    internal static class MenuButton
    {
        internal static GameInventory Grid;
        private static PixelWindow window;
        private static GridPixelElement menu;
        private static RichTextElement button;
        private static int addedRow = -1;
        internal static bool IsButton(RichTextElement value) { return value != null && value == button; }
        internal static void Attach(PixelWindow target, GameInventory grid, RichTextElement template, RenderHandler.ColorPalette color)
        {
            if (target == null || target.handler == null || template == null) return;
            var root = target.childElement as GridPixelElement;
            if (root == null || root.gridWidth != 1) return;
            Remove(); Grid = grid; window = target; menu = root;
            button = new RichTextElement(false, -1, -1, true).SetText(Loc.Get("menu_config"), 10000, color);
            MenuRows.CopyPadding(template, button);
            button.SetFixedSize(Math.Max(root.widthPixels, template.widthPixels), template.heightPixels);
            button.handler.gameObject.name = "SmartStash.MenuButton";
            foreach (Transform child in button.handler.gameObject.GetComponentsInChildren<Transform>(true)) child.gameObject.tag = "ContextMenuNode";
            // Keep the exact root and existing row identities used by other sort-menu mods.
            try
            {
                addedRow = MenuRows.Grow(root);
                if (!root.AttachPos(button, 0, addedRow)) throw new InvalidOperationException("无法附加归仓菜单项。");
                target.Validate();
            }
            catch { Remove(); throw; }
        }
        internal static void Remove()
        {
            try
            {
                if (menu != null && button != null)
                {
                    var tail = menu.gridHeight > 0 ? menu.GetElement(0, menu.gridHeight - 1) : null;
                    bool last = menu.gridHeight > 1 && (tail == button || (addedRow == menu.gridHeight - 1 && tail == null));
                    menu.Detach(button);
                    if (last) MenuRows.TrimLast(menu);
                    if (window != null && window.handler != null && window.childElement == menu) window.Validate();
                }
            }
            finally
            {
                if (button != null && button.handler != null) UnityEngine.Object.Destroy(button.handler.gameObject);
                window = null; menu = null; button = null; Grid = null; addedRow = -1;
            }
        }
    }
    internal static class MenuRows
    {
        private static readonly FieldInfo Elements = AccessTools.Field(typeof(GridPixelElement), "childElements");
        private static readonly FieldInfo Inners = AccessTools.Field(typeof(GridPixelElement), "childInners");
        private static readonly FieldInfo Sizes = AccessTools.Field(typeof(GridPixelElement), "childMinimumSize");
        private static readonly FieldInfo Height = AccessTools.Field(typeof(GridPixelElement), "gridHeight");
        internal static int Grow(GridPixelElement grid)
        {
            if (grid.gridWidth != 1 || grid.gridHeight < 1 || grid.gridHeight >= 64) throw new InvalidOperationException("菜单结构不支持附加行。");
            int row = grid.gridHeight; Resize(grid, row + 1); return row;
        }
        internal static void TrimLast(GridPixelElement grid) { Resize(grid, grid.gridHeight - 1); }
        private static void Resize(GridPixelElement grid, int rows)
        {
            var elements = (PixelElement[])Elements.GetValue(grid); var inners = (TreeNodeRender[])Inners.GetValue(grid);
            var sizes = ((int, int)[])Sizes.GetValue(grid); int oldRows = grid.gridHeight;
            if (rows < 1 || elements == null || inners == null || sizes == null || elements.Length != oldRows || inners.Length != oldRows || sizes.Length != oldRows)
                throw new InvalidOperationException("菜单行数据不一致。");
            var nextElements = new PixelElement[rows]; var nextInners = new TreeNodeRender[rows]; var nextSizes = new (int, int)[rows];
            int count = Math.Min(rows, oldRows); Array.Copy(elements, nextElements, count); Array.Copy(inners, nextInners, count); Array.Copy(sizes, nextSizes, count);
            try { Elements.SetValue(grid, nextElements); Inners.SetValue(grid, nextInners); Sizes.SetValue(grid, nextSizes); Height.SetValue(grid, rows); }
            catch { Elements.SetValue(grid, elements); Inners.SetValue(grid, inners); Sizes.SetValue(grid, sizes); Height.SetValue(grid, oldRows); throw; }
        }
        internal static void CopyPadding(RichTextElement source, RichTextElement target)
        {
            target.SetPadding(Padding(source, "leftPadding"), Padding(source, "rightPadding"), Padding(source, "topPadding"), Padding(source, "bottomPadding"));
        }
        private static int Padding(RichTextElement source, string name) { return (int)AccessTools.Field(typeof(RichTextElement), name).GetValue(source); }
    }
}
