using HarmonyLib;
using UnityEngine;

namespace SmartStash
{
    // The loader installs attribute patches. Every entry checks Enabled for hot disable.
    [HarmonyPatch(typeof(ItemContextHandler), "TryOpenSortMenu")]
    internal static class MenuOpenPatch
    {
        private static void Postfix(bool __result, PixelWindow ___sortWindow, GameGridInventory ___currentInventory)
        {
            if (!Core.Enabled || !__result) return;
            try { MenuButton.Attach(___sortWindow, ___currentInventory); }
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
        private static PixelElement original;
        private static GridPixelElement wrapper;
        private static RichTextElement button;
        internal static bool IsButton(RichTextElement value) { return value != null && value == button; }
        internal static void Attach(PixelWindow target, GameInventory grid)
        {
            Grid = grid;
            if (target == null || target.handler == null || target.childElement == null) return;
            if (window == target && target.childElement == wrapper && button != null && button.handler != null) return;
            Remove(); Grid = grid; window = target; original = target.childElement;
            button = new RichTextElement(false, -1, -1, true).SetText("智能归仓配置", 10000, (RenderHandler.ColorPalette)8624059);
            button.handler.gameObject.name = "SmartStash.MenuButton";
            foreach (Transform child in button.handler.gameObject.GetComponentsInChildren<Transform>(true)) child.gameObject.tag = "ContextMenuNode";
            // Wrap the native grid instead of changing its private arrays or padding.
            wrapper = new GridPixelElement(1, 2, false).SetSpacing(0, 4);
            target.Detach(original);
            wrapper.AttachPos(original, 0, 0); wrapper.AttachPos(button, 0, 1);
            target.Attach(wrapper); target.Validate();
        }
        internal static void Remove()
        {
            if (window != null && window.handler != null && window.childElement == wrapper && original != null)
            {
                window.Detach(wrapper); wrapper.Detach(original); window.Attach(original); window.Validate();
            }
            if (wrapper != null && wrapper.handler != null) Object.Destroy(wrapper.handler.gameObject);
            window = null; original = null; wrapper = null; button = null; Grid = null;
        }
    }
}
