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

namespace BAnalyzerCore.TradeSim;

/// <summary>
/// Closing price of a coin (USDT per coin) on a day.
/// </summary>
/// <param name="Day">The day (UTC, the time part is zero).</param>
/// <param name="Close">The closing price; for the current day, the latest known price.</param>
public readonly record struct DailyPrice(DateTime Day, decimal Close);

/// <summary>
/// A coin and a minute its price is needed (or known) at.
/// </summary>
/// <param name="Coin">The coin, e.g. "BTC".</param>
/// <param name="Minute">The beginning of the minute (UTC).</param>
public readonly record struct PricePoint(string Coin, DateTime Minute)
{
    /// <summary>
    /// Returns the point of the given coin at the minute the given moment falls into.
    /// </summary>
    public static PricePoint At(string coin, DateTime timeUtc) => new(coin, Floor(timeUtc));

    /// <summary>
    /// Returns the beginning of the minute the given moment falls into.
    /// </summary>
    public static DateTime Floor(DateTime timeUtc) =>
        new(timeUtc.Ticks - timeUtc.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);
}

/// <summary>
/// The prices that are needed to measure the performance of an account.
/// </summary>
/// <param name="StartUtc">The moment the measurement starts at or "null" if there is nothing to measure.</param>
/// <param name="Coins">The coins whose daily prices are needed, starting from the day of the start.</param>
/// <param name="Points">The moments the price of a coin is needed at.</param>
public sealed record PriceNeeds(DateTime? StartUtc, IReadOnlyList<string> Coins, IReadOnlyList<PricePoint> Points)
{
    /// <summary>
    /// "True" if the prices loaded for the given needs are all these needs ask for.
    /// </summary>
    public bool AreCoveredBy(PriceNeeds loaded)
    {
        if (loaded == null)
            return false;

        if (StartUtc == null || Coins.Count == 0)
            return true;

        return loaded.StartUtc == StartUtc && Coins.All(loaded.Coins.ToHashSet().Contains) &&
               Points.All(loaded.Points.ToHashSet().Contains);
    }
}

/// <summary>
/// The prices the performance of a simulated account is measured with.
/// </summary>
public sealed class PriceHistory
{
    /// <summary>
    /// A history without any prices.
    /// </summary>
    public static PriceHistory Empty { get; } = new(DateTime.MinValue,
        new Dictionary<string, IReadOnlyList<DailyPrice>>(), new Dictionary<PricePoint, decimal>());

    /// <summary>
    /// Daily prices of each coin, the oldest first.
    /// </summary>
    private readonly Dictionary<string, DailyPrice[]> _closes = new();

    /// <summary>
    /// Prices of the coins at single minutes.
    /// </summary>
    private readonly Dictionary<PricePoint, decimal> _prices = new();

    /// <summary>
    /// The start of the measurement the prices were loaded for (UTC).
    /// </summary>
    public DateTime StartUtc { get; }

    /// <summary>
    /// The coins that have daily prices.
    /// </summary>
    public IReadOnlyCollection<string> Coins => _closes.Keys;

    /// <summary>
    /// The known prices of the coins at single minutes.
    /// </summary>
    public IReadOnlyDictionary<PricePoint, decimal> Prices => _prices;

    /// <summary>
    /// Constructor; the daily prices may come in any order, the entries without a positive price are dropped
    /// and the last one of several entries of a day is kept.
    /// </summary>
    public PriceHistory(DateTime startUtc, IReadOnlyDictionary<string, IReadOnlyList<DailyPrice>> closes,
        IReadOnlyDictionary<PricePoint, decimal> prices)
    {
        ArgumentNullException.ThrowIfNull(closes);
        ArgumentNullException.ThrowIfNull(prices);

        StartUtc = startUtc;

        foreach (var (coin, daily) in closes)
        {
            var days = (daily ?? Array.Empty<DailyPrice>()).Where(x => x.Close > 0)
                .GroupBy(x => x.Day.Date).Select(x => new DailyPrice(x.Key, x.Last().Close))
                .OrderBy(x => x.Day).ToArray();

            if (days.Length > 0)
                _closes[coin] = days;
        }

        foreach (var (point, price) in prices)
            if (price > 0 && point.Coin != null)
                _prices[PricePoint.At(point.Coin, point.Minute)] = price;
    }

    /// <summary>
    /// Returns the daily prices of the given coin, the oldest first (an empty list if there are none).
    /// </summary>
    public IReadOnlyList<DailyPrice> GetCloses(string coin) =>
        coin != null && _closes.TryGetValue(coin, out var days) ? days : Array.Empty<DailyPrice>();

    /// <summary>
    /// Returns the closing price of the given coin on the given day or, if the day has none,
    /// on the closest earlier day that has one; "null" if there is no such day.
    /// </summary>
    public decimal? GetClose(string coin, DateTime day)
    {
        if (coin == null || !_closes.TryGetValue(coin, out var days))
            return null;

        // The last entry that is not later than the given day.
        var (low, high) = (0, days.Length - 1);
        decimal? result = null;

        while (low <= high)
        {
            var middle = low + (high - low) / 2;

            if (days[middle].Day <= day.Date)
            {
                result = days[middle].Close;
                low = middle + 1;
            }
            else
                high = middle - 1;
        }

        return result;
    }

    /// <summary>
    /// Returns the first daily price of the given coin that is not earlier than the given day
    /// or "null" if there is none.
    /// </summary>
    public DailyPrice? GetFirstClose(string coin, DateTime day)
    {
        if (coin == null || !_closes.TryGetValue(coin, out var days))
            return null;

        foreach (var price in days)
            if (price.Day >= day.Date)
                return price;

        return null;
    }

    /// <summary>
    /// Returns the price of the given coin in the minute the given moment falls into or "null" if it is not known.
    /// </summary>
    public decimal? GetPriceAt(string coin, DateTime timeUtc) =>
        coin != null && _prices.TryGetValue(PricePoint.At(coin, timeUtc), out var price) ? price : null;
}

/// <summary>
/// The figures that describe a series of daily returns.
/// </summary>
/// <param name="TotalReturn">The return over the whole period up to now (a fraction, 0.1 = 10 %).</param>
/// <param name="MeanDailyReturn">The mean of the returns of the full days or "null" if there is no full day.</param>
/// <param name="DailyDeviation">The sample deviation of the returns of the full days
/// or "null" if there are fewer than two full days.</param>
/// <param name="SharpeRatio">The annualized Sharpe ratio (see <see cref="PerformanceCalculator"/>)
/// or "null" if the deviation is not known or is zero.</param>
public sealed record PerformanceFigures(double TotalReturn, double? MeanDailyReturn, double? DailyDeviation,
    double? SharpeRatio);

/// <summary>
/// The share of a coin in the portfolio the trading is compared with.
/// </summary>
/// <param name="Coin">The coin, e.g. "BTC".</param>
/// <param name="Weight">Its share of the value at the start (a fraction).</param>
public sealed record HoldingShare(string Coin, double Weight);

/// <summary>
/// The performance of a simulated account.
/// </summary>
public sealed record PerformanceReport
{
    /// <summary>
    /// Why there are no figures, or "null" if there are.
    /// </summary>
    public string Problem { get; init; }

    /// <summary>
    /// The coins that have no price history for some of the time they were held. They are valued at the price
    /// of their last trade, or at nothing if they have not been traded, so the figures are approximate.
    /// </summary>
    public IReadOnlyList<string> UnpricedCoins { get; init; } = [];

    /// <summary>
    /// The moment the measurement starts at: the time of the first transfer (UTC).
    /// </summary>
    public DateTime? SinceUtc { get; init; }

    /// <summary>
    /// The number of full days the daily figures are calculated from.
    /// </summary>
    public int FullDays { get; init; }

    /// <summary>
    /// What was paid into the account minus what was taken out of it (USDT).
    /// </summary>
    public decimal PaidIn { get; init; }

    /// <summary>
    /// The current value of the account (USDT).
    /// </summary>
    public decimal Value { get; init; }

    /// <summary>
    /// <see cref="Value"/> minus <see cref="PaidIn"/>.
    /// </summary>
    public decimal Profit => Value - PaidIn;

    /// <summary>
    /// The figures of the account as it was traded.
    /// </summary>
    public PerformanceFigures Trading { get; init; }

    /// <summary>
    /// The figures of the same money put into the coins at the start and held,
    /// or "null" if they can't be calculated (see <see cref="HoldingProblem"/>).
    /// </summary>
    public PerformanceFigures Holding { get; init; }

    /// <summary>
    /// Why <see cref="Holding"/> is missing, or "null" if it is not.
    /// </summary>
    public string HoldingProblem { get; init; }

    /// <summary>
    /// The coins of the held portfolio, the largest share first.
    /// </summary>
    public IReadOnlyList<HoldingShare> HoldingMix { get; init; } = [];

    /// <summary>
    /// "True" if the figures have been calculated.
    /// </summary>
    public bool IsAvailable => Problem == null;
}

/// <summary>
/// Calculates the performance of a simulated account from its transfers, its trades and the prices of its coins.
/// </summary>
/// <remarks>
/// <para>
/// The account is replayed from its first transfer on. It is valued at the end of every day (UTC) at the
/// closing prices, the current day at the current prices, and at the moment of every deposit and withdrawal
/// at the prices of that minute. Between two such moments nothing enters or leaves the account, so the change
/// of its value is the return of that stretch of time. The return of a day is the product of the returns of
/// its stretches, and the total return is the product of the daily ones (time-weighted): deposits and
/// withdrawals are neither gains nor losses. If the price of a coin at the minute of a transfer is not known,
/// a deposit is taken to have been made at the end of the previous day and a withdrawal at the end of its day.
/// </para>
/// <para>
/// A stretch the account starts with less than <see cref="MinMeasuredValue"/> is not measured: there is
/// nothing to gain or to lose with, and what a few forgotten cents do must not count as a return.
/// </para>
/// <para>
/// The mean and the (sample) deviation are taken over the full days: the days that are over and that the
/// account was measured on from the beginning to the end. The day of the first deposit is not one of them.
/// The Sharpe ratio is mean / deviation * sqrt(365), with a risk-free rate of zero.
/// </para>
/// <para>
/// The trading is compared with holding: the coins that were bought are bought at the start instead,
/// in proportion to the USDT spent on each of them over the whole history, and never sold.
/// Each coin is charged the fee rate of its first purchase once. Deposits and withdrawals are
/// thought to be spread over that portfolio pro rata, which leaves its return unchanged, and it is
/// measured over the same stretches of time as the account. A coin that had no price at the start
/// waits in USDT until the first day it has one.
/// </para>
/// </remarks>
public static class PerformanceCalculator
{
    /// <summary>
    /// Number of days a year has for the annualization of the Sharpe ratio (the coins are traded every day).
    /// </summary>
    public const int DaysPerYear = 365;

    /// <summary>
    /// The longest period that is measured (a history with dates further apart is taken for a damaged one).
    /// </summary>
    public const int MaxDays = 36_600;

    /// <summary>
    /// The value (USDT) an account must have for its return to be measured.
    /// </summary>
    public const decimal MinMeasuredValue = 1m;

    /// <summary>
    /// A deviation below this value is taken for zero.
    /// </summary>
    private const double MinDeviation = 1e-12;

    /// <summary>
    /// The asset the accounts are valued in.
    /// </summary>
    private const string QuoteAsset = TradeSimulator.QuoteAsset;

    /// <summary>
    /// A transfer or a trade (exactly one of the two is set).
    /// </summary>
    private readonly record struct Event(TransferRecord Transfer, TradeRecord Trade)
    {
        /// <summary>
        /// Time of the event (UTC).
        /// </summary>
        public DateTime TimeUtc => Transfer?.TimeUtc ?? Trade.TimeUtc;
    }

    /// <summary>
    /// A moment the account is valued at.
    /// </summary>
    /// <param name="Day">Index of the day the moment belongs to (-1: before the first day).</param>
    /// <param name="Time">The moment itself, or "null" for the end of the day.</param>
    /// <param name="IsStart">"True" for the moment of the first transfer.</param>
    private readonly record struct Moment(int Day, DateTime? Time, bool IsStart = false);

    /// <summary>
    /// What the replay of an account yields.
    /// </summary>
    private sealed class Replay
    {
        /// <summary>
        /// Value of the account at the end of each day.
        /// </summary>
        public decimal[] Values;

        /// <summary>
        /// The factor the account grew by on each day, over the measured stretches of the day.
        /// </summary>
        public double[] Growth;

        /// <summary>
        /// "True" for the days that have a measured stretch.
        /// </summary>
        public bool[] Counts;

        /// <summary>
        /// "True" for the days that were measured from the beginning to the end.
        /// </summary>
        public bool[] Whole;

        /// <summary>
        /// The measured stretches of each day; consecutive stretches are joined.
        /// </summary>
        public List<(Moment From, Moment To)>[] Stretches;

        /// <summary>
        /// What entered the account minus what left it (USDT).
        /// </summary>
        public decimal PaidIn;

        /// <summary>
        /// USDT spent on each coin (the value of a coin that was transferred in counts as spent on it).
        /// </summary>
        public readonly Dictionary<string, decimal> Spent = new();

        /// <summary>
        /// The fee rate that was in effect when each coin entered the account for the first time.
        /// </summary>
        public readonly Dictionary<string, decimal> EntryFees = new();

        /// <summary>
        /// The balances after the last event.
        /// </summary>
        public readonly Dictionary<string, decimal> Balances = new();

        /// <summary>
        /// The coins that had to be valued without a price history.
        /// </summary>
        public readonly SortedSet<string> Unpriced = new(StringComparer.Ordinal);

        /// <summary>
        /// "True" if a balance became negative, i.e. the events do not describe a possible account.
        /// </summary>
        public bool IsInconsistent;
    }

    /// <summary>
    /// Returns the prices that are needed to measure the given account.
    /// </summary>
    public static PriceNeeds GetPriceNeeds(TradeSimulator simulator)
    {
        ArgumentNullException.ThrowIfNull(simulator);

        var events = GetEvents(simulator);

        if (events.Count == 0)
            return new PriceNeeds(null, [], []);

        var start = simulator.Transfers[0].TimeUtc;
        var coins = events.Select(x => x.Transfer?.Asset ?? x.Trade.Asset)
            .Where(x => x != QuoteAsset).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();

        // The held portfolio is bought at the start.
        var points = new HashSet<PricePoint>(coins.Select(x => PricePoint.At(x, start)));
        var balances = new Dictionary<string, decimal>();

        void AddHeld(DateTime time)
        {
            foreach (var (asset, amount) in balances)
                if (amount != 0 && asset != QuoteAsset)
                    points.Add(PricePoint.At(asset, time));

            // The account may be (next to) empty: if its measurement stops or resumes here,
            // so does that of the held portfolio, which then has to be valued as well.
            if (balances.GetValueOrDefault(QuoteAsset) < MinMeasuredValue)
                foreach (var coin in coins)
                    points.Add(PricePoint.At(coin, time));
        }

        foreach (var (transfer, trade) in events)
        {
            if (transfer != null)
            {
                AddHeld(transfer.TimeUtc);
                balances[transfer.Asset] = balances.GetValueOrDefault(transfer.Asset) + transfer.Amount;
                AddHeld(transfer.TimeUtc);
            }
            else
                Apply(balances, trade);
        }

        return new PriceNeeds(start, coins, points.OrderBy(x => x.Minute).ThenBy(x => x.Coin, StringComparer.Ordinal)
            .ToArray());
    }

    /// <summary>
    /// Calculates the performance of the given account.
    /// </summary>
    /// <param name="simulator">The account.</param>
    /// <param name="history">The prices <see cref="GetPriceNeeds"/> asks for.</param>
    /// <param name="currentPrices">The current prices of (some of) the coins; they take precedence
    /// over the prices of the current day in <paramref name="history"/>.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    public static PerformanceReport Calculate(TradeSimulator simulator, PriceHistory history,
        IReadOnlyDictionary<string, decimal> currentPrices, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(simulator);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(currentPrices);

        try
        {
            return CalculateChecked(simulator, history, currentPrices, utcNow);
        }
        catch (OverflowException)
        {
            return new PerformanceReport
            {
                Problem = "The amounts are too large to calculate the performance.",
                SinceUtc = simulator.Transfers.Count > 0 ? simulator.Transfers[0].TimeUtc : null,
            };
        }
    }

    /// <summary>
    /// Calculates the performance of the given account; an arithmetic overflow is left to the caller.
    /// </summary>
    private static PerformanceReport CalculateChecked(TradeSimulator simulator, PriceHistory history,
        IReadOnlyDictionary<string, decimal> currentPrices, DateTime utcNow)
    {
        var events = GetEvents(simulator);

        if (events.Count == 0)
            return new PerformanceReport { Problem = $"Deposit {QuoteAsset} to start measuring the performance." };

        var start = simulator.Transfers[0].TimeUtc;
        var firstDay = start.Date;
        var today = utcNow.Date;

        // The identifiers order the events, not the clock; an event is never put before its predecessor.
        var eventDays = new int[events.Count];
        var day = firstDay;

        for (var i = 0; i < events.Count; i++)
        {
            var eventDay = events[i].TimeUtc.Date;
            day = eventDay > day ? eventDay : day;

            if ((day - firstDay).Days >= MaxDays)
                break;

            eventDays[i] = (day - firstDay).Days;
        }

        var lastDay = today > day ? today : day;
        var dayCount = (lastDay - firstDay).Days + 1;

        if (dayCount > MaxDays)
            return new PerformanceReport { Problem = "The dates of the history are not valid.", SinceUtc = start };

        // The last day is the current one: it has not closed yet.
        decimal? PriceOn(string coin, int dayIndex) =>
            dayIndex == dayCount - 1 && currentPrices.TryGetValue(coin, out var current) && current > 0
                ? current
                : history.GetClose(coin, firstDay.AddDays(dayIndex));

        var replay = Run(events, eventDays, dayCount, history, PriceOn);

        if (replay.IsInconsistent || !MatchesBalances(replay.Balances, simulator.Balances))
            return new PerformanceReport
            {
                Problem = "The recorded deposits, withdrawals and trades do not add up to the balances, " +
                          "so the performance can't be calculated.",
                SinceUtc = start,
            };

        // Only the days that are over take part in the daily figures.
        var fullDays = Math.Clamp((today - firstDay).Days, 0, dayCount);
        var sample = Enumerable.Range(0, dayCount).Select(x => x < fullDays && replay.Whole[x]).ToArray();

        var holdingGrowth = GetHoldingGrowth(replay, history, start, firstDay, dayCount, PriceOn,
            out var mix, out var holdingProblem);

        return new PerformanceReport
        {
            SinceUtc = start,
            FullDays = sample.Count(x => x),
            PaidIn = replay.PaidIn,
            Value = replay.Values[^1],
            UnpricedCoins = replay.Unpriced.ToArray(),
            Trading = Summarize(replay.Growth, replay.Counts, sample),
            Holding = holdingGrowth != null ? Summarize(holdingGrowth, replay.Counts, sample) : null,
            HoldingProblem = holdingProblem,
            HoldingMix = mix,
        };
    }

    /// <summary>
    /// Returns the transfers and the trades of the given account in the order they happened in,
    /// starting from the first transfer (the trades made before it are not measured).
    /// </summary>
    private static List<Event> GetEvents(TradeSimulator simulator)
    {
        var transfers = simulator.Transfers;
        var result = new List<Event>();

        if (transfers.Count == 0)
            return result;

        var next = 0;

        foreach (var trade in simulator.Trades.Where(x => x.Id > transfers[0].LastTradeId))
        {
            for (; next < transfers.Count && transfers[next].LastTradeId < trade.Id; next++)
                result.Add(new Event(transfers[next], null));

            result.Add(new Event(null, trade));
        }

        for (; next < transfers.Count; next++)
            result.Add(new Event(transfers[next], null));

        return result;
    }

    /// <summary>
    /// Applies the given trade to the given balances; returns "false" if a balance has become negative.
    /// </summary>
    private static bool Apply(Dictionary<string, decimal> balances, TradeRecord trade)
    {
        var isBuy = trade.Side == TradeSide.Buy;
        var quote = balances.GetValueOrDefault(QuoteAsset) + (isBuy ? -trade.QuoteAmount : trade.QuoteAmount);
        balances[QuoteAsset] = quote;

        var coin = balances.GetValueOrDefault(trade.Asset) + (isBuy ? trade.CoinAmount : -trade.CoinAmount);
        balances[trade.Asset] = coin;

        var charged = balances.GetValueOrDefault(trade.FeeAsset) - trade.Fee;
        balances[trade.FeeAsset] = charged;

        return quote >= 0 && coin >= 0 && charged >= 0;
    }

    /// <summary>
    /// Replays the given events day by day.
    /// </summary>
    /// <param name="events">The events in the order they happened in; the first one is a transfer.</param>
    /// <param name="eventDays">Index of the day of each event.</param>
    /// <param name="dayCount">The number of days to replay.</param>
    /// <param name="history">The prices at the moments of the transfers.</param>
    /// <param name="priceOn">Returns the price of a coin at the end of the day with the given index.</param>
    private static Replay Run(IReadOnlyList<Event> events, IReadOnlyList<int> eventDays, int dayCount,
        PriceHistory history, Func<string, int, decimal?> priceOn)
    {
        var result = new Replay
        {
            Values = new decimal[dayCount],
            Growth = new double[dayCount],
            Counts = new bool[dayCount],
            Whole = new bool[dayCount],
            Stretches = new List<(Moment From, Moment To)>[dayCount],
        };

        var balances = result.Balances;
        var lastTradePrices = new Dictionary<string, decimal>();
        var start = events[0].TimeUtc;
        var next = 0;

        // The price at the end of a day; a coin without a price history is valued at the price
        // of its last trade, and at nothing if it has not been traded.
        decimal DayPrice(string coin, int dayIndex)
        {
            if (priceOn(coin, dayIndex) is { } price)
                return price;

            result.Unpriced.Add(coin);
            return lastTradePrices.GetValueOrDefault(coin);
        }

        // The price at the moment of a transfer made on the given day. Without the price of the minute,
        // a deposit is taken to have been made at the end of the previous day and a withdrawal at the end
        // of its own day: the fallback day says which.
        decimal TransferPrice(string coin, DateTime time, int dayIndex, int fallbackDay) =>
            history.GetPriceAt(coin, time) ?? priceOn(coin, fallbackDay) ?? DayPrice(coin, dayIndex);

        // The value of the account at the end of the given day or, if the time is given,
        // at the moment of a transfer made on that day.
        decimal Value(int dayIndex, DateTime? time, int fallbackDay)
        {
            var total = 0m;

            foreach (var (asset, amount) in balances)
                if (amount != 0)
                    total += asset == QuoteAsset ? amount :
                        amount * (time != null ? TransferPrice(asset, time.Value, dayIndex, fallbackDay)
                            : DayPrice(asset, dayIndex));

            return total;
        }

        // The value the current stretch started with, and whether it is enough to measure a return.
        var stretchValue = 0m;
        var measured = false;
        var stretchStart = new Moment(-1, null);

        for (var d = 0; d < dayCount; d++)
        {
            var growth = 1.0;
            result.Whole[d] = measured;
            result.Stretches[d] = new List<(Moment From, Moment To)>();

            for (; next < events.Count && eventDays[next] == d; next++)
            {
                var (transfer, trade) = events[next];

                if (trade != null)
                {
                    if (!Apply(balances, trade))
                        result.IsInconsistent = true;

                    lastTradePrices[trade.Asset] = trade.Price;

                    if (trade.Side == TradeSide.Buy)
                    {
                        result.Spent[trade.Asset] = result.Spent.GetValueOrDefault(trade.Asset) + trade.QuoteAmount;
                        result.EntryFees.TryAdd(trade.Asset, trade.FeeRate);
                    }

                    continue;
                }

                var fallbackDay = transfer.Amount > 0 && d > 0 ? d - 1 : d;
                var moment = new Moment(d, transfer.TimeUtc, transfer.TimeUtc == start);
                var before = Value(d, transfer.TimeUtc, fallbackDay);

                if (measured)
                {
                    growth *= (double)(before / stretchValue);
                    result.Counts[d] = true;
                }

                var price = transfer.Asset == QuoteAsset ? 1m :
                    history.GetPriceAt(transfer.Asset, transfer.TimeUtc) ?? DayPrice(transfer.Asset, d);
                var flow = transfer.Amount * price;

                if (transfer.Asset != QuoteAsset && transfer.Amount > 0)
                {
                    result.Spent[transfer.Asset] = result.Spent.GetValueOrDefault(transfer.Asset) + flow;
                    // It was in the account already: holding it costs no fee.
                    result.EntryFees.TryAdd(transfer.Asset, 0m);
                }

                var balance = balances.GetValueOrDefault(transfer.Asset) + transfer.Amount;
                balances[transfer.Asset] = balance;

                if (balance < 0)
                    result.IsInconsistent = true;

                result.PaidIn += flow;
                stretchValue = Math.Max(before + flow, 0m);

                var wasMeasured = measured;
                measured = stretchValue >= MinMeasuredValue;

                if (wasMeasured && !measured)
                    result.Stretches[d].Add((stretchStart, moment));
                else if (!wasMeasured && measured)
                    stretchStart = moment;

                if (!measured)
                    result.Whole[d] = false;
            }

            var end = Value(d, null, d);

            if (measured)
            {
                growth *= (double)(end / stretchValue);
                result.Counts[d] = true;
                result.Stretches[d].Add((stretchStart, new Moment(d, null)));
            }

            result.Values[d] = end;
            result.Growth[d] = growth;

            stretchValue = end;
            measured = end >= MinMeasuredValue;
            stretchStart = new Moment(d, null);

            if (!measured)
                result.Whole[d] = false;
        }

        return result;
    }

    /// <summary>
    /// Returns "true" if the given replayed balances are those of the account (zero balances do not matter).
    /// </summary>
    private static bool MatchesBalances(IReadOnlyDictionary<string, decimal> replayed,
        IReadOnlyDictionary<string, decimal> actual) =>
        replayed.Keys.Union(actual.Keys).All(x => replayed.GetValueOrDefault(x) == actual.GetValueOrDefault(x));

    /// <summary>
    /// Returns the factor the held portfolio (see <see cref="PerformanceCalculator"/>) grew by on each day,
    /// over the measured stretches of the day, or "null" if it can't be calculated.
    /// </summary>
    /// <param name="replay">The replayed account.</param>
    /// <param name="history">The prices.</param>
    /// <param name="start">The moment of the first transfer.</param>
    /// <param name="firstDay">The first day of the measurement.</param>
    /// <param name="dayCount">The number of days.</param>
    /// <param name="priceOn">Returns the price of a coin at the end of the day with the given index.</param>
    /// <param name="mix">The coins of the portfolio.</param>
    /// <param name="problem">Why the growth can't be calculated, or "null".</param>
    private static double[] GetHoldingGrowth(Replay replay, PriceHistory history, DateTime start,
        DateTime firstDay, int dayCount, Func<string, int, decimal?> priceOn,
        out IReadOnlyList<HoldingShare> mix, out string problem)
    {
        mix = [];
        problem = null;

        var spent = replay.Spent.Where(x => x.Value > 0).OrderByDescending(x => x.Value)
            .ThenBy(x => x.Key, StringComparer.Ordinal).ToArray();
        var total = spent.Sum(x => x.Value);

        if (total <= 0)
        {
            problem = "No coin has been bought yet.";
            return null;
        }

        mix = spent.Select(x => new HoldingShare(x.Key, (double)(x.Value / total))).ToArray();

        // The share of each coin after its fee, the price it is bought at
        // and the day it is bought at the end of (-1: at the start).
        var holdings = new (string Coin, decimal Share, decimal EntryPrice, int EntryDay)[spent.Length];

        for (var i = 0; i < spent.Length; i++)
        {
            var coin = spent[i].Key;
            var weight = spent[i].Value / total;
            var share = weight * (1 - replay.EntryFees.GetValueOrDefault(coin));

            // The coin is bought at the start if its price at that moment is known,
            // at the first closing price otherwise; until then its share waits in USDT.
            if (history.GetPriceAt(coin, start) is { } startPrice)
            {
                holdings[i] = (coin, share, startPrice, -1);
                continue;
            }

            if (history.GetFirstClose(coin, firstDay) is not { } first)
            {
                problem = $"The price history of {coin} is not available.";
                return null;
            }

            holdings[i] = (coin, share, first.Close, (first.Day - firstDay).Days);
        }

        // The value of the portfolio at a moment, per unit of value at the start; "null" if a price is missing.
        decimal? IndexAt(Moment moment)
        {
            if (moment.IsStart || moment.Day < 0)
                return 1m;

            var index = 0m;

            for (var i = 0; i < holdings.Length; i++)
            {
                var (coin, share, entryPrice, entryDay) = holdings[i];

                // A coin that is bought at the end of a day is still USDT during that day...
                if (moment.Day < entryDay || (moment.Day == entryDay && moment.Time != null))
                {
                    index += spent[i].Value / total;
                    continue;
                }

                // ... and is worth what was paid for it at the end of that day.
                if (moment.Day == entryDay)
                {
                    index += share;
                    continue;
                }

                var price = moment.Time != null ? history.GetPriceAt(coin, moment.Time.Value) : null;
                price ??= priceOn(coin, moment.Day);

                if (price == null)
                    return null;

                index += share * price.Value / entryPrice;
            }

            return index;
        }

        var result = new double[dayCount];

        for (var d = 0; d < dayCount; d++)
        {
            result[d] = 1.0;

            foreach (var (from, to) in replay.Stretches[d])
            {
                if (IndexAt(from) is not { } before || IndexAt(to) is not { } after)
                {
                    problem = "The price history of some of the coins is not available.";
                    return null;
                }

                // A portfolio that has lost everything has nothing left to change.
                if (before > 0)
                    result[d] *= (double)(after / before);
            }
        }

        return result;
    }

    /// <summary>
    /// Summarizes the given daily growth: the total return is the product of the factors of the days that count,
    /// the mean, the deviation and the Sharpe ratio are those of the returns of the days of the sample.
    /// </summary>
    /// <param name="growth">The factor the value grew by on each day (1.1 = +10 %).</param>
    /// <param name="counts">"True" for the days that take part in the total return.</param>
    /// <param name="sample">"True" for the days that take part in the daily figures.</param>
    public static PerformanceFigures Summarize(IReadOnlyList<double> growth, IReadOnlyList<bool> counts,
        IReadOnlyList<bool> sample)
    {
        var total = 1.0;

        for (var d = 0; d < growth.Count; d++)
            if (counts[d])
                total *= growth[d];

        var returns = Enumerable.Range(0, growth.Count).Where(x => sample[x]).Select(x => growth[x] - 1).ToArray();

        if (returns.Length == 0)
            return new PerformanceFigures(total - 1, null, null, null);

        var mean = returns.Average();

        if (returns.Length < 2)
            return new PerformanceFigures(total - 1, mean, null, null);

        var deviation = Math.Sqrt(returns.Sum(x => (x - mean) * (x - mean)) / (returns.Length - 1));
        double? sharpe = deviation > MinDeviation ? mean / deviation * Math.Sqrt(DaysPerYear) : null;

        return new PerformanceFigures(total - 1, mean, deviation, sharpe);
    }
}
