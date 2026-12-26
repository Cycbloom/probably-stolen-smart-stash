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
            if (__2.Key != Settings.CounterCrimeKey && __2.Key != Settings.CounterRoundDownAutoKey) return true;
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
