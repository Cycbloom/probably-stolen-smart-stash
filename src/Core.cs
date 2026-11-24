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
            Log("v0.4.1 已启用；冰箱分区增值归仓与统一售货机补货设置。");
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
            catch (Exception e) { Runner.Cancel(); Editor.StopPick(); Core.Warn("操作已停止：" + e); }
        }
    }

    internal static class Settings
    {
        private static ConfigEntry<string> stashKey, configKey;
        private static ConfigEntry<bool> crateOutput, vendingEnabled;
        internal static KeyCode StashKey { get { return ParseKey(stashKey.Value, KeyCode.Tab); } }
        internal static KeyCode ConfigKey { get { return ParseKey(configKey.Value, KeyCode.BackQuote); } }
        internal static bool CrateOutput { get { return crateOutput.Value; } }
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
            stashKey = c.Define("keybind", "Tab", Section, () => "归仓快捷键（键名）", null, () => "默认 Tab，可在游戏按键设置中重新绑定。", false);
            configKey = c.Define("configkey", "BackQuote", Section, () => "配置快捷键（键名）", null, () => "默认 BackQuote（`，反引号）；配置鼠标指向的储藏区。", false);
            crateOutput = c.Define("crateoutput", true, Section, () => "自动整理已开锁物资箱", () => "不用单独设置物资箱；上锁箱子不会搬运。", false);
            vendingEnabled = c.Define("vending", true, Section, () => "售货机收益优先补货", () => "只影响本模组归仓，关闭后售货机按普通输入位置处理。", false);
            ModHelper.AddGameOptionKeyBind(Core.Id, ModHelper.OPTION_SECTION_KEYBIND, "stash_key", () => "智能归仓", () => StashKey, v => stashKey.Set(v.ToString()), () => "执行本场景内的归仓。原版一键归仓同时启用时，新版暂停搬运。");
            ModHelper.AddGameOptionKeyBind(Core.Id, ModHelper.OPTION_SECTION_KEYBIND, "config_key", () => "配置储藏区用途", () => ConfigKey, v => configKey.Set(v.ToString()), () => "鼠标指向一个储藏区，选择这里存什么。没有指向时打开储藏区总览。");
            ModHelper.AddGameOptionSection(Core.Id, "stock", () => "智能归仓 · 售货机补货");
            Slider("min_score", "最低边际分数", () => Minimum, v => Minimum = v, 500, false);
            Slider("rel_floor", "相对下界（%）", () => Relative, v => Relative = v, 100, true);
            Slider("cap_low", "低系数同类上限（0=不限）", () => LowCap, v => LowCap = Mathf.RoundToInt(v), 9, true);
            Slider("cap_high", "高系数同类上限（0=不限）", () => HighCap, v => HighCap = Mathf.RoundToInt(v), 9, true);
            ModHelper.AddDebugFunction(Core.Id, ModHelper.DEBUG_CATEGORY_SPECIAL, "Smart Stash: Last Run", () => Core.Log(Runner.LastSummary), false);
        }
        private static void Slider(string key, string label, Func<float> get, Action<float> set, float max, bool whole)
        {
            ModHelper.AddGameOptionSlider(Core.Id, "stock", key, () => label, get, v =>
            {
                v = Mathf.Clamp(v, 0, max); set(v); SaveStock(StockSnapshot());
            }, 0, max, whole, () => "边际分 = 售价 × 类别系数 × 0.5^机内同类件数。低系数 ≤0.5 默认1件，高系数默认2件；含机内已有库存。相对下界与绝对下界取较大值。随存档保存。");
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
