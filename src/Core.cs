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
            Log("Smart Stash & Stock enabled.");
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
                bool blocked = KeyBindHelper.SuppressHotkeys || StoreUIManager.IsAnyTyping() || Editor.Picking ||
                    (GameOptionUIManager.Instance != null && GameOptionUIManager.Instance.IsOpen);
                if (blocked)
                {
                    CounterStocking.Tick(false, true, Time.unscaledTime);
                    return;
                }
                KeyCode configKey = Settings.ConfigKey, sortKey = Settings.StashKey, stockKey = Settings.CounterKey;
                bool config = configKey != KeyCode.None && Input.GetKeyDown(configKey);
                bool sort = sortKey != KeyCode.None && Input.GetKeyDown(sortKey);
                bool stock = stockKey != KeyCode.None && Input.GetKeyDown(stockKey);
                CounterStocking.Tick(stock, config || sort, Time.unscaledTime);
                if (config)
                {
                    GameInventory grid = RenderHandler.RaycastElement<GameInventory>(Input.mousePosition, null);
                    GameItem hit = ItemPickInput.HoveredItem(Input.mousePosition);
                    if (grid == null && hit == null) hit = RenderHandler.RaycastElement<GameItem>(Input.mousePosition, null);
                    Editor.Open(MachineAreas.ConfigTarget(hit, grid));
                }
                else if (sort) Runner.Start();
            }
            catch (Exception e) { Runner.Cancel(); Editor.StopPick(); Core.Warn("Smart Stash & Stock stopped: " + e); }
        }
    }

    internal static class Settings
    {
        private static ConfigEntry<string> stashKey, configKey, counterKey;
        private static ConfigEntry<bool> vendingEnabled, counterRoundDownAutoDefault, counterPreferMarkupDefault, vendingHoldMarkupDefault, vendingRechillWarmDefault, vendingRecallMarkupDefault;
        private static ConfigEntry<int> counterCrimeDefault, counterRoundDownDefault, counterMarketDownDefault, counterMarketDownThresholdDefault;
        internal const string StashKeySetting = "keybind";
        internal const string ConfigKeySetting = "configkey";
        internal const string CounterKeySetting = "counter_keybind";
        internal const string CounterCrimeKey = "counter_crime_limit";
        internal const string CounterRoundDownKey = "counter_round_down_credits";
        internal const string CounterRoundDownAutoKey = "counter_round_down_auto";
        internal const string CounterMarketDownKey = "counter_market_down";
        internal const string CounterMarketDownThresholdKey = "counter_market_down_threshold";
        internal const string CounterPreferMarkupKey = "counter_prefer_markup";
        internal const string VendingHoldMarkupKey = "vending_hold_markup";
        internal const string VendingRechillWarmKey = "vending_rechill_warm";
        internal const string VendingRecallMarkupKey = "vending_recall_markup";
        internal const string LegacyCounterRoundDownKey = "counter_round_down_limit";
        private const int DefaultRoundDownCredits = 10;
        internal static KeyCode StashKey { get { return stashBinding.Read(stashKey?.Value, KeyCode.Tab); } }
        internal static KeyCode ConfigKey { get { return configBinding.Read(configKey?.Value, KeyCode.BackQuote); } }
        internal static int CounterCrimeLimit
        {
            get { return GetCounterLimit(CounterCrimeKey, counterCrimeDefault, 0); }
            set { SetCounterLimit(CounterCrimeKey, counterCrimeDefault, 0, value); }
        }
        private static int LegacyRoundDownLimit
        {
            get { return ModHelper.GetModDataInt(Core.Id, LegacyCounterRoundDownKey, int.MinValue); }
        }
        internal static bool CounterRoundDownAuto
        {
            get
            {
                int legacy = LegacyRoundDownLimit;
                bool fallback = legacy == int.MinValue ? counterRoundDownAutoDefault?.Value ?? true : legacy < 0;
                return ModHelper.GetModDataBool(Core.Id, CounterRoundDownAutoKey, fallback);
            }
            set
            {
                if (PlayerStore.Instance == null) counterRoundDownAutoDefault?.Set(value);
                else if (!ModHelper.HasModData(Core.Id, CounterRoundDownAutoKey) || CounterRoundDownAuto != value)
                    ModHelper.SetModDataBool(Core.Id, CounterRoundDownAutoKey, value);
            }
        }
        internal static int CounterRoundDownLimit
        {
            get
            {
                int legacy = LegacyRoundDownLimit;
                int fallback = legacy >= 0 ? legacy : counterRoundDownDefault?.Value ?? DefaultRoundDownCredits;
                return Math.Max(0, ModHelper.GetModDataInt(Core.Id, CounterRoundDownKey, fallback));
            }
            set { SetCounterLimit(CounterRoundDownKey, counterRoundDownDefault, 0, value); }
        }
        private static int GetCounterLimit(string key, ConfigEntry<int> fallback, int minimum)
        {
            int defaultValue = fallback?.Value ?? minimum;
            return Math.Max(minimum, ModHelper.GetModDataInt(Core.Id, key, defaultValue));
        }
        private static void SetCounterLimit(string key, ConfigEntry<int> fallback, int minimum, int value)
        {
            value = Math.Max(minimum, value);
            if (PlayerStore.Instance == null) fallback?.Set(value);
            else if (ModHelper.GetModDataInt(Core.Id, key, int.MinValue) != value) ModHelper.SetModDataInt(Core.Id, key, value);
        }
        internal static MarketDownPolicy CounterMarketDownPolicy
        {
            get
            {
                int fallback = counterMarketDownDefault?.Value ?? (int)MarketDownPolicy.Skip;
                return MarketEvents.ClampPolicy(ModHelper.GetModDataInt(Core.Id, CounterMarketDownKey, fallback));
            }
            set
            {
                int clamped = (int)MarketEvents.ClampPolicy((int)value);
                if (PlayerStore.Instance == null) counterMarketDownDefault?.Set(clamped);
                else if (ModHelper.GetModDataInt(Core.Id, CounterMarketDownKey, int.MinValue) != clamped)
                    ModHelper.SetModDataInt(Core.Id, CounterMarketDownKey, clamped);
            }
        }
        internal static int CounterMarketDownThreshold
        {
            get
            {
                int fallback = counterMarketDownThresholdDefault?.Value ?? 0;
                return MarketEvents.ClampThreshold(ModHelper.GetModDataInt(Core.Id, CounterMarketDownThresholdKey, fallback));
            }
            set
            {
                int clamped = MarketEvents.ClampThreshold(value);
                if (PlayerStore.Instance == null) counterMarketDownThresholdDefault?.Set(clamped);
                else if (ModHelper.GetModDataInt(Core.Id, CounterMarketDownThresholdKey, int.MinValue) != clamped)
                    ModHelper.SetModDataInt(Core.Id, CounterMarketDownThresholdKey, clamped);
            }
        }
        internal static bool CounterCigaretteLabels
        {
            get { return ModHelper.GetModDataBool(Core.Id, "counter_cigarette_labels", true); }
            set { SetSaveBool("counter_cigarette_labels", null, value, false); }
        }
        internal static bool CounterPreferMarkup
        {
            get { return ModHelper.GetModDataBool(Core.Id, CounterPreferMarkupKey, counterPreferMarkupDefault?.Value ?? true); }
            set { SetSaveBool(CounterPreferMarkupKey, counterPreferMarkupDefault, value, false); }
        }
        internal static bool VendingHoldMarkup
        {
            get { return ModHelper.GetModDataBool(Core.Id, VendingHoldMarkupKey, vendingHoldMarkupDefault?.Value ?? true); }
            set { SetSaveBool(VendingHoldMarkupKey, vendingHoldMarkupDefault, value, true); }
        }
        internal static bool VendingRechillWarm
        {
            get { return ModHelper.GetModDataBool(Core.Id, VendingRechillWarmKey, vendingRechillWarmDefault?.Value ?? true); }
            set { SetSaveBool(VendingRechillWarmKey, vendingRechillWarmDefault, value, true); }
        }
        internal static bool VendingRecallMarkup
        {
            get { return ModHelper.GetModDataBool(Core.Id, VendingRecallMarkupKey, vendingRecallMarkupDefault?.Value ?? true); }
            set { SetSaveBool(VendingRecallMarkupKey, vendingRecallMarkupDefault, value, true); }
        }
        private static void SetSaveBool(string key, ConfigEntry<bool> fallback, bool value, bool bumpRevision)
        {
            if (PlayerStore.Instance == null) fallback?.Set(value);
            else if (!ModHelper.HasModData(Core.Id, key) || ModHelper.GetModDataBool(Core.Id, key, !value) != value)
            {
                ModHelper.SetModDataBool(Core.Id, key, value);
                if (bumpRevision) Storage.Revision++;
            }
        }
        internal static KeyCode CounterKey { get { return counterBinding.Read(counterKey?.Value, KeyCode.R); } }
        internal static string StashKeyName { get { return KeyBindHelper.KeyName(StashKey); } }
        internal static string ConfigKeyName { get { return KeyBindHelper.KeyName(ConfigKey); } }
        internal static string CounterKeyName { get { return KeyBindHelper.KeyName(CounterKey); } }
        internal static bool VendingEnabled { get { return vendingEnabled.Value; } }
        internal static float Minimum, Relative;
        internal static int LowCap = 1, HighCap = 2;
        internal static StockOptions StockSnapshot()
        {
            return new StockOptions
            {
                Enabled = VendingEnabled,
                HoldMarkupForCounter = VendingHoldMarkup,
                RechillWarmFromVending = VendingRechillWarm,
                RecallMarkupFromVending = VendingRecallMarkup,
                Minimum = Minimum,
                Relative = Relative,
                LowCap = LowCap,
                HighCap = HighCap
            };
        }
        private const string Section = "智能归仓与上货 Smart Stash & Stock";
        private static HotkeyCache stashBinding, configBinding, counterBinding;
        private struct HotkeyCache
        {
            private string last;
            private KeyCode value;
            internal KeyCode Read(string text, KeyCode fallback)
            {
                if (text == null) return fallback;
                if (text != last)
                {
                    if (!Enum.TryParse<KeyCode>(text, true, out value)) value = fallback;
                    last = text;
                }
                return value;
            }
        }
        internal static void RegisterHotkeys(ModConfig config)
        {
            // Keep the original config keys so existing bindings survive updates.
            stashKey = config.Define(StashKeySetting, "Tab", Section, () => Loc.Get("key_sort"), null, null, false);
            configKey = config.Define(ConfigKeySetting, "BackQuote", Section, () => Loc.Get("key_config"), null, null, false);
            counterKey = config.Define(CounterKeySetting, "R", Section, () => Loc.Get("counter_key"), null, null, false);
            ModHelper.AddGameOptionKeyBind(Core.Id, ModHelper.OPTION_SECTION_KEYBIND, "stash_key", () => Loc.Get("key_sort"),
                () => StashKey, v => SaveHotkey(stashKey, v), () => Loc.Get("option_sort_help"));
            ModHelper.AddGameOptionKeyBind(Core.Id, ModHelper.OPTION_SECTION_KEYBIND, "config_key", () => Loc.Get("key_config"),
                () => ConfigKey, v => SaveHotkey(configKey, v), () => Loc.Get("option_config_help"));
            ModHelper.AddGameOptionKeyBind(Core.Id, ModHelper.OPTION_SECTION_KEYBIND, "counter_key", () => Loc.Get("counter_key"),
                () => CounterKey, v => SaveHotkey(counterKey, v), () => Loc.Get("counter_key_help", CounterKeyName));
        }
        private static void SaveHotkey(ConfigEntry<string> entry, KeyCode key)
        {
            entry.Set(key.ToString());
            Editor.HotkeysChanged();
        }
        internal static void Register()
        {
            ModConfig c = ModHelper.GetConfig(Core.Id);
            SharedStockExclusions.Register(c);
            RegisterHotkeys(c);
            counterCrimeDefault = c.Define(CounterCrimeKey, 0, "Counter Stocking / 顾客上货",
                () => Loc.Get("counter_crime_limit"), null, null, () => Loc.Get("counter_crime_help"), false);
            // Read the old combined setting as a fallback. Only the new two fields are editable.
            int legacyRoundDown = c.Define(LegacyCounterRoundDownKey, -1, "Counter Stocking / 顾客上货", null, null, null, null, false).Value;
            counterRoundDownAutoDefault = c.Define(CounterRoundDownAutoKey, legacyRoundDown < 0, "Counter Stocking / 顾客上货",
                () => Loc.Get("counter_round_down_auto"), () => Loc.Get("counter_round_down_auto_help"), false);
            counterRoundDownDefault = c.Define(CounterRoundDownKey, legacyRoundDown >= 0 ? legacyRoundDown : DefaultRoundDownCredits,
                "Counter Stocking / 顾客上货", () => Loc.Get("counter_round_down_credits"), null, null,
                () => Loc.Get("counter_round_down_help"), false);
            counterMarketDownDefault = c.Define(CounterMarketDownKey, (int)MarketDownPolicy.Skip, "Counter Stocking / 顾客上货",
                () => Loc.Get("counter_market_down"), null, null, () => Loc.Get("counter_market_down_help"), false);
            counterMarketDownThresholdDefault = c.Define(CounterMarketDownThresholdKey, 0, "Counter Stocking / 顾客上货",
                () => Loc.Get("counter_market_down_threshold"), null, null, () => Loc.Get("counter_market_down_threshold_help"), false);
            counterPreferMarkupDefault = c.Define(CounterPreferMarkupKey, true, "Counter Stocking / 顾客上货",
                () => Loc.Get("counter_prefer_markup"), () => Loc.Get("counter_prefer_markup_help"), false);
            vendingEnabled = c.Define("vending", true, Section, () => Loc.Get("option_vending"), () => Loc.Get("option_vending_help"), false);
            vendingHoldMarkupDefault = c.Define(VendingHoldMarkupKey, true, Section,
                () => Loc.Get("restock_hold_markup"), () => Loc.Get("restock_hold_markup_help"), false);
            vendingRechillWarmDefault = c.Define(VendingRechillWarmKey, true, Section,
                () => Loc.Get("restock_rechill_warm"), () => Loc.Get("restock_rechill_warm_help"), false);
            vendingRecallMarkupDefault = c.Define(VendingRecallMarkupKey, true, Section,
                () => Loc.Get("restock_recall_markup"), () => Loc.Get("restock_recall_markup_help"), false);
            ModHelper.AddGameOptionSection(Core.Id, "stock", () => Loc.Get("option_vending_title"));
            Slider("min_score", () => Loc.Get("option_min"), () => Minimum, v => Minimum = v, 500, false);
            Slider("rel_floor", () => Loc.Get("option_relative"), () => Relative, v => Relative = v, 100, true);
            Slider("cap_low", () => Loc.Get("option_low"), () => LowCap, v => LowCap = Mathf.RoundToInt(v), 9, true);
            Slider("cap_high", () => Loc.Get("option_high"), () => HighCap, v => HighCap = Mathf.RoundToInt(v), 9, true);
            ModHelper.AddDebugFunction(Core.Id, ModHelper.DEBUG_CATEGORY_SPECIAL, "Smart Stash & Stock: Last Run", () => Core.Log(Runner.LastSummary), false);
        }
        private static void Slider(string key, Func<string> label, Func<float> get, Action<float> set, float max, bool whole)
        {
            ModHelper.AddGameOptionSlider(Core.Id, "stock", key, label, get, v =>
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
            VendingHoldMarkup = options.HoldMarkupForCounter;
            VendingRechillWarm = options.RechillWarmFromVending;
            VendingRecallMarkup = options.RecallMarkupFromVending;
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
