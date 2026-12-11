using System;
using UnityEngine;

namespace SmartStash
{
    public sealed class Core : IMod
    {
        internal const string Id = "local.smart_stash";
        internal const string LegacyId = "sdjybn.onekeystash";
        internal static bool Enabled;
        internal static ModLog Logger;
        private static GameObject driver;
        public void Init(ModManifest manifest) { Logger = new ModLog(manifest); }
        public void OnEnable()
        {
            if (Enabled) return;
            Enabled = true;
            Settings.Register();
            ModHook.OnGameLoadedNormal += Loaded;
            driver = new GameObject("SmartStash.Driver");
            UnityEngine.Object.DontDestroyOnLoad(driver);
            driver.AddComponent<Driver>();
            Log("Smart Stash enabled.");
        }
        public void OnDisable()
        {
            Enabled = false;
            ModHook.OnGameLoadedNormal -= Loaded;
            Runner.Clear(); Editor.Close(); MenuButton.Remove();
            ModHelper.RemoveGameOptions(Id); ModHelper.RemoveDebugFunctions(Id);
            if (driver != null) UnityEngine.Object.Destroy(driver);
            driver = null;
        }
        private static void Loaded() { Runner.Clear(); Editor.Close(); Storage.Migrate(); Settings.LoadStock(); }
        internal static void Log(string message) { if (Logger != null) Logger.Log(message); }
        internal static void Warn(string message) { if (Logger != null) Logger.Warning(message); }
        internal static bool LegacyRunning { get { return ModHelper.IsModRunning(LegacyId); } }
    }

    public sealed class Driver : MonoBehaviour
    {
        private void Update()
        {
            if (!Core.Enabled) return;
            try
            {
#if UI_SMOKE
                if (EmporiumEntry.Instance == null && Input.GetKeyDown(KeyCode.BackQuote)) { Editor.SmokePreview(); return; }
#endif
                Editor.Tick();
                Runner.Tick();
                if (KeyBindHelper.SuppressHotkeys || StoreUIManager.IsAnyTyping() || Editor.Picking) return;
                if (Settings.ConfigKey != KeyCode.None && Input.GetKeyDown(Settings.ConfigKey))
                {
                    GameInventory grid = RenderHandler.RaycastElement<GameInventory>(Input.mousePosition, null);
                    if (grid == null)
                    {
                        GameItem hit = RenderHandler.RaycastElement<GameItem>(Input.mousePosition, null);
                        if (hit != null) grid = hit.parentInventory;
                    }
                    Editor.Open(grid);
                }
                else if (Settings.StashKey != KeyCode.None && Input.GetKeyDown(Settings.StashKey)) Runner.Start();
            }
            catch (Exception e) { Runner.Cancel(); Editor.StopPick(); Core.Warn("Smart Stash stopped: " + e); }
        }
    }

    internal static class Settings
    {
        private static ConfigEntry<string> stashKey, configKey;
        private static ConfigEntry<bool> vendingEnabled;
        internal static KeyCode StashKey { get { return ParseKey(stashKey.Value, KeyCode.Tab); } }
        internal static KeyCode ConfigKey { get { return ParseKey(configKey.Value, KeyCode.BackQuote); } }
        internal static bool VendingEnabled { get { return vendingEnabled.Value; } }
        internal static float Minimum, Relative;
        internal static int LowCap = 1, HighCap = 2;
        internal static StockOptions StockSnapshot()
        { return new StockOptions { Enabled = VendingEnabled, Minimum = Minimum, Relative = Relative, LowCap = LowCap, HighCap = HighCap }; }
        private const string Section = "智能归仓 Smart Stash";
        private static KeyCode ParseKey(string text, KeyCode fallback)
        {
            KeyCode value; return Enum.TryParse<KeyCode>(text, true, out value) ? value : fallback;
        }
        internal static void Register()
        {
            ModConfig c = ModHelper.GetConfig(Core.Id);
            stashKey = c.Define("keybind", "Tab", Section, () => Loc.Get("key_sort"), null, () => Loc.Get("key_sort_help"), false);
            configKey = c.Define("configkey", "BackQuote", Section, () => Loc.Get("key_config"), null, () => Loc.Get("key_config_help"), false);
            vendingEnabled = c.Define("vending", true, Section, () => Loc.Get("option_vending"), () => Loc.Get("option_vending_help"), false);
            ModHelper.AddGameOptionKeyBind(Core.Id, ModHelper.OPTION_SECTION_KEYBIND, "stash_key", () => Loc.Get("title"), () => StashKey, v => stashKey.Set(v.ToString()), () => Loc.Get("option_sort_help"));
            ModHelper.AddGameOptionKeyBind(Core.Id, ModHelper.OPTION_SECTION_KEYBIND, "config_key", () => Loc.Get("option_config"), () => ConfigKey, v => configKey.Set(v.ToString()), () => Loc.Get("option_config_help"));
            ModHelper.AddGameOptionSection(Core.Id, "stock", () => Loc.Get("option_vending_title"));
            Slider("min_score", Loc.Get("option_min"), () => Minimum, v => Minimum = v, 500, false);
            Slider("rel_floor", Loc.Get("option_relative"), () => Relative, v => Relative = v, 100, true);
            Slider("cap_low", Loc.Get("option_low"), () => LowCap, v => LowCap = Mathf.RoundToInt(v), 9, true);
            Slider("cap_high", Loc.Get("option_high"), () => HighCap, v => HighCap = Mathf.RoundToInt(v), 9, true);
            ModHelper.AddDebugFunction(Core.Id, ModHelper.DEBUG_CATEGORY_SPECIAL, "Smart Stash: Last Run", () => Core.Log(Runner.LastSummary), false);
        }
        private static void Slider(string key, string label, Func<float> get, Action<float> set, float max, bool whole)
        {
            ModHelper.AddGameOptionSlider(Core.Id, "stock", key, () => label, get, v =>
            {
                v = Mathf.Clamp(v, 0, max); set(v); SaveStock(StockSnapshot());
            }, 0, max, whole, () => Loc.Get("option_limits_help"));
        }
        internal static void SaveStock(StockOptions options)
        {
            Minimum = Mathf.Clamp((float)options.Minimum, 0, 500);
            Relative = Mathf.Clamp((float)options.Relative, 0, 100);
            LowCap = Mathf.Clamp(options.LowCap, 0, 9); HighCap = Mathf.Clamp(options.HighCap, 0, 9);
            SaveStockValue("min_score", Minimum); SaveStockValue("rel_floor", Relative);
            SaveStockValue("cap_low", LowCap); SaveStockValue("cap_high", HighCap);
        }
        private static void SaveStockValue(string key, float value)
        {
            if (ModHelper.GetModDataFloat(Core.Id, key, float.NaN) == value) return;
            ModHelper.SetModDataFloat(Core.Id, key, value); Storage.Revision++;
        }
        internal static void LoadStock()
        {
            Minimum = Mathf.Clamp(ModHelper.GetModDataFloat(Core.Id, "min_score", 0), 0, 500);
            Relative = Mathf.Clamp(ModHelper.GetModDataFloat(Core.Id, "rel_floor", 0), 0, 100);
            LowCap = Mathf.Clamp(Mathf.RoundToInt(ModHelper.GetModDataFloat(Core.Id, "cap_low", 1)), 0, 9);
            HighCap = Mathf.Clamp(Mathf.RoundToInt(ModHelper.GetModDataFloat(Core.Id, "cap_high", 2)), 0, 9);
        }
    }
}
