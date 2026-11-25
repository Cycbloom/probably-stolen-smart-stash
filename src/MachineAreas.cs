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
            var row = owner.contentWindow.childElement as MachineryPanelRow;
            if (row == null) return "";
            foreach (var panel in row.Panels)
            {
                var stores = new List<GraphNodeStorage>(); panel.CollectStorage(stores);
                if (stores.Contains(grid)) return panel.role ?? "";
            }
            return "";
        }
        internal static bool Input(GameInventory grid) { string role = Role(grid); return role == "input" || role == "ingredients"; }
        internal static bool Output(GameInventory grid) { return Role(grid) == "output"; }
        internal static string Label(string role)
        {
            switch (role) { case "input": return "加工原料区"; case "ingredients": return "酿造原料区"; case "output": return "产物输出区"; case "module": return "模组区"; case "power": return "电源区"; default: return ""; }
        }
    }
}
