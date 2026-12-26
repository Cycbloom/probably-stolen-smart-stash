using System;
using System.Collections.Generic;
using UnityEngine;

namespace SmartStash
{
    internal static class PrinterUI
    {
        private static readonly Color Muted = new Color(.64f, .70f, .68f, 1f);
        private static readonly Color Accent = new Color(.72f, .90f, .72f, 1f);

        internal static void Options(
            CustomUIBuilder b,
            InventoryEntry entry,
            CustomUIElement status,
            Action render)
        {
            GameInventory grid = entry.Grid;
            PrinterConfig cfg = MachineAreas.ReadPrinter(grid);
            string recipeKey;
            GameItem chip = MachineAreas.PrinterChip(grid);
            List<PrinterIngredient> recipe = MachineAreas.ExtractPrinterRecipe(chip, out recipeKey);

            b.AddHeader(Loc.Get("printer_title"));
            if (chip != null && recipe.Count > 0)
            {
                string chipName = chip.GetDisplayName(false) ?? chip.identifier;
                string summary = FormatRecipeSummary(recipe, cfg, recipeKey);
                b.AddLabel(Loc.Get("printer_chip_active", chipName, summary));
            }
            else
            {
                b.AddLabel(Loc.Get("printer_chip_none")); b.Last.SetTextColor(Muted);
            }

            b.AddToggle(Loc.Get("printer_recipe_mode"), cfg.RecipeMode, on =>
            {
                cfg.RecipeMode = on;
                Save(grid, cfg, status);
                render();
            });
            b.AddLabel(Loc.Get("printer_recipe_mode_help")); b.Last.SetTextColor(Muted);

            if (cfg.RecipeMode)
            {
                string batchText = cfg.Batches <= 0
                    ? Loc.Get("printer_batches_auto")
                    : Loc.Get("printer_batches_value", cfg.Batches);
                b.AddLabel(batchText);
                CustomUIElement batchLabel = b.Last;
                b.AddSlider(0, PrinterConfig.MaxBatches, cfg.Batches, v =>
                {
                    int next = Mathf.RoundToInt(v);
                    cfg.Batches = PrinterConfig.ClampInt(next, 0, PrinterConfig.MaxBatches);
                    batchLabel.SetText(cfg.Batches <= 0
                        ? Loc.Get("printer_batches_auto")
                        : Loc.Get("printer_batches_value", cfg.Batches));
                    Save(grid, cfg, status);
                }, true);
                b.Last.SetPreferredSize(460, 28);
                b.AddLabel(Loc.Get("printer_batches_help")); b.Last.SetTextColor(Muted);

                if (recipe.Count > 0)
                {
                    b.AddHeader(Loc.Get("printer_ratios_header"));
                    for (int i = 0; i < recipe.Count; i++)
                    {
                        PrinterIngredient ing = recipe[i];
                        string itemId = ing.ItemId;
                        int baseCount = ing.BaseCount;
                        int currentWeight = cfg.EffectiveWeight(recipeKey, itemId, baseCount);
                        string itemLabel = ItemName(itemId);

                        b.BeginRow(8, TextAnchor.MiddleLeft);
                        b.AddLabel(Loc.Get("printer_ratio_row", itemLabel, baseCount, currentWeight));
                        b.Last.SetFixedWidth(300);

                        b.AddButton("-", () =>
                        {
                            int nextWeight = Math.Max(0, currentWeight - 1);
                            cfg.SetWeight(recipeKey, itemId, nextWeight);
                            if (itemId == IngotPurityPolicy.MetalIngotId)
                                cfg.TrimIngotMix(recipeKey, nextWeight);
                            Save(grid, cfg, status);
                            render();
                        });
                        CompactButton(b.Last, 54, 30, currentWeight > 0);

                        b.AddButton("+", () =>
                        {
                            cfg.SetWeight(recipeKey, itemId, Math.Min(PrinterConfig.MaxWeight, currentWeight + 1));
                            Save(grid, cfg, status);
                            render();
                        });
                        CompactButton(b.Last, 54, 30, currentWeight < PrinterConfig.MaxWeight);
                        b.End();
                    }

                    if (cfg.HasCustomRatio(recipeKey, recipe))
                    {
                        b.AddButton(Loc.Get("printer_ratio_reset"), () =>
                        {
                            cfg.ResetRecipe(recipeKey);
                            Save(grid, cfg, status);
                            render();
                        });
                        CompactButton(b.Last, 240, 32, true);
                    }
                }
            }

            b.AddHeader(Loc.Get("printer_purity_header"));
            int ingotWeight = 0;
            if (cfg.RecipeMode && !string.IsNullOrEmpty(recipeKey))
            {
                for (int i = 0; i < recipe.Count; i++)
                {
                    if (recipe[i].ItemId == IngotPurityPolicy.MetalIngotId)
                    {
                        ingotWeight = cfg.EffectiveWeight(recipeKey, IngotPurityPolicy.MetalIngotId, recipe[i].BaseCount);
                        break;
                    }
                }
            }
            bool hasCustomMix = cfg.RecipeMode && ingotWeight > 0 && cfg.HasCustomMix(recipeKey);

            b.BeginGrid(4, 118, 34, 6);
            PurityButton(b, grid, cfg, status, render, "", Loc.Get("printer_purity_any"), recipeKey, !hasCustomMix);
            for (int i = IngotPurityPolicy.OrderedTiers.Length - 1; i >= 0; i--)
            {
                string tierId = IngotPurityPolicy.OrderedTiers[i];
                PurityButton(b, grid, cfg, status, render, tierId, PurityName(tierId), recipeKey, !hasCustomMix);
            }
            b.End();

            if (cfg.RecipeMode && ingotWeight > 0 && !string.IsNullOrEmpty(recipeKey))
            {
                int mixSum = cfg.TotalIngotMix(recipeKey);
                b.AddHeader(Loc.Get("printer_mix_header"));
                if (mixSum > 0)
                {
                    string summaryText = Loc.Get("printer_mix_summary", mixSum, ingotWeight, FormatMixSummary(cfg, recipeKey));
                    if (mixSum < ingotWeight)
                        summaryText += "；" + Loc.Get("printer_mix_remainder", ingotWeight - mixSum, PurityName(cfg.IngotPurity));
                    b.AddLabel(summaryText);
                    b.Last.SetTextColor(Accent);
                }
                else
                {
                    b.AddLabel(Loc.Get("printer_mix_idle", PurityName(cfg.IngotPurity)));
                    b.Last.SetTextColor(Muted);
                }

                for (int i = IngotPurityPolicy.OrderedTiers.Length - 1; i >= 0; i--)
                {
                    string tierId = IngotPurityPolicy.OrderedTiers[i];
                    int tierCount = cfg.GetIngotMix(recipeKey, tierId);
                    b.BeginRow(8, TextAnchor.MiddleLeft);
                    b.AddLabel(Loc.Get("printer_mix_row", PurityName(tierId), tierCount));
                    b.Last.SetFixedWidth(260);
                    b.Last.SetTextColor(tierCount > 0 ? Accent : new Color(.88f, .88f, .84f, 1f));

                    b.AddButton("-", () =>
                    {
                        cfg.SetIngotMix(recipeKey, tierId, Math.Max(0, tierCount - 1), ingotWeight);
                        Save(grid, cfg, status);
                        render();
                    });
                    CompactButton(b.Last, 54, 28, tierCount > 0);

                    b.AddButton("+", () =>
                    {
                        cfg.SetIngotMix(recipeKey, tierId, tierCount + 1, ingotWeight);
                        Save(grid, cfg, status);
                        render();
                    });
                    CompactButton(b.Last, 54, 28, mixSum < ingotWeight);
                    b.End();
                }

                if (mixSum > 0)
                {
                    b.AddButton(Loc.Get("printer_mix_clear"), () =>
                    {
                        cfg.ClearIngotMix(recipeKey);
                        Save(grid, cfg, status);
                        render();
                    });
                    CompactButton(b.Last, 240, 32, true);
                }
            }

            if (!string.IsNullOrEmpty(cfg.IngotPurity) || hasCustomMix)
            {
                string fbName = FallbackName(cfg.IngotFallback);
                b.AddButton(Loc.Get("printer_fallback_label", fbName), () =>
                {
                    cfg.IngotFallback = IngotPurityPolicy.NextFallback(cfg.IngotFallback);
                    Save(grid, cfg, status);
                    render();
                });
                CompactButton(b.Last, 480, 34, true);
            }
        }

        private static void PurityButton(
            CustomUIBuilder b,
            GameInventory grid,
            PrinterConfig cfg,
            CustomUIElement status,
            Action render,
            string purityId,
            string label,
            string recipeKey,
            bool showSelected)
        {
            bool selected = showSelected && string.Equals(cfg.IngotPurity ?? "", purityId ?? "", StringComparison.Ordinal);
            b.AddButton((selected ? "✓ " : "") + label, () =>
            {
                cfg.IngotPurity = purityId ?? "";
                cfg.ClearIngotMix(recipeKey);
                Save(grid, cfg, status);
                render();
            });
            b.Last.SetTextColor(selected ? Accent : new Color(.88f, .88f, .84f, 1f));
            if (b.Last.image != null)
                b.Last.SetImageColor(selected ? new Color(.25f, .38f, .27f, 1f) : new Color(.18f, .22f, .21f, 1f));
        }

        private static void CompactButton(CustomUIElement element, float width, float height, bool interactable)
        {
            element.SetPreferredSize(width, height);
            element.SetInteractable(interactable);
            element.SetTextColor(new Color(.92f, .92f, .86f, 1f));
            if (element.image != null) element.SetImageColor(new Color(.24f, .28f, .27f, 1f));
        }

        private static void Save(GameInventory grid, PrinterConfig cfg, CustomUIElement status)
        {
            MachineAreas.SavePrinter(grid, cfg);
            if (status != null) status.SetText(Loc.Get("printer_saved"));
        }

        private static string FormatRecipeSummary(List<PrinterIngredient> recipe, PrinterConfig cfg, string recipeKey)
        {
            var parts = new string[recipe.Count];
            for (int i = 0; i < recipe.Count; i++)
            {
                PrinterIngredient ing = recipe[i];
                int w = cfg.EffectiveWeight(recipeKey, ing.ItemId, ing.BaseCount);
                parts[i] = ItemName(ing.ItemId) + "×" + w;
            }
            return string.Join("、", parts);
        }

        private static string FallbackName(string mode)
        {
            switch (IngotPurityPolicy.NormalizeFallback(mode))
            {
                case IngotPurityPolicy.FallbackDowngradeOnly: return Loc.Get("printer_fallback_downgrade_only");
                case IngotPurityPolicy.FallbackUpgradeThenDowngrade: return Loc.Get("printer_fallback_upgrade_then_downgrade");
                case IngotPurityPolicy.FallbackExactOnly: return Loc.Get("printer_fallback_exact_only");
                default: return Loc.Get("printer_fallback_downgrade_then_upgrade");
            }
        }

        private static string FormatMixSummary(PrinterConfig cfg, string recipeKey)
        {
            var parts = new List<string>();
            for (int i = IngotPurityPolicy.OrderedTiers.Length - 1; i >= 0; i--)
            {
                string tierId = IngotPurityPolicy.OrderedTiers[i];
                int count = cfg.GetIngotMix(recipeKey, tierId);
                if (count > 0) parts.Add(PurityName(tierId) + "×" + count);
            }
            return string.Join("、", parts.ToArray());
        }

        private static string PurityName(string purityId)
        {
            switch (purityId)
            {
                case IngotPurityPolicy.Perfect: return Loc.Get("printer_purity_perfect");
                case IngotPurityPolicy.VeryHigh: return Loc.Get("printer_purity_very_high");
                case IngotPurityPolicy.High: return Loc.Get("printer_purity_high");
                case IngotPurityPolicy.Fair: return Loc.Get("printer_purity_fair");
                case IngotPurityPolicy.Low: return Loc.Get("printer_purity_low");
                case IngotPurityPolicy.VeryLow: return Loc.Get("printer_purity_very_low");
                default: return Loc.Get("printer_purity_any");
            }
        }

        private static string ItemName(string id)
        {
            string cached = Storage.ItemLabel(id);
            if (!string.IsNullOrEmpty(cached) && cached != id) return cached;
            if (DirectoryMaster.Has<GameItem>(id))
            {
                GameItem item = DirectoryMaster.Item(id, false);
                if (item != null)
                {
                    string display = item.GetDisplayName(false);
                    Storage.RememberItem(item);
                    item.Destroy();
                    if (!string.IsNullOrEmpty(display)) return display;
                }
            }
            return id;
        }
    }
}
