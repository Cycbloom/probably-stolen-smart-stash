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
        internal static bool FurnaceInput(GameInventory grid)
        {
            if (!Input(grid)) return false;
            GameItem owner = grid.GetParentItem();
            return owner != null && owner.identifier == "furnace";
        }
        internal static string Label(string role)
        {
            switch (role) { case "input": return Loc.Get("machine_input"); case "ingredients": return Loc.Get("machine_ingredients"); case "output": return Loc.Get("machine_output"); case "module": return Loc.Get("machine_module"); case "power": return Loc.Get("machine_power"); default: return ""; }
        }
    }
}
