using HarmonyLib;
using UnityEngine;

namespace SmartStash
{
    [HarmonyPatch(typeof(KeyBindHelper), nameof(KeyBindHelper.KeyName))]
    internal static class HotkeyLabels
    {
        [HarmonyPrefix]
        private static bool ShowBackQuoteSymbol(KeyCode __0, ref string __result)
        {
            if (!Core.Enabled || __0 != KeyCode.BackQuote) return true;
            __result = "`";
            return false;
        }
    }
}
