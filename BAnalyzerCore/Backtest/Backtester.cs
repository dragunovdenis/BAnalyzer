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

using BAnalyzerCore.DataStructures;
using BAnalyzerCore.TradeSim;

namespace BAnalyzerCore.Backtest;

/// <summary>
/// Settings of a backtest.
/// </summary>
/// <param name="FeeRate">The fee charged on every purchase and sale (a fraction, 0.001 = 0.1 %).</param>
/// <param name="RegimeThreshold">How much the price has to change within a calendar month for the month
/// to count as a rising or a falling one (a fraction, 0.1 = 10 %).</param>
public sealed record BacktestOptions(double FeeRate = 0.001, double RegimeThreshold = 0.1);

/// <summary>
/// The kind of a calendar month, by what the price did in it.
/// </summary>
public enum MarketRegime
{
    /// <summary>
    /// The price changed by less than the threshold.
    /// </summary>
    Flat = 0,

    /// <summary>
    /// The price rose by the threshold or more.
    /// </summary>
    Rising = 1,

    /// <summary>
    /// The price fell by the threshold or more.
    /// </summary>
    Falling = 2,
}

/// <summary>
/// What a strategy made in a backtest.
/// </summary>
public sealed record StrategyResult
{
    /// <summary>
    /// Name of the strategy.
    /// </summary>
    public string Name { get; init; }

    /// <summary>
    /// The rule of the strategy in words.
    /// </summary>
    public string Rule { get; init; }

    /// <summary>
    /// Why the strategy was not tested, or "null" if it was.
    /// </summary>
    public string Problem { get; init; }

    /// <summary>
    /// The figures over the whole period ("null" if the strategy was not tested).
    /// </summary>
    public PerformanceFigures Total { get; init; }

    /// <summary>
    /// The figures over the months of each kind; a kind without months is absent.
    /// </summary>
    public IReadOnlyDictionary<MarketRegime, PerformanceFigures> Regimes { get; init; } =
        new Dictionary<MarketRegime, PerformanceFigures>();

    /// <summary>
    /// The number of purchases and sales.
    /// </summary>
    public int Trades { get; init; }

    /// <summary>
    /// The share of the candles the coin was held during (a fraction).
    /// </summary>
    public double TimeInMarket { get; init; }

    /// <summary>
    /// The value of the account at the end of each day of <see cref="BacktestReport.Days"/>,
    /// per unit of value at the start.
    /// </summary>
    public IReadOnlyList<double> Equity { get; init; } = [];

    /// <summary>
    /// "True" if the strategy was tested.
    /// </summary>
    public bool IsAvailable => Problem == null;
}

/// <summary>
/// The outcome of a backtest.
/// </summary>
public sealed record BacktestReport
{
    /// <summary>
    /// The open time of the first candle of the tested period (UTC).
    /// </summary>
    public DateTime Begin { get; init; }

    /// <summary>
    /// The close time of the last candle of the tested period (UTC).
    /// </summary>
    public DateTime End { get; init; }

    /// <summary>
    /// The number of candles of the tested period.
    /// </summary>
    public int CandleCount { get; init; }

    /// <summary>
    /// The number of candles of the tested period without trading (gaps in the history).
    /// </summary>
    public int GapCount { get; init; }

    /// <summary>
    /// The days (UTC) of the tested period.
    /// </summary>
    public IReadOnlyList<DateTime> Days { get; init; } = [];

    /// <summary>
    /// The number of days the daily figures are calculated from: those the period covers completely.
    /// </summary>
    public int FullDays { get; init; }

    /// <summary>
    /// The number of calendar months of each kind in the tested period.
    /// </summary>
    public IReadOnlyDictionary<MarketRegime, int> Months { get; init; } = new Dictionary<MarketRegime, int>();

    /// <summary>
    /// The results of the strategies, in the order the strategies were given in.
    /// </summary>
    public IReadOnlyList<StrategyResult> Strategies { get; init; } = [];
}

/// <summary>
/// Replays a history of candles through trading strategies.
/// </summary>
/// <remarks>
/// <para>
/// A strategy decides after the close of each candle whether to hold the coin or USDT, and the change is
/// made at that closing price, with everything the account has. So the position taken after a candle earns
/// the return of the next one, and a decision never uses a price that was not known when it was made.
/// The fee is charged on what is received, as in the Trade Simulator. Nothing is traded at a candle
/// without trading (a gap in the history): the position stays as it is. What is held at the end
/// is valued at the last closing price, without a fee.
/// </para>
/// <para>
/// The figures are those of <see cref="PerformanceCalculator"/>: the returns of the days (UTC) are taken
/// from the value of the account at the end of each day, the mean, the deviation and the Sharpe ratio
/// from the days the tested period covers completely.
/// </para>
/// <para>
/// The calendar months of the period are sorted by what the price did in them: a month is a rising one
/// if the price rose by <see cref="BacktestOptions.RegimeThreshold"/> or more, a falling one if it fell
/// by as much, and a flat one otherwise. Each strategy gets figures for the months of each kind,
/// since a strategy that keeps up with a rising market may do nothing for a falling one.
/// </para>
/// </remarks>
public static class Backtester
{
    /// <summary>
    /// Number of seconds in a day.
    /// </summary>
    private const int SecondsInDay = 24 * 60 * 60;

    /// <summary>
    /// What the candles of a backtest have in common for all the strategies.
    /// </summary>
    private sealed class Timeline
    {
        /// <summary>
        /// The closing prices; a candle without trading repeats the price of the one before it.
        /// </summary>
        public double[] Closes;

        /// <summary>
        /// "True" for the candles with trading.
        /// </summary>
        public bool[] Tradable;

        /// <summary>
        /// Index of the first candle of the tested period.
        /// </summary>
        public int First;

        /// <summary>
        /// Index of the day (among <see cref="Days"/>) of each candle of the tested period; -1 before the period.
        /// </summary>
        public int[] DayOf;

        /// <summary>
        /// The days of the tested period.
        /// </summary>
        public DateTime[] Days;

        /// <summary>
        /// "True" for the days the tested period covers completely.
        /// </summary>
        public bool[] IsFullDay;

        /// <summary>
        /// The kind of the month each day belongs to.
        /// </summary>
        public MarketRegime[] RegimeOf;
    }

    /// <summary>
    /// Replays the given candles through the given strategies.
    /// </summary>
    /// <param name="candles">Consecutive closed candles of one size (a day at most), the oldest first;
    /// the gaps in trading are filled with invalid candles, the first candle is a valid one.</param>
    /// <param name="first">Index of the first candle of the tested period (1 or greater). The candles
    /// before it are the history the first decisions are made from.</param>
    /// <param name="strategies">The strategies.</param>
    /// <param name="options">The settings.</param>
    public static BacktestReport Run(IReadOnlyList<KLine> candles, int first,
        IReadOnlyList<IBacktestStrategy> strategies, BacktestOptions options)
    {
        ArgumentNullException.ThrowIfNull(candles);
        ArgumentNullException.ThrowIfNull(strategies);
        ArgumentNullException.ThrowIfNull(options);

        if (!(options.FeeRate >= 0 && options.FeeRate < 1))
            throw new ArgumentOutOfRangeException(nameof(options), options.FeeRate, "The fee must be in [0, 1).");

        if (!(options.RegimeThreshold > 0 && options.RegimeThreshold < 1))
            throw new ArgumentOutOfRangeException(nameof(options), options.RegimeThreshold,
                "The threshold of the months must be in (0, 1).");

        if (first < 1 || first >= candles.Count)
            throw new ArgumentOutOfRangeException(nameof(first), first,
                "The tested period must have a candle, and a candle before it.");

        var timeline = CreateTimeline(candles, first, options.RegimeThreshold);
        var last = candles.Count - 1;

        return new BacktestReport
        {
            Begin = candles[first].OpenTime,
            End = candles[last].CloseTime,
            CandleCount = candles.Count - first,
            GapCount = Enumerable.Range(first, candles.Count - first).Count(x => !timeline.Tradable[x]),
            Days = timeline.Days,
            FullDays = timeline.IsFullDay.Count(x => x),
            Months = timeline.Days
                .Select((x, i) => (Month: new DateTime(x.Year, x.Month, 1), Regime: timeline.RegimeOf[i]))
                .Distinct().GroupBy(x => x.Regime).ToDictionary(x => x.Key, x => x.Count()),
            Strategies = strategies.Select(x => Replay(x, candles[first].OpenTime, timeline, options.FeeRate))
                .ToArray(),
        };
    }

    /// <summary>
    /// Returns "true" if the given candle has a price a trade can be made at.
    /// </summary>
    private static bool IsTradable(KLine candle) =>
        candle != null && !candle.IsInvalid() && double.IsFinite(candle.ClosePrice) && candle.ClosePrice > 0;

    /// <summary>
    /// Prepares what the given candles have in common for all the strategies.
    /// </summary>
    private static Timeline CreateTimeline(IReadOnlyList<KLine> candles, int first, double regimeThreshold)
    {
        if (!IsTradable(candles[0]))
            throw new ArgumentException("The first candle must be a valid one.", nameof(candles));

        var seconds = (candles[1].OpenTime - candles[0].OpenTime).TotalSeconds;

        if (seconds <= 0 || seconds > SecondsInDay || SecondsInDay % seconds != 0)
            throw new ArgumentException("The candles must be of a size that a day is a multiple of.", nameof(candles));

        var closes = new double[candles.Count];
        var tradable = new bool[candles.Count];

        for (var i = 0; i < candles.Count; i++)
        {
            tradable[i] = IsTradable(candles[i]);
            closes[i] = tradable[i] ? candles[i].ClosePrice : closes[i - 1];
        }

        var dayOf = new int[candles.Count];
        Array.Fill(dayOf, -1);
        var days = new List<DateTime>();
        var candlesInDay = new List<int>();

        for (var i = first; i < candles.Count; i++)
        {
            var day = candles[i].OpenTime.Date;

            if (days.Count == 0 || days[^1] != day)
            {
                days.Add(day);
                candlesInDay.Add(0);
            }

            dayOf[i] = days.Count - 1;
            candlesInDay[^1]++;
        }

        // What the price did in each calendar month of the period, from the last close before the month.
        var regimeOf = new MarketRegime[days.Count];
        var monthBegin = first;

        for (var i = first; i <= candles.Count; i++)
        {
            var isMonthOver = i == candles.Count || candles[i].OpenTime.Month != candles[monthBegin].OpenTime.Month ||
                              candles[i].OpenTime.Year != candles[monthBegin].OpenTime.Year;

            if (!isMonthOver)
                continue;

            var change = closes[i - 1] / closes[monthBegin - 1] - 1;
            var regime = change >= regimeThreshold ? MarketRegime.Rising :
                change <= -regimeThreshold ? MarketRegime.Falling : MarketRegime.Flat;

            for (var d = dayOf[monthBegin]; d <= dayOf[i - 1]; d++)
                regimeOf[d] = regime;

            monthBegin = i;
        }

        var candlesPerDay = (int)(SecondsInDay / seconds);

        return new Timeline
        {
            Closes = closes,
            Tradable = tradable,
            First = first,
            DayOf = dayOf,
            Days = days.ToArray(),
            IsFullDay = candlesInDay.Select(x => x == candlesPerDay).ToArray(),
            RegimeOf = regimeOf,
        };
    }

    /// <summary>
    /// Replays the given strategy.
    /// </summary>
    /// <param name="strategy">The strategy.</param>
    /// <param name="begin">The open time of the first candle of the tested period.</param>
    /// <param name="timeline">The candles.</param>
    /// <param name="feeRate">The fee charged on every purchase and sale.</param>
    private static StrategyResult Replay(IBacktestStrategy strategy, DateTime begin, Timeline timeline, double feeRate)
    {
        ArgumentNullException.ThrowIfNull(strategy);

        if (strategy.AvailableFrom is { } availableFrom && begin < availableFrom)
            return new StrategyResult
            {
                Name = strategy.Name,
                Rule = strategy.Rule,
                Problem = FormattableString.Invariant(
                    $"It was fitted to the candles before {availableFrom:yyyy-MM-dd HH:mm} (UTC), ") +
                          "so it can only be tested from that moment on.",
            };

        var (closes, tradable, first) = (timeline.Closes, timeline.Tradable, timeline.First);
        var decisions = strategy.Decide(closes);

        if (decisions == null || decisions.Length != closes.Length)
            throw new InvalidOperationException($"The strategy \"{strategy.Name}\" has not decided for every candle.");

        var last = closes.Length - 1;
        var afterFee = 1 - feeRate;
        var growth = new double[timeline.Days.Length];
        var equity = new double[timeline.Days.Length];

        // The first position is taken at the close of the candle before the period.
        var holding = tradable[first - 1] && decisions[first - 1];
        var value = holding ? afterFee : 1.0;
        var trades = holding ? 1 : 0;
        var candlesHeld = 0;
        var valueAtDayStart = 1.0;

        for (var i = first; i <= last; i++)
        {
            if (holding)
            {
                value *= closes[i] / closes[i - 1];
                candlesHeld++;
            }

            // A position taken at the last close would earn nothing: there is no candle after it.
            if (i < last && tradable[i] && decisions[i] != holding)
            {
                holding = decisions[i];
                value *= afterFee;
                trades++;
            }

            if (i == last || timeline.DayOf[i + 1] != timeline.DayOf[i])
            {
                var day = timeline.DayOf[i];
                growth[day] = value / valueAtDayStart;
                equity[day] = value;
                valueAtDayStart = value;
            }
        }

        var all = Enumerable.Repeat(true, growth.Length).ToArray();
        var regimes = new Dictionary<MarketRegime, PerformanceFigures>();

        foreach (var regime in timeline.RegimeOf.Distinct())
        {
            var within = timeline.RegimeOf.Select(x => x == regime).ToArray();
            regimes[regime] = PerformanceCalculator.Summarize(growth, within,
                within.Select((x, i) => x && timeline.IsFullDay[i]).ToArray());
        }

        return new StrategyResult
        {
            Name = strategy.Name,
            Rule = strategy.Rule,
            Total = PerformanceCalculator.Summarize(growth, all, timeline.IsFullDay),
            Regimes = regimes,
            Trades = trades,
            TimeInMarket = (double)candlesHeld / (last - first + 1),
            Equity = equity,
        };
    }
}
