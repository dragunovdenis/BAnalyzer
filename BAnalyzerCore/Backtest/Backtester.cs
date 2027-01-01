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

using BAnalyzerCore.Bots;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.TradeSim;

namespace BAnalyzerCore.Backtest;

/// <summary>
/// Settings of a backtest.
/// </summary>
/// <param name="FeeRate">The fee charged on every purchase and sale (a fraction, 0.001 = 0.1 %).</param>
/// <param name="RegimeThreshold">How much the price has to change within a calendar month for the month
/// to count as a rising or a falling one (a fraction, 0.1 = 10 %).</param>
/// <param name="CheckShare">The share of the days at the end of the period that are set aside for checking
/// what was tuned on the days before them (a fraction; 0 = the period is not split).</param>
public sealed record BacktestOptions(double FeeRate = 0.001, double RegimeThreshold = 0.1, double CheckShare = 0)
{
    /// <summary>
    /// The largest share of the period that can be set aside for checking.
    /// </summary>
    public const double MaxCheckShare = 0.9;
}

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
/// What a bot made in a backtest.
/// </summary>
public sealed record BotResult
{
    /// <summary>
    /// Name of the bot.
    /// </summary>
    public string Name { get; init; }

    /// <summary>
    /// The rule of the bot in words.
    /// </summary>
    public string Rule { get; init; }

    /// <summary>
    /// Why the bot was not tested, or "null" if it was.
    /// </summary>
    public string Problem { get; init; }

    /// <summary>
    /// The figures over the whole period ("null" if the bot was not tested).
    /// </summary>
    public PerformanceFigures Total { get; init; }

    /// <summary>
    /// The figures over the tuning part of the period ("null" if the period is not split).
    /// </summary>
    public PerformanceFigures Tuning { get; init; }

    /// <summary>
    /// The figures over the check part of the period ("null" if the period is not split).
    /// </summary>
    public PerformanceFigures Check { get; init; }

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
    /// The number of purchases and sales of the tuning part of the period ("null" if the period is not
    /// split); the others are those of the check part. What a bot does at the close of the last candle of
    /// the tuning part belongs to the tuning part: it is decided by that part and traded at its last price.
    /// </summary>
    public int? TuningTrades { get; init; }

    /// <summary>
    /// The share of the time the money was in the coin (a fraction): the average, over the candles of the
    /// period, of the share of the slots that were in the coin.
    /// </summary>
    public double TimeInMarket { get; init; }

    /// <summary>
    /// The value of the account at the end of each day of <see cref="BacktestReport.Days"/>,
    /// per unit of value at the start.
    /// </summary>
    public IReadOnlyList<double> Equity { get; init; } = [];

    /// <summary>
    /// The number of candles at the beginning of the period after which the bot had to decide with
    /// less history than it asks for (see <see cref="IBotIndicator.WarmUp"/>); 0 if it had it all.
    /// </summary>
    public int MissingHistory { get; init; }

    /// <summary>
    /// "True" if the bot was tested.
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
    /// The first day of the check part of the period, or "null" if the period is not split.
    /// The days before it are the tuning part.
    /// </summary>
    public DateTime? CheckBegin { get; init; }

    /// <summary>
    /// The number of calendar months of each kind in the tested period.
    /// </summary>
    public IReadOnlyDictionary<MarketRegime, int> Months { get; init; } = new Dictionary<MarketRegime, int>();

    /// <summary>
    /// The results of the bots, in the order the bots were given in.
    /// </summary>
    public IReadOnlyList<BotResult> Bots { get; init; } = [];
}

/// <summary>
/// Replays a history of candles through trading bots (see <see cref="LadderSetup"/>).
/// </summary>
/// <remarks>
/// <para>
/// The money of a bot is split into as many slots as the bot has steps, and a step moves its whole slot
/// into the coin or back into USDT (<see cref="SlotAccount"/>). A bot decides after the close of each
/// candle, and the change is made at that closing price. So what is bought after a candle earns the
/// return of the next one, and a decision never uses a price that was not known when it was made. A bot
/// on the price itself has orders waiting at its levels instead, which were fixed before the candle began:
/// they are filled when the candle reaches them (<see cref="LadderBot"/>).
/// The fee is charged on what is received, as in the Trade Simulator. Nothing is traded at a candle
/// without trading (a gap in the history): the steps stay as they are. What is held at the end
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
/// by as much, and a flat one otherwise. Each bot gets figures for the months of each kind,
/// since a bot that keeps up with a rising market may do nothing for a falling one.
/// </para>
/// <para>
/// The period can be split into a tuning part and a check part (<see cref="BacktestOptions.CheckShare"/>):
/// the last days are set aside, and each bot gets its figures for the two parts. The bots run
/// through the whole period without interruption; only the figures are split. Parameters that were chosen
/// by the results of the first part have not seen the second one, which shows what they are worth.
/// </para>
/// </remarks>
public static class Backtester
{
    /// <summary>
    /// Number of seconds in a day.
    /// </summary>
    private const int SecondsInDay = 24 * 60 * 60;

    /// <summary>
    /// What the candles of a backtest have in common for all the bots.
    /// </summary>
    internal sealed class Timeline
    {
        /// <summary>
        /// The closing prices; a candle without trading repeats the price of the one before it.
        /// </summary>
        public double[] Closes;

        /// <summary>
        /// The opening prices; that of a candle without trading is its closing price.
        /// </summary>
        public double[] Opens;

        /// <summary>
        /// The lowest prices; that of a candle without trading is its closing price.
        /// </summary>
        public double[] Lows;

        /// <summary>
        /// The highest prices; that of a candle without trading is its closing price.
        /// </summary>
        public double[] Highs;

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

        /// <summary>
        /// Index of the first day of the check part; the number of days if the period is not split.
        /// </summary>
        public int CheckFrom;

        /// <summary>
        /// "True" if the period is split into a tuning part and a check part.
        /// </summary>
        public bool IsSplit => CheckFrom < Days.Length;
    }

    /// <summary>
    /// Replays the given candles through the given bots.
    /// </summary>
    /// <param name="candles">Consecutive closed candles of one size (a day at most), the oldest first;
    /// the gaps in trading are filled with invalid candles, the first candle is a valid one.</param>
    /// <param name="first">Index of the first candle of the tested period (1 or greater). The candles
    /// before it are the history the first decisions are made from.</param>
    /// <param name="bots">The bots.</param>
    /// <param name="options">The settings.</param>
    public static BacktestReport Run(IReadOnlyList<KLine> candles, int first,
        IReadOnlyList<LadderSetup> bots, BacktestOptions options)
    {
        ArgumentNullException.ThrowIfNull(candles);
        ArgumentNullException.ThrowIfNull(bots);
        var prepared = Prepare(candles, first, options);
        return prepared.Header with { Bots = bots.Select(prepared.Replay).ToArray() };
    }

    /// <summary>
    /// A backtest whose candles are made ready: any number of bots can be replayed on them, one after the
    /// other or at the same time, without that work being done again for each.
    /// </summary>
    internal sealed class Prepared
    {
        /// <summary>
        /// What the candles have in common for all the bots.
        /// </summary>
        private readonly Timeline _timeline;

        /// <summary>
        /// The fee charged on every purchase and sale.
        /// </summary>
        private readonly double _feeRate;

        /// <summary>
        /// The report of the backtest without its bots.
        /// </summary>
        public BacktestReport Header { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        internal Prepared(BacktestReport header, Timeline timeline, double feeRate) =>
            (Header, _timeline, _feeRate) = (header, timeline, feeRate);

        /// <summary>
        /// Replays the given bot and returns its result, as <see cref="Run"/> does for each of its bots.
        /// </summary>
        public BotResult Replay(LadderSetup setup) => Backtester.Replay(setup, Header.Begin, _timeline, _feeRate);
    }

    /// <summary>
    /// Makes the given candles ready for bots to be replayed on them (see <see cref="Run"/> for the
    /// parameters).
    /// </summary>
    internal static Prepared Prepare(IReadOnlyList<KLine> candles, int first, BacktestOptions options)
    {
        ArgumentNullException.ThrowIfNull(candles);
        ArgumentNullException.ThrowIfNull(options);

        if (!(options.FeeRate >= 0 && options.FeeRate < 1))
            throw new ArgumentOutOfRangeException(nameof(options), options.FeeRate, "The fee must be in [0, 1).");

        if (!(options.RegimeThreshold > 0 && options.RegimeThreshold < 1))
            throw new ArgumentOutOfRangeException(nameof(options), options.RegimeThreshold,
                "The threshold of the months must be in (0, 1).");

        if (!(options.CheckShare >= 0 && options.CheckShare <= BacktestOptions.MaxCheckShare))
            throw new ArgumentOutOfRangeException(nameof(options), options.CheckShare,
                "The share of the period that is set aside for checking must be in [0, 0.9].");

        if (first < 1 || first >= candles.Count)
            throw new ArgumentOutOfRangeException(nameof(first), first,
                "The tested period must have a candle, and a candle before it.");

        var timeline = CreateTimeline(candles, first, options.RegimeThreshold);
        timeline.CheckFrom = GetCheckFrom(timeline.Days.Length, options.CheckShare);
        var last = candles.Count - 1;

        return new Prepared(new BacktestReport
        {
            Begin = candles[first].OpenTime,
            End = candles[last].CloseTime,
            CandleCount = candles.Count - first,
            GapCount = Enumerable.Range(first, candles.Count - first).Count(x => !timeline.Tradable[x]),
            Days = timeline.Days,
            FullDays = timeline.IsFullDay.Count(x => x),
            CheckBegin = timeline.IsSplit ? timeline.Days[timeline.CheckFrom] : null,
            Months = timeline.Days
                .Select((x, i) => (Month: new DateTime(x.Year, x.Month, 1), Regime: timeline.RegimeOf[i]))
                .Distinct().GroupBy(x => x.Regime).ToDictionary(x => x.Key, x => x.Count()),
        }, timeline, options.FeeRate);
    }

    /// <summary>
    /// Returns the index of the first day of the check part of a period of the given number of days:
    /// the given share of the days, at least one and at most all but one, is set aside at the end.
    /// A period of a single day, or a share of zero, is not split (the number of days is returned).
    /// </summary>
    internal static int GetCheckFrom(int dayCount, double checkShare)
    {
        if (checkShare <= 0 || dayCount < 2)
            return dayCount;

        var checkDays = Math.Clamp((int)Math.Round(dayCount * checkShare), 1, dayCount - 1);
        return dayCount - checkDays;
    }

    /// <summary>
    /// Returns "true" if the given candle has a price a trade can be made at.
    /// </summary>
    private static bool IsTradable(KLine candle) =>
        candle != null && !candle.IsInvalid() && double.IsFinite(candle.ClosePrice) && candle.ClosePrice > 0;

    /// <summary>
    /// Prepares what the given candles have in common for all the bots.
    /// </summary>
    private static Timeline CreateTimeline(IReadOnlyList<KLine> candles, int first, double regimeThreshold)
    {
        if (!IsTradable(candles[0]))
            throw new ArgumentException("The first candle must be a valid one.", nameof(candles));

        var seconds = (candles[1].OpenTime - candles[0].OpenTime).TotalSeconds;

        if (seconds <= 0 || seconds > SecondsInDay || SecondsInDay % seconds != 0)
            throw new ArgumentException("The candles must be of a size that a day is a multiple of.", nameof(candles));

        var closes = new double[candles.Count];
        var opens = new double[candles.Count];
        var lows = new double[candles.Count];
        var highs = new double[candles.Count];
        var tradable = new bool[candles.Count];

        for (var i = 0; i < candles.Count; i++)
        {
            tradable[i] = IsTradable(candles[i]);
            closes[i] = tradable[i] ? candles[i].ClosePrice : closes[i - 1];
            (opens[i], lows[i], highs[i]) = tradable[i]
                ? (candles[i].OpenPrice, candles[i].LowPrice, candles[i].HighPrice)
                : (closes[i], closes[i], closes[i]);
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
            Opens = opens,
            Lows = lows,
            Highs = highs,
            Tradable = tradable,
            First = first,
            DayOf = dayOf,
            Days = days.ToArray(),
            IsFullDay = candlesInDay.Select(x => x == candlesPerDay).ToArray(),
            RegimeOf = regimeOf,
        };
    }

    /// <summary>
    /// Replays the given bot.
    /// </summary>
    /// <param name="setup">The bot.</param>
    /// <param name="begin">The open time of the first candle of the tested period.</param>
    /// <param name="timeline">The candles.</param>
    /// <param name="feeRate">The fee charged on every purchase and sale.</param>
    private static BotResult Replay(LadderSetup setup, DateTime begin, Timeline timeline, double feeRate)
    {
        ArgumentNullException.ThrowIfNull(setup);

        if (setup.AvailableFrom is { } availableFrom && begin < availableFrom)
            return new BotResult
            {
                Name = setup.Name,
                Rule = setup.Rule,
                Problem = FormattableString.Invariant(
                    $"It was fitted to the candles before {availableFrom:yyyy-MM-dd HH:mm} (UTC), ") +
                          "so it can only be tested from that moment on.",
            };

        var (closes, tradable, first) = (timeline.Closes, timeline.Tradable, timeline.First);
        var last = closes.Length - 1;
        var warmUp = Math.Max(0, setup.WarmUp);

        // The decisions that count are made after the candles from the one before the period to the last
        // but one. A bot that has not seen the candles it asks for by then was not tested:
        // it would be reported as one that made nothing.
        if (warmUp >= last)
            return new BotResult
            {
                Name = setup.Name,
                Rule = setup.Rule,
                Problem = FormattableString.Invariant(
                    $"It needs {warmUp:N0} candles before it can decide, and there are only {closes.Length:N0} ") +
                          "up to the end of the period. Test a longer period, or make the bot faster.",
            };

        // The indicator sees as many candles before the first decision as it asks for and no more. So what
        // the bot does within the period does not depend on how much history was loaded for the other bots.
        var start = Math.Max(0, first - 1 - warmUp);
        var values = setup.Indicator.Compute(start == 0
            ? closes
            : new ArraySegment<double>(closes, start, closes.Length - start));

        if (values == null || values.Length != closes.Length - start)
            throw new InvalidOperationException($"The indicator of \"{setup.Name}\" has no value for every candle.");

        var bot = new LadderBot(setup);
        var account = new SlotAccount(bot.StepCount, feeRate);
        var fills = new List<LadderFill>();
        var growth = new double[timeline.Days.Length];
        var equity = new double[timeline.Days.Length];
        var slotCandles = 0L;
        var valueAtDayStart = 1.0;

        void Trade()
        {
            foreach (var fill in fills)
                account.Apply(fill);

            fills.Clear();
        }

        // The first decision is made at the close of the candle before the period.
        if (tradable[first - 1])
        {
            bot.Start(values[first - 1 - start], closes[first - 1], fills);
            Trade();
        }

        // The number of trades made before the first candle of the check part.
        int? tuningTrades = null;

        for (var i = first; i <= last; i++)
        {
            if (tuningTrades == null && timeline.IsSplit && timeline.DayOf[i] >= timeline.CheckFrom)
                tuningTrades = account.TradeCount;

            slotCandles += account.SlotsInCoin;

            // Nothing is decided at a candle without trading. A position taken at the last close would earn
            // nothing, since there is no candle after it; an order that waits at a level is filled
            // within the last candle like within any other.
            if (tradable[i])
            {
                if (bot.IsStarted)
                {
                    if (i < last || setup.Indicator.TradesAtLevel)
                        bot.Step(values[i - start], timeline.Opens[i], timeline.Lows[i], timeline.Highs[i],
                            closes[i], fills);
                }
                else if (i < last)
                    bot.Start(values[i - start], closes[i], fills);

                Trade();
            }

            if (i == last || timeline.DayOf[i + 1] != timeline.DayOf[i])
            {
                var value = account.GetValue(closes[i]);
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

        // The figures of a part of the period: of the days from one index up to another.
        PerformanceFigures Part(int from, int to)
        {
            var within = Enumerable.Range(0, growth.Length).Select(x => x >= from && x < to).ToArray();
            return PerformanceCalculator.Summarize(growth, within,
                within.Select((x, i) => x && timeline.IsFullDay[i]).ToArray());
        }

        return new BotResult
        {
            Name = setup.Name,
            Rule = setup.Rule,
            Tuning = timeline.IsSplit ? Part(0, timeline.CheckFrom) : null,
            Check = timeline.IsSplit ? Part(timeline.CheckFrom, growth.Length) : null,
            Total = PerformanceCalculator.Summarize(growth, all, timeline.IsFullDay),
            Regimes = regimes,
            Trades = account.TradeCount,
            TuningTrades = timeline.IsSplit ? tuningTrades ?? account.TradeCount : null,
            TimeInMarket = (double)slotCandles / ((long)bot.StepCount * (last - first + 1)),
            Equity = equity,
            MissingHistory = Math.Max(0, warmUp + 1 - first),
        };
    }
}
