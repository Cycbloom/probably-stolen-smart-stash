namespace SmartStash
{
    internal enum ColdZone { None, Chill, Freeze }
    internal static class Fridge
    {
        internal static ColdZone Zone(GameInventory grid)
        {
            if (grid == null) return ColdZone.None;
            GameItem parent = grid.GetParentItem();
            if (parent == null || !parent.IsTag(MachineFridge.FRIDGE_TAG)) return ColdZone.None;
            if (MachineFridge.GetChillZone(parent) == grid) return ColdZone.Chill;
            if (MachineFridge.GetFreezeZone(parent) == grid) return ColdZone.Freeze;
            return ColdZone.None;
        }
        internal static int Bonus(GameItem item, ColdZone zone)
        {
            if (zone == ColdZone.None || !MachineFridge.MayZoneAcceptItem(item)) return 0;
            if (zone == ColdZone.Chill)
                return MachineFridge.IsChillable(item) || MachineFridge.IsSpirit(item) ? MachineFridge.CHILLED_VALUE_BONUS : 0;
            if (MachineFridge.IsFreezable(item)) return MachineFridge.FROZEN_VALUE_BONUS;
            if (MachineFridge.IsSpirit(item)) return MachineFridge.ICE_COLD_VALUE_BONUS;
            // The native cycle chills qualifying beverages in either zone.
            return MachineFridge.IsChillable(item) ? MachineFridge.CHILLED_VALUE_BONUS : 0;
        }
        internal static bool Smart(GameInventory grid)
        { return Zone(grid) != ColdZone.None && ModHelper.GetModData(Core.Id, "cold:" + Storage.Key(grid), "smart") != "custom"; }
        internal static void SetSmart(GameInventory grid, bool smart)
        { Storage.SaveSetting("cold:" + Storage.Key(grid), smart ? "smart" : "custom"); }
        internal static string Name(ColdZone zone) { return zone == ColdZone.Chill ? Loc.Get("fridge_chill") : Loc.Get("fridge_freeze"); }
        internal static int Bonus(RouteItem item, ColdZone zone)
        { return zone == ColdZone.Chill ? item.ChillBonus : zone == ColdZone.Freeze ? item.FreezeBonus : 0; }
        private static bool Active(GameItem item, string id)
        {
            ItemFeature feature = item.FindItemFeatureByID(id);
            return feature != null && !feature.isDisabled && feature.GetCurrentValueMod() > 0;
        }
        internal static bool Ready(GameItem item, ColdZone zone)
        {
            if (zone != ColdZone.None && Bonus(item, zone) <= 0) return false;
            if (zone == ColdZone.Chill) return Active(item, MachineFridge.CHILLED_FEATURE_ID);
            if (zone == ColdZone.Freeze)
            {
                if (MachineFridge.IsFreezable(item)) return Active(item, MachineFridge.FROZEN_FEATURE_ID);
                if (MachineFridge.IsSpirit(item)) return Active(item, MachineFridge.ICE_COLD_FEATURE_ID);
                return Active(item, MachineFridge.CHILLED_FEATURE_ID);
            }
            return (Bonus(item, ColdZone.Chill) > 0 && Active(item, MachineFridge.CHILLED_FEATURE_ID)) ||
                (MachineFridge.IsFreezable(item) && Active(item, MachineFridge.FROZEN_FEATURE_ID)) ||
                (MachineFridge.IsSpirit(item) && Active(item, MachineFridge.ICE_COLD_FEATURE_ID));
        }
    }
}
