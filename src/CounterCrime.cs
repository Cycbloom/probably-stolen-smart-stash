using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    internal struct StockRisk
    {
        internal readonly bool Contraband, Stolen;
        internal readonly int Heat;
        internal bool IsRisky { get { return Contraband || Stolen; } }
        internal int Priority { get { return (Contraband ? 1 : 0) + (Stolen ? 2 : 0); } }

        internal StockRisk(bool contraband, bool stolen, int heat)
        {
            Contraband = contraband;
            Stolen = stolen;
            Heat = Math.Max(0, heat);
        }

        internal static StockRisk Of(GameItem item)
        {
            bool stolen = StolenHelper.IsStolenItem(item);
            int heat = stolen ? item.GetTagReadonly(StolenHelper.STOLEN_VALUE_INT).GetInt() : 0;
            return new StockRisk(ContrabandHelper.IsContraband(item), stolen, heat);
        }

        internal long Estimate(long quote, Func<int, int> adjust)
        {
            int value = (int)Math.Min(int.MaxValue, Math.Max(0L, quote));
            int fencing = Stolen ? RNG.MultiplyAndRound(value, Heat / 100f, false) : 0;
            return (Contraband ? (long)adjust(value) : 0) + (Stolen ? adjust(fencing) : 0);
        }
    }

    internal sealed class CounterCrime
    {
        private readonly SecData record;
        private readonly StoreClient buyer;
        private readonly float difficulty;
        private readonly double intimidating, blabbermouth;
        private readonly Func<int, int> adjust;
        internal readonly int Limit;

        internal CounterCrime(PlayerStore store, StoreClient buyer, int limit)
        {
            record = store.secData;
            this.buyer = buyer;
            Limit = limit;
            difficulty = Difficulty.Rules.crimeGainMultiplier;
            bool ranks = ModHelper.IsModRunning("traitranks");
            var perks = ranks && store.startingPerks != null ? store.startingPerks : new List<StartingPerk>();
            intimidating = StartingPerk.IsIntimidating()
                ? perks.Any(p => p?.id == "traitranks.intimidating_2") ? .5 : 0.6699999570846558 : 1;
            blabbermouth = StartingPerk.IsBlabbermouth()
                ? perks.Any(p => p?.id == "traitranks.blabbermouth_2") ? 1.5 : 1.3300000429153442 : 1;
            adjust = Adjust;
        }

        private int Adjust(int contribution)
        {
            if (record == null || buyer.isNoContributeToEvidence || contribution <= 0) return 0;
            int adjusted = record.ApplyCrimeModifier(buyer, contribution);
            adjusted = RNG.MultiplyAndRound(adjusted, intimidating, false);
            adjusted = RNG.MultiplyAndRound(adjusted, blabbermouth, false);
            return Math.Max(0, RNG.MultiplyAndRound(adjusted, difficulty, false));
        }

        internal long Current { get { return record == null ? int.MaxValue : Math.Max(0, record.GetTotalCrimeValue()); } }

        internal long Estimate(StockRisk risk, long quote)
        {
            return risk.IsRisky ? risk.Estimate(quote, adjust) : 0;
        }

        internal static bool CanAdd(int limit, long total, StockRisk risk, long additional)
        {
            return !risk.IsRisky || (limit > 0 && total < limit && additional <= limit - total);
        }

        internal long TotalWithPending(IEnumerable<GameItem> offered)
        {
            long total = Current;
            foreach (var item in offered)
            {
                // A sealed pack's contents have separate sale checks. Do not assume it has no risk.
                if (item.IsTag("artisan_workshop_sealed_payload")) return long.MaxValue;
                var risk = StockRisk.Of(item);
                if (risk.IsRisky) total += Estimate(risk, item.GetNegociatedValue());
                foreach (var child in item.FindAllChildItems())
                    if (!child.IsTag("ITEM_BEHIND_LOCK_TAG"))
                    {
                        if (child.IsTag("artisan_workshop_sealed_payload")) return long.MaxValue;
                        var childRisk = StockRisk.Of(child);
                        if (childRisk.IsRisky) total += Estimate(childRisk, child.GetNegociatedValue());
                    }
            }
            return total;
        }

        internal static int ContrabandMarkup(GameItem item)
        {
            if (!ContrabandHelper.IsContraband(item) || item.FindItemFeatureByCategory("contrabandMarkUp") != null) return 0;
            switch (item.GetTagReadonly(ContrabandHelper.CONTRABAND_LEVEL).GetString())
            {
                case ContrabandHelper.CONTRABAND_LEVEL_LOW: return ItemFeatureList.ContrabandLowMarkUp().GetCurrentValueMod();
                case ContrabandHelper.CONTRABAND_LEVEL_MID: return ItemFeatureList.ContrabandMidMarkUp().GetCurrentValueMod();
                case ContrabandHelper.CONTRABAND_LEVEL_HIGH: return ItemFeatureList.ContrabandHighMarkUp().GetCurrentValueMod();
                case ContrabandHelper.CONTRABAND_LEVEL_CRITICAL: return ItemFeatureList.ContrabandCriticalMarkUp().GetCurrentValueMod();
                default: return 0;
            }
        }
    }
}
