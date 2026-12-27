using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    internal enum StockPress { None, Single, Double }

    internal sealed class StockGesture
    {
        internal const float Interval = .28f;
        private object customer;
        private float deadline;

        internal bool Pending { get { return customer != null; } }
        internal void Cancel() { customer = null; }

        internal StockPress Update(object current, bool pressed, float now)
        {
            if (current == null || !ReferenceEquals(current, customer)) customer = null;
            if (customer != null)
            {
                if (pressed && now <= deadline)
                {
                    customer = null;
                    return StockPress.Double;
                }
                if (now > deadline)
                {
                    customer = pressed ? current : null;
                    deadline = now + Interval;
                    return StockPress.Single;
                }
            }
            else if (pressed && current != null)
            {
                customer = current;
                deadline = now + Interval;
            }
            return StockPress.None;
        }
    }

    internal static class CounterStocking
    {
        private sealed class Candidate
        {
            internal RouteItem Route;
            internal GameItem Item;
            internal GameInventory Source;
            internal int Units;
            internal StockRisk Risk;
            internal bool Chilled;
            internal int Preference;
            internal int EventMod;
            internal long WholePrice;
            internal long Price(int units)
            {
                return (long)Math.Round(WholePrice * (units / (double)Item.unitCount));
            }
        }

        private sealed class Move
        {
            internal Candidate Stock;
            internal int Units;
        }

        private static readonly StockGesture Gesture = new StockGesture();

        internal static void Tick(bool pressed, bool blocked, float now)
        {
            if (!pressed && !Gesture.Pending) return;

            var tablet = NegociationUIManager.Instance;
            if (blocked || !Storage.InStore)
            {
                Gesture.Cancel();
                return;
            }
            if (Editor.IsOpen) { Skip(pressed, "counter_close_settings"); return; }
            if (Runner.Busy) { Skip(pressed, "busy"); return; }
            if (tablet == null || !tablet.IsOpen) { Skip(pressed, "counter_open_tablet"); return; }
            if (NegociationUIManager.IsTradeLocked()) { Skip(pressed, "counter_trade_locked"); return; }
            var store = PlayerStore.Instance;
            var visit = store.isClientArrived ? store.currentClientInstance : null;
            var client = visit?.GetClientBlueprint();
            if (client == null || !client.IsClientBuying() || client.isBusinessComplete)
            { Skip(pressed, "counter_need_buyer"); return; }
            if (!client.useClientBudget || client.GetBudget() <= 0)
            { Skip(pressed, "counter_need_budget"); return; }

            StockPress mode = Gesture.Update(visit, pressed, now);
            if (mode == StockPress.None) return;
#if STASH_PROFILE
            var timer = System.Diagnostics.Stopwatch.StartNew();
#endif
            Fill(visit, client, tablet, mode == StockPress.Double);
#if STASH_PROFILE
            Core.Log($"[Perf] counter={mode} active={timer.Elapsed.TotalMilliseconds:F2}ms");
#endif
        }

        private static void Skip(bool pressed, string reason)
        {
            Gesture.Cancel();
            if (pressed) Core.Log(Loc.Get(reason));
        }

        internal static int RoundDownLimit(int budget, bool automatic, int configured)
        {
            return automatic ? Math.Max(1, Math.Min(10, budget / 20)) : configured;
        }

        private static void Fill(StoreClientInstance visit, StoreClient client, NegociationUIManager tablet, bool roundDown)
        {
            using (var labels = new CigaretteLabels(Settings.CounterCigaretteLabels, client.clientFaction))
                Fill(visit, client, tablet, roundDown, labels);
        }

        private static void Fill(StoreClientInstance visit, StoreClient client, NegociationUIManager tablet, bool roundDown, CigaretteLabels labels)
        {
            var counter = EmporiumEntry.Instance?.backInvinvElement;
            if (counter == null || !Storage.Accessible(counter, true))
            { Core.Log(Loc.Get("counter_unavailable")); return; }
            if (!Storage.Access(counter).Insert)
            { Core.Log(Loc.Get("counter_disabled")); return; }
            var rule = Storage.Read(counter);

            var bargain = BargainUIManager.Instance;
            if (bargain != null && (bargain.MarkupOffered || bargain.BlackmailOffered || bargain.ThreatenOffered))
            {
                Core.Log(Loc.Get("counter_bargain_unsupported"));
                return;
            }
            int discount = bargain != null && bargain.DiscountOffered ? bargain.DiscountPercent : 0;
            long retail = PlayerStore.Instance.IsCurrentClientAcceptMarkup() ? PlayerStore.Instance.retailMarkup : 0;
            int budget = client.GetBudget();
            int original = tablet.GetMultiSellValue();
            if (original > budget)
            { Core.Log(Loc.Get("counter_quote_over_budget", original, budget)); return; }
            int limit = roundDown ? RoundDownLimit(budget, Settings.CounterRoundDownAuto, Settings.CounterRoundDownLimit) : 0;
            var target = new RouteTarget { Key = Storage.Key(counter), Native = counter };
            var protectedIds = new HashSet<string>(Storage.ProtectedIds(), StringComparer.Ordinal);
            var variety = new HashSet<string>(StringComparer.Ordinal);
            if (client.isRequireVariety)
            {
                foreach (var item in counter.childItems)
                    if (CanOffer(client, item) && !variety.Add(item.identifier))
                    { Core.Log(Loc.Get("counter_variety_duplicate")); return; }
            }
            var crime = new CounterCrime(PlayerStore.Instance, client, Settings.CounterCrimeLimit);
            long crimeTotal = crime.TotalWithPending(counter.childItems.Where(item => CanOffer(client, item)));
            var excluded = new HashSet<string>(SharedStockExclusions.Read().Keys, StringComparer.Ordinal);
            var downPolicy = Settings.CounterMarketDownPolicy;
            int downThreshold = Settings.CounterMarketDownThreshold;
            bool preferMarkup = Settings.CounterPreferMarkup;
            int[] skippedByMarket = new int[1];
            var stock = FindStock(client, counter, labels, discount, retail, protectedIds, rule, excluded, allowRisk: crimeTotal < crime.Limit, downPolicy: downPolicy, downThreshold: downThreshold, skippedByMarket: skippedByMarket).ToList();
            if (stock.Count == 0)
            {
                Core.Log(skippedByMarket[0] > 0 ? Loc.Get("counter_skipped_by_market", skippedByMarket[0]) : Loc.Get("counter_no_candidate"));
                return;
            }
            var regular = stock.Where(i => !i.Risk.IsRisky && !MarketEvents.IsDeferredCounter(i.EventMod, downPolicy, downThreshold)).ToList();
            var best = Plan(regular, target, budget, original, limit, client.isRequireVariety, variety, crime, crimeTotal, downPolicy, downThreshold, preferMarkup);

            if (best.Total < budget)
            {
                var deferredRegular = stock.Where(i => !i.Risk.IsRisky && MarketEvents.IsDeferredCounter(i.EventMod, downPolicy, downThreshold)).ToList();
                if (deferredRegular.Count > 0)
                {
                    regular.AddRange(deferredRegular);
                    var alternative = Plan(regular, target, budget, original, limit, client.isRequireVariety, variety, crime, crimeTotal, downPolicy, downThreshold, preferMarkup);
                    if (BetterTotal(alternative.Total, best.Total, budget, limit)) best = alternative;
                }
            }

            var reserve = stock.Where(i => i.Risk.IsRisky)
                .GroupBy(i => i.Risk.Priority * 2 + (MarketEvents.IsDeferredCounter(i.EventMod, downPolicy, downThreshold) ? 1 : 0))
                .OrderBy(group => group.Key);
            foreach (var tier in reserve)
            {
                if (best.Total >= budget) break;
                regular.AddRange(tier);
                var alternative = Plan(regular, target, budget, original, limit, client.isRequireVariety, variety, crime, crimeTotal, downPolicy, downThreshold, preferMarkup);
                if (BetterTotal(alternative.Total, best.Total, budget, limit)) best = alternative;
            }
            var moves = best.Moves;
            int stocked = 0;
            foreach (var move in moves)
            {
                var item = move.Stock.Item;
                var source = move.Stock.Source;
                if (PlayerStore.Instance.currentClientInstance != visit || !tablet.IsOpen || NegociationUIManager.IsTradeLocked() ||
                    client.GetBudget() != budget || !Storage.Access(source).Remove || !Storage.Accessible(source, false) ||
                    !Storage.Access(counter).Insert || !Storage.Accessible(counter, true) || item.parentInventory != source || !CanOffer(client, item) ||
                    !CanTakeColdStock(item, Fridge.Zone(source)) ||
                    (client.isRequireVariety && counter.childItems.Any(existing => CanOffer(client, existing) && existing.identifier == item.identifier)))
                    break;

                long crimeBefore = move.Stock.Risk.IsRisky
                    ? crime.TotalWithPending(counter.childItems.Where(placed => CanOffer(client, placed))) : 0;
                if (!CounterCrime.CanAdd(crime.Limit, crimeBefore, move.Stock.Risk,
                    crime.Estimate(move.Stock.Risk, move.Stock.Price(move.Units)))) break;

                int expectedBefore = tablet.GetMultiSellValue();
                var before = counter.childItems.ToDictionary(i => i, i => i.unitCount);
                int moved = move.Units - GraphUtils.TryAcceptAll(counter, item, move.Units);
                if (moved <= 0) break;

                int total = tablet.GetMultiSellValue();
                bool duplicate = client.isRequireVariety && counter.childItems.Count(placed =>
                    CanOffer(client, placed) && placed.identifier == item.identifier) > 1;
                var added = counter.childItems.Select(placed => new {
                    Item = placed,
                    Units = placed.unitCount - (before.TryGetValue(placed, out int priorUnits) ? priorUnits : 0)
                }).Where(change => change.Units > 0).ToArray();
                bool addedRisk = move.Stock.Risk.IsRisky || added.Any(change => StockRisk.Of(change.Item).IsRisky ||
                    change.Item.IsTag("artisan_workshop_sealed_payload"));
                bool overCrimeLimit = addedRisk && (crime.Limit <= 0 ||
                    crime.TotalWithPending(counter.childItems.Where(placed => CanOffer(client, placed))) > crime.Limit);
                if (total > (long)budget + limit || total <= expectedBefore || duplicate || overCrimeLimit)
                {
                    foreach (var change in added)
                    {
                        if (GraphUtils.TryAcceptAll(source, change.Item, change.Units) != 0)
                            Core.Warn(Loc.Get("counter_return_failed"));
                    }
                    break;
                }
                labels.Keep(item);
                stocked += moved;
            }
            int final = tablet.GetMultiSellValue();
            Core.Log(stocked == 0 ? Loc.Get("counter_no_stock") :
                Loc.Get("counter_result", stocked, final, budget, Math.Max(0, final - budget)));
            if (stocked > 0) tablet.RefreshUI();
        }

        private static bool CanOffer(StoreClient client, GameItem item)
        {
            return item != null && GeneralHelper.IsItemEffectivelyOwned(item) && !ItemPinHelper.IsPinned(item) &&
                client.IsClientBuyingThisItem(item) && !client.CanClientExposeAnyFeatureDeep(item) &&
                (!client.isRequireVariety || !client.IsItemInVarietyList(item));
        }

        private static IEnumerable<Candidate> FindStock(StoreClient client, GameInventory counter, CigaretteLabels labels, int discount, long retail,
            HashSet<string> protectedIds, Rule rule, ISet<string> excluded, bool allowRisk, MarketDownPolicy downPolicy, int downThreshold, int[] skippedByMarket)
        {
            var previewDiscount = discount > 0 ? ItemFeatureList.BargainDiscount(discount) : null;
            var roots = Storage.Roots();
            foreach (var grid in Storage.Collect())
            {
                ColdZone cold = Fridge.Zone(grid);
                bool externalOutput = MachineAreas.ExternalOutput(grid);
                if (grid == counter || roots.TryGetValue(grid, out var root) && (root == "frontInv" || root == "showcase") ||
                    (!externalOutput && (cold == ColdZone.None ? !PackingMachine.OrdinaryStorage(grid) : PackingMachine.Contains(grid)))) continue;
                var key = Storage.Key(grid);
                var access = Storage.Access(grid, key);
                if (!access.Remove || !Storage.Accessible(grid, false)) continue;
                var sourceRule = access.Insert ? Storage.Read(grid, key, true) : null;
                bool needText = rule.Uses("text") || (sourceRule != null && sourceRule.Uses("text"));
                bool needName = needText || rule.Uses("name") || (sourceRule != null && sourceRule.Uses("name"));
                foreach (var item in grid.childItems)
                {
                    if (item == null || item.parentInventory != grid || item.unitCount <= 0 || item.modifiedShape == null ||
                        protectedIds.Contains(item.identifier) || Storage.IsContainerBody(item) || !GeneralHelper.IsItemEffectivelyOwned(item) || ItemPinHelper.IsPinned(item) ||
                        item.IsTag("artisan_workshop_sealed_payload") || !CanTakeColdStock(item, cold)) continue;

                    labels.Preview(item);
                    if (!CanOffer(client, item)) continue;
                    var types = CategoryGroups.ItemTags(item);
                    string name = needName ? item.GetDisplayName(false) ?? item.identifier : item.identifier;
                    var facts = new FilterFacts { Id = item.identifier, Name = name, Types = types,
                        Text = !needText ? "" : name + " " + item.identifier + " " + item.shortDescription + " " + item.longDescription + " " + string.Join(" ", types) };
                    if (!AllowsStock(rule, facts, excluded, SharedStockExclusions.IsFinishedBottle(item))) continue;
                    int eventMod = MarketEvents.ItemModifier(item);
                    if (MarketEvents.ShouldSkipCounter(eventMod, downPolicy, downThreshold))
                    {
                        if (skippedByMarket != null) skippedByMarket[0]++;
                        continue;
                    }
                    StockRisk risk = StockRisk.Of(item);
                    if (risk.IsRisky && !allowRisk) continue;
                    if (item.FindAllChildItems().Any(child => StockRisk.Of(child).IsRisky ||
                        child.IsTag("artisan_workshop_sealed_payload"))) continue;
                    int units = Math.Min(item.MaxNumRemove(), Math.Max(0, item.unitCount - NativeLimits.Keep(item)));
                    if (units <= 0) continue;

                    long market = CounterCrime.ContrabandMarkup(item);
                    if (client.isRequireVariety && item.FindItemFeatureByID("varietyBuyerBonus") == null) market += 15;
                    if (client.clientFaction == "FACTION_UPPER_LEVEL" && StoreReputation.IsPerkUnlocked("UL_TIPS") &&
                        item.FindItemFeatureByID("tips") == null) market += 15;
                    if (client.perfumeInfluence == 1 && item.FindItemFeatureByID("neuroActivePerfumeSelling") == null) market += 15;
                    if (client.perfumeInfluence == 2 && item.FindItemFeatureByID("pheromonePerfumeSelling") == null) market += 25;
                    if (HealthData.HasAnyAddiction()) market -= PlayerStore.Instance.healthData.GetTotalAddictionPenalty();
                    if (StartingPerk.IsAwfulNegotiator()) market -= 5;

                    long extra = item.FindItemFeatureByID("retailMarkUp") == null ? market + retail : market;
                    long value = PlayerQuote(item, previewDiscount, extra,
                        (stock, modifier) => stock.GetCurrentValue(false, true, true, false, modifier));
                    if (value <= 0) continue;
                    var route = new RouteItem { Facts = facts, Remaining = units,
                        Native = new NativeSource { Item = item, Grid = grid } };
                    yield return new Candidate { Route = route, Item = item, Source = grid, Units = units, Risk = risk,
                        Preference = AreaPolicy.StockPreference(rule, sourceRule, facts), EventMod = eventMod,
                        Chilled = Fridge.Ready(item, cold), WholePrice = value };
                }
            }
        }

        // Player bargaining affects affordability only. EventMod always comes from StoreEventManager.
        internal static long PlayerQuote(GameItem item, ItemFeature preview, long extra, Func<GameItem, long, long> quote)
        {
            if (preview == null || item.FindItemFeatureByID("bargainDiscount") != null) return quote(item, extra);
            // Preview the same feature as OfferDiscount before native rounding. Do not
            // trigger item-added callbacks or leave the preview on unsold stock.
            item.itemFeatures.Add(preview);
            try { return quote(item, extra); }
            finally { item.itemFeatures.Remove(preview); }
        }

        internal static bool HasSelection(Rule rule)
        {
            return rule.Input && RestrictsStock(rule.Positive);
        }

        private static bool RestrictsStock(FilterNode filter)
        {
            return !filter.Group || filter.Not || filter.Children.Count != 0;
        }

        internal static bool AllowsStock(Rule rule, FilterFacts facts, ISet<string> excluded = null, bool finishedWine = false)
        {
            if (SharedStockExclusions.Excludes(excluded, facts, finishedWine) || rule.Negative.Matches(facts)) return false;
            if (!rule.Input) return true;
            var positive = rule.Positive;
            return !RestrictsStock(positive) || positive.Matches(facts);
        }

        internal static bool CanTakeColdStock(GameItem item, ColdZone zone)
        {
            return zone == ColdZone.None || Fridge.Ready(item, zone);
        }

        private static (List<Move> Moves, long Total) Plan(List<Candidate> stock, RouteTarget target, int budget, int original,
            int limit, bool requireVariety, HashSet<string> alreadyOffered, CounterCrime crime, long crimeTotal,
            MarketDownPolicy downPolicy, int downThreshold, bool preferMarkup)
        {
            var best = new List<Move>();
            long bestTotal = original;
            if (stock.Count == 0) return (best, bestTotal);
            // Check different packing orders because one large item can block the best small-item combination.
            var ranked = stock.OrderBy(i => i.Risk.Priority)
                .ThenBy(i => MarketEvents.IsDeferredCounter(i.EventMod, downPolicy, downThreshold) ? 1 : 0)
                .ThenByDescending(i => MarketEvents.CounterMarkupPriority(i.EventMod, preferMarkup))
                .ThenByDescending(i => i.Preference)
                .ThenByDescending(i => i.Chilled);
            var orders = new List<List<Candidate>>();
            void AddOrder(IEnumerable<Candidate> sequence)
            {
                var ordered = sequence.ToList();
                foreach (var existing in orders)
                    if (existing.SequenceEqual(ordered)) return;
                orders.Add(ordered);
            }
            AddOrder(ranked.ThenByDescending(i => i.WholePrice));
            AddOrder(ranked.ThenBy(i => i.WholePrice));
            AddOrder(ranked.ThenByDescending(i => (double)i.WholePrice / Math.Max(1L, (long)i.Item.modifiedShape.globalWidth * i.Item.modifiedShape.globalHeight)));
            AddOrder(ranked.ThenBy(i => Math.Abs(i.WholePrice - (budget - original))));

            // Until another unit becomes affordable, the same order repeats the
            // exact same placements. Only reuse within this synchronous Plan call.
            var nextChange = new long[orders.Count];
            void Consider(long ceiling, bool ascending)
            {
                for (int index = 0; index < orders.Count; index++)
                {
                    if (ascending && ceiling < nextChange[index]) continue;
                    var order = orders[index];
                    long next = long.MaxValue;
                    var trial = new List<Move>();
                    var space = new PreviewSpace(new RouteReport());
                    var used = requireVariety ? new HashSet<string>(alreadyOffered, StringComparer.Ordinal) : null;
                    long total = original, pendingCrime = crimeTotal;
                    foreach (var candidate in order)
                    {
                        if (requireVariety && used.Contains(candidate.Item.identifier)) continue;
                        int units = FitBudget(candidate, ceiling - total, crime, pendingCrime);
                        if (units < candidate.Units)
                        {
                            long more = total + candidate.Price(units + 1);
                            // A crime cap can bind before price does. Retry conservatively.
                            next = Math.Min(next, more > ceiling ? more : ceiling + 1);
                        }
                        if (units <= 0) continue;
                        int reserved = 0;
                        do
                        {
                            int amount = space.Put(candidate.Route, target, units - reserved).Amount;
                            if (amount <= 0) break;
                            reserved += amount;
                        } while (reserved < units && !requireVariety);
                        if (reserved <= 0) continue;
                        long price = candidate.Price(reserved);
                        total += price;
                        if (candidate.Risk.IsRisky) pendingCrime += crime.Estimate(candidate.Risk, price);
                        trial.Add(new Move { Stock = candidate, Units = reserved });
                        if (requireVariety) used.Add(candidate.Item.identifier);
                        if (BetterTotal(total, bestTotal, budget, limit))
                        {
                            best.Clear();
                            best.AddRange(trial);
                            bestTotal = total;
                        }
                        // Later orders cannot improve an exact normal quote. Rounded
                        // quotes still run their own ceiling search below.
                        if (ceiling == budget && bestTotal == budget) return;
                        if (bestTotal == (long)budget + 1) return;
                        if (total == ceiling) { next = ceiling + 1; break; }
                    }
                    nextChange[index] = next;
                }
            }

            long previous = budget;
            foreach (long ceiling in QuoteCeilings(budget, limit))
            {
                Consider(ceiling, true);
                if (bestTotal > budget)
                {
                    // A custom cap may be large. Refine the smallest gap we found without
                    // running the inventory preview once for every extra credit.
                    for (long lower = previous + 1; lower < bestTotal;)
                    {
                        long probe = lower + (bestTotal - lower - 1) / 2;
                        Consider(probe, false);
                        if (bestTotal > probe) lower = probe + 1;
                    }
                    break;
                }
                previous = ceiling;
            }
            return (best, bestTotal);
        }

        internal static IEnumerable<long> QuoteCeilings(int budget, int limit)
        {
            yield return budget;
            long maximum = Math.Min(int.MaxValue, (long)budget + limit);
            for (long gap = 1; budget + gap < maximum; gap = gap < 10 ? gap + 1 : gap * 2)
                yield return budget + gap;
            if (maximum > budget) yield return maximum;
        }

        internal static bool BetterTotal(long next, long prior, long budget, int limit)
        {
            if (next > budget)
                return limit > 0 && next - budget <= limit && (prior <= budget || next < prior);
            return prior <= budget && next > prior;
        }

        private static int FitBudget(Candidate stock, long left, CounterCrime crime, long pending)
        {
            int low = 0;
            int high = stock.Units;
            while (low < high)
            {
                int middle = low + (high - low) / 2 + 1;
                long price = stock.Price(middle);
                if (price <= left && CounterCrime.CanAdd(crime.Limit, pending, stock.Risk, crime.Estimate(stock.Risk, price))) low = middle;
                else high = middle - 1;
            }
            return low;
        }
    }
}
