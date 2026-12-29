//Copyright (c) 2026 Denys Dragunov, dragunovdenis@gmail.com
//Permission is hereby granted, free of charge, to any person obtaining a copy
//of this software and associated documentation files(the "Software"), to deal
//in the Software without restriction, including without limitation the rights
//to use, copy, modify, merge, publish, distribute, sublicense, and /or sell
//copies of the Software, and to permit persons to whom the Software is furnished
//to do so, subject to the following conditions :

//The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

//THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
//INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
//PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
//HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
//OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
//SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;

namespace BAnalyzerCore.TradeSim;

/// <summary>
/// Loads the prices the performance of a simulated account is measured with.
/// </summary>
public static class PriceHistoryLoader
{
    /// <summary>
    /// Duration of a daily candle.
    /// </summary>
    private const int SecondsInDay = 24 * 60 * 60;

    /// <summary>
    /// Duration of a one-minute candle.
    /// </summary>
    private const int SecondsInMinute = 60;

    /// <summary>
    /// Loads the given prices: the daily prices of the coins from the day of the start up to now
    /// and their prices at the given minutes. Never throws: what can't be loaded is absent from the result.
    /// </summary>
    /// <param name="clients">The exchanges to ask, the preferred one first ("null" items are skipped).
    /// The daily prices of a coin are taken from the first exchange whose history reaches back to the start,
    /// or from the one with the longest history if none does.</param>
    /// <param name="needs">The prices to load.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <param name="previous">The prices loaded the last time, or "null". If they belong to the same start,
    /// they are kept where the exchanges do not answer this time, and the prices of the minutes that
    /// are known already are not requested again.</param>
    public static async Task<PriceHistory> LoadAsync(IReadOnlyList<IClientCached> clients, PriceNeeds needs,
        DateTime utcNow, PriceHistory previous = null)
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(needs);

        if (needs.StartUtc == null)
            return PriceHistory.Empty;

        var start = needs.StartUtc.Value;
        var known = previous != null && previous.StartUtc == start ? previous : PriceHistory.Empty;
        var coins = needs.Coins.Where(x => !string.IsNullOrEmpty(x)).Distinct().ToArray();
        var minutes = needs.Points.Where(x => x.Coin != null).GroupBy(x => x.Coin)
            .ToDictionary(x => x.Key, x => x.Select(y => PricePoint.Floor(y.Minute)).Distinct().Order().ToArray());

        var loaded = await Task.WhenAll(coins.Select(x => LoadCoinAsync(clients, x,
            minutes.GetValueOrDefault(x) ?? [], start, utcNow, known))).ConfigureAwait(false);

        var closes = new Dictionary<string, IReadOnlyList<DailyPrice>>();
        var prices = new Dictionary<PricePoint, decimal>();

        for (var i = 0; i < coins.Length; i++)
        {
            closes[coins[i]] = loaded[i].Closes;

            foreach (var (minute, price) in loaded[i].Prices)
                prices[new PricePoint(coins[i], minute)] = price;
        }

        return new PriceHistory(start, closes, prices);
    }

    /// <summary>
    /// Loads the prices of the given coin: its daily prices and its prices at the given minutes.
    /// </summary>
    private static async Task<(IReadOnlyList<DailyPrice> Closes, Dictionary<DateTime, decimal> Prices)>
        LoadCoinAsync(IReadOnlyList<IClientCached> clients, string coin, IReadOnlyList<DateTime> minutes,
            DateTime startUtc, DateTime utcNow, PriceHistory known)
    {
        var symbol = coin + TradeSimulator.QuoteAsset;
        var available = clients.Where(x => x != null).ToList();

        IReadOnlyList<DailyPrice> closes = Array.Empty<DailyPrice>();
        IClientCached source = null;

        foreach (var client in available)
        {
            var candidate = await LoadClosesAsync(client, symbol, startUtc, utcNow).ConfigureAwait(false);

            if (candidate.Count > 0 && (closes.Count == 0 || candidate[0].Day < closes[0].Day))
                (closes, source) = (candidate, client);

            // An exchange that listed the coin after the start can't value the days before the listing.
            if (closes.Count > 0 && closes[0].Day <= startUtc.Date)
                break;
        }

        // The exchange the daily prices came from is asked for the others first, so that they can be compared.
        if (source != null)
        {
            available.Remove(source);
            available.Insert(0, source);
        }

        var prices = new Dictionary<DateTime, decimal>();

        foreach (var minute in minutes)
        {
            if (known.GetPriceAt(coin, minute) is { } price)
            {
                prices[minute] = price;
                continue;
            }

            // Without the daily prices the exchanges are not reachable or do not have the coin,
            // and before the first of them the coin had no price.
            if (source == null || minute.AddMinutes(1) <= closes[0].Day)
                continue;

            foreach (var client in available)
            {
                if (await LoadMinutePriceAsync(client, symbol, minute).ConfigureAwait(false) is not { } loaded)
                    continue;

                prices[minute] = loaded;
                break;
            }
        }

        // What was loaded before fills the days that are missing this time: an exchange that does not
        // answer for a moment must not take away the prices that are known already.
        return (known.GetCloses(coin).Concat(closes).ToArray(), prices);
    }

    /// <summary>
    /// Returns the granularity of the given duration supported by the given exchange
    /// (an invalid one if there is none).
    /// </summary>
    private static TimeGranularity FindGranularity(IClientCached client, int seconds) =>
        client.Granularities?.FirstOrDefault(x => x.IsValid && x.Seconds == seconds) ?? TimeGranularity.Invalid;

    /// <summary>
    /// Returns the candles of the given symbol in the given interval, the oldest first,
    /// or an empty list if they could not be retrieved.
    /// </summary>
    private static async Task<IReadOnlyList<KLine>> LoadKLinesAsync(IClientCached client, string symbol,
        int granularitySeconds, DateTime begin, DateTime end)
    {
        try
        {
            var granularity = FindGranularity(client, granularitySeconds);

            if (!granularity.IsValid)
                return Array.Empty<KLine>();

            var (data, success) = await client.GetKLinesAsync(symbol, granularity, begin, end,
                ensureLatestData: true).ConfigureAwait(false);

            if (!success || data == null)
                return Array.Empty<KLine>();

            // The gaps in trading are filled with invalid candles.
            return data.Where(x => x != null && !x.IsInvalid()).OrderBy(x => x.OpenTime).ToArray();
        }
        catch (Exception)
        {
            // An exchange that fails is treated like one that does not have the prices.
            return Array.Empty<KLine>();
        }
    }

    /// <summary>
    /// Returns the daily closing prices of the given symbol from the day of <paramref name="startUtc"/> up to now.
    /// </summary>
    private static async Task<IReadOnlyList<DailyPrice>> LoadClosesAsync(IClientCached client, string symbol,
        DateTime startUtc, DateTime utcNow)
    {
        var begin = startUtc.Date;
        // The clock may have been set back since the start.
        var end = utcNow > startUtc ? utcNow : startUtc;

        var sticks = await LoadKLinesAsync(client, symbol, SecondsInDay, begin, end).ConfigureAwait(false);
        var result = new List<DailyPrice>(sticks.Count);

        foreach (var stick in sticks)
            if (stick.OpenTime >= begin && TradeSimulator.TryToDecimalPrice(stick.ClosePrice, out var close))
                result.Add(new DailyPrice(stick.OpenTime.Date, close));

        return result;
    }

    /// <summary>
    /// Returns the price of the given symbol in the given minute: the closing price of the one-minute
    /// candle that opens at it, or "null" if it is not available.
    /// </summary>
    private static async Task<decimal?> LoadMinutePriceAsync(IClientCached client, string symbol, DateTime minute)
    {
        var sticks = await LoadKLinesAsync(client, symbol, SecondsInMinute, minute, minute.AddMinutes(1))
            .ConfigureAwait(false);
        var stick = sticks.LastOrDefault(x => x.OpenTime == minute);

        return stick != null && TradeSimulator.TryToDecimalPrice(stick.ClosePrice, out var price) ? price : null;
    }
}
