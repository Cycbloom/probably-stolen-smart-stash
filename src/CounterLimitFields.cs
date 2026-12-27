using System;
using System.Globalization;
using HarmonyLib;
using TMPro;

namespace SmartStash
{
    [HarmonyPatch(typeof(ModConfigWindow), "BuildEntry")]
    internal static class CounterLimitFields
    {
        [HarmonyPrefix]
        private static bool BeforeEntry(CustomUIBuilder __0, ModConfig __1, ConfigEntry __2)
        {
            if (__1.ModId != Core.Id) return true;
            if (__2.Key == Settings.StashKeySetting)
            {
                __0.AddHeader(Loc.Get("hotkeys_title"));
                __0.AddLabel(Loc.Get("hotkeys_summary", Settings.StashKeyName, Settings.ConfigKeyName, Settings.CounterKeyName));
                __0.AddLabel(Loc.Get("hotkeys_edit_help"));
                return false;
            }
            if (__2.Key == Settings.ConfigKeySetting || __2.Key == Settings.CounterKeySetting) return false;
            if (__2.Key == Settings.CounterRoundDownKey || __2.Key == Settings.LegacyCounterRoundDownKey || __2.Key == SharedStockExclusions.ConfigKey) return false;
            if (__2.Key != Settings.CounterCrimeKey && __2.Key != Settings.CounterRoundDownAutoKey &&
                __2.Key != Settings.CounterMarketDownKey && __2.Key != Settings.CounterMarketDownThresholdKey &&
                __2.Key != Settings.CounterPreferMarkupKey &&
                __2.Key != Settings.VendingHoldMarkupKey && __2.Key != Settings.VendingRechillWarmKey &&
                __2.Key != Settings.VendingRecallMarkupKey) return true;
            Add(__0, __2.Key);
            return false;
        }

        internal static void Add(CustomUIBuilder builder, string key, Action<string> feedback = null)
        {
            if (key == Settings.CounterCrimeKey)
                AddNumber(builder, key, "counter_crime_help", "counter_crime_saved", "counter_crime_invalid",
                    () => Settings.CounterCrimeLimit, value => Settings.CounterCrimeLimit = value, feedback);
            else if (key == Settings.CounterRoundDownAutoKey)
                AddRoundDown(builder, feedback);
            else if (key == Settings.CounterMarketDownKey)
                AddMarketDown(builder, feedback);
            else if (key == Settings.CounterMarketDownThresholdKey)
                AddNumber(builder, key, "counter_market_down_threshold_help", "counter_market_down_threshold_saved", "counter_market_down_threshold_invalid",
                    () => Settings.CounterMarketDownThreshold, value => Settings.CounterMarketDownThreshold = value, feedback);
            else if (key == Settings.CounterPreferMarkupKey)
                AddToggleSetting(builder, "counter_prefer_markup", "counter_prefer_markup_help",
                    () => Settings.CounterPreferMarkup, value => Settings.CounterPreferMarkup = value, feedback);
            else if (key == Settings.VendingHoldMarkupKey)
                AddToggleSetting(builder, "restock_hold_markup", "restock_hold_markup_help",
                    () => Settings.VendingHoldMarkup, value => Settings.VendingHoldMarkup = value, feedback);
            else if (key == Settings.VendingRechillWarmKey)
                AddToggleSetting(builder, "restock_rechill_warm", "restock_rechill_warm_help",
                    () => Settings.VendingRechillWarm, value => Settings.VendingRechillWarm = value, feedback);
            else if (key == Settings.VendingRecallMarkupKey)
                AddToggleSetting(builder, "restock_recall_markup", "restock_recall_markup_help",
                    () => Settings.VendingRecallMarkup, value => Settings.VendingRecallMarkup = value, feedback);
        }

        private static void AddMarketDown(CustomUIBuilder builder, Action<string> feedback)
        {
            var save = PlayerStore.Instance;
            builder.AddHeader(Loc.Get("counter_market_down"));
            builder.AddLabel(Loc.Get("counter_market_down_help"));
            CustomUIElement allowBtn = null, deferBtn = null, skipBtn = null;
            void Refresh()
            {
                var current = Settings.CounterMarketDownPolicy;
                StyleChoice(allowBtn, current == MarketDownPolicy.Allow);
                StyleChoice(deferBtn, current == MarketDownPolicy.Defer);
                StyleChoice(skipBtn, current == MarketDownPolicy.Skip);
            }
            void Choose(MarketDownPolicy policy, string labelKey)
            {
                if (!ReferenceEquals(save, PlayerStore.Instance)) return;
                Settings.CounterMarketDownPolicy = policy;
                Refresh();
                feedback?.Invoke(Loc.Get("counter_market_down_saved", Loc.Get(labelKey)));
            }
            builder.BeginRow(8, UnityEngine.TextAnchor.MiddleLeft);
            builder.AddButton(Loc.Get("counter_market_down_allow"), () => Choose(MarketDownPolicy.Allow, "counter_market_down_allow"));
            allowBtn = builder.Last; allowBtn.SetPreferredSize(150, 34);
            builder.AddButton(Loc.Get("counter_market_down_defer"), () => Choose(MarketDownPolicy.Defer, "counter_market_down_defer"));
            deferBtn = builder.Last; deferBtn.SetPreferredSize(180, 34);
            builder.AddButton(Loc.Get("counter_market_down_skip"), () => Choose(MarketDownPolicy.Skip, "counter_market_down_skip"));
            skipBtn = builder.Last; skipBtn.SetPreferredSize(150, 34);
            builder.End();
            Refresh();
        }

        private static void StyleChoice(CustomUIElement element, bool selected)
        {
            if (element == null) return;
            element.SetTextColor(selected ? new UnityEngine.Color(.72f, .90f, .72f, 1f) : new UnityEngine.Color(.88f, .88f, .84f, 1f));
            if (element.image != null)
                element.SetImageColor(selected ? new UnityEngine.Color(.25f, .38f, .27f, 1f) : new UnityEngine.Color(.18f, .22f, .21f, 1f));
        }

        private static void AddToggleSetting(CustomUIBuilder builder, string labelKey, string helpKey,
            Func<bool> read, Action<bool> write, Action<string> feedback)
        {
            var save = PlayerStore.Instance;
            builder.AddToggle(Loc.Get(labelKey), read(), enabled =>
            {
                if (!ReferenceEquals(save, PlayerStore.Instance)) return;
                write(enabled);
                feedback?.Invoke(Loc.Get("counter_market_saved"));
            });
            builder.AddLabel(Loc.Get(helpKey));
        }

        private static void AddRoundDown(CustomUIBuilder builder, Action<string> feedback)
        {
            var save = PlayerStore.Instance;
            TMP_InputField manual = null;
            builder.AddToggle(Loc.Get("counter_round_down_auto"), Settings.CounterRoundDownAuto, enabled =>
            {
                if (!ReferenceEquals(save, PlayerStore.Instance)) return;
                Settings.CounterRoundDownAuto = enabled;
                if (manual != null) manual.interactable = !enabled;
            });
            builder.AddLabel(Loc.Get("counter_round_down_auto_help", Settings.CounterKeyName));
            manual = AddNumber(builder, Settings.CounterRoundDownKey, "counter_round_down_help",
                "counter_round_down_saved", "counter_round_down_invalid", () => Settings.CounterRoundDownLimit,
                value => Settings.CounterRoundDownLimit = value, feedback);
            manual.interactable = !Settings.CounterRoundDownAuto;
        }

        private static TMP_InputField AddNumber(CustomUIBuilder builder, string key, string help, string saved, string invalid,
            Func<int> read, Action<int> write, Action<string> feedback)
        {
            var save = PlayerStore.Instance;
            builder.AddHeader(Loc.Get(key));
            builder.AddLabel(Loc.Get(help, Settings.CounterKeyName));
            builder.AddInput(read().ToString(CultureInfo.InvariantCulture), "", null, key, null);
            var input = builder.Last.input;
            input.contentType = TMP_InputField.ContentType.IntegerNumber;
            input.characterLimit = 10;
            builder.Last.OnInput(text =>
            {
                if (!ReferenceEquals(save, PlayerStore.Instance)) return;
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= 0)
                {
                    write(value);
                    input.SetTextWithoutNotify(read().ToString(CultureInfo.InvariantCulture));
                    feedback?.Invoke(Loc.Get(saved, value));
                }
                else
                {
                    input.SetTextWithoutNotify(read().ToString(CultureInfo.InvariantCulture));
                    feedback?.Invoke(Loc.Get(invalid));
                }
            });
            return input;
        }
    }
}
