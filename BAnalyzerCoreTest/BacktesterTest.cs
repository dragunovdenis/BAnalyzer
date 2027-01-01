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

using BAnalyzerCore.Backtest;
using BAnalyzerCore.Bots;
using BAnalyzerCore.DataStructures;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="Backtester"/> and of the strategies it replays.
/// </summary>
[TestClass]
public class BacktesterTest
{
    /// <summary>
    /// Tolerance of the comparisons of the figures.
    /// </summary>
    private const double Precision = 1e-12;

    /// <summary>
    /// Number of seconds in a day.
    /// </summary>
    private const int Day = 86400;

    /// <summary>
    /// Number of seconds in an hour.
    /// </summary>
    private const int Hour = 3600;

    /// <summary>
    /// The open time of the first candle of the test histories.
    /// </summary>
    private static readonly DateTime Start = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// No fee, so that the returns are those of the prices.
    /// </summary>
    private static readonly BacktestOptions NoFee = new(FeeRate: 0);

    /// <summary>
    /// Replays the given candles through the bots that do what the given strategies decide.
    /// </summary>
    private static BacktestReport Run(IReadOnlyList<KLine> candles, int first,
        IReadOnlyList<IReferenceStrategy> strategies, BacktestOptions options) => Backtester.Run(candles, first,
        strategies?.Select(ReferenceStrategies.ToBot).ToArray(), options);

    /// <summary>
    /// A strategy that makes the given decisions.
    /// </summary>
    private sealed class ScriptedStrategy(params bool[] decisions) : IReferenceStrategy
    {
        public string Name => "Scripted";
        public string Rule => "Does what it is told.";
        public int WarmUp => 0;
        public DateTime? AvailableFrom { get; init; }
        // The decisions are those of the whole history; a backtest asks for the last candles of it.
        public bool[] Decide(IReadOnlyList<double> closes) =>
            decisions.Skip(decisions.Length - closes.Count).ToArray();
    }

    /// <summary>
    /// Returns consecutive candles of the given size that close at the given prices
    /// ("null" stands for a candle without trading).
    /// </summary>
    internal static List<KLine> Candles(DateTime start, int seconds, params double?[] closes)
    {
        var result = new List<KLine>();

        for (var i = 0; i < closes.Length; i++)
        {
            var open = start.AddSeconds((double)seconds * i);
            var close = open.AddSeconds(seconds).AddMilliseconds(-1);

            result.Add(closes[i] is { } price
                ? new KLine
                {
                    OpenTime = open, CloseTime = close, OpenPrice = price, HighPrice = price, LowPrice = price,
                    ClosePrice = price, Volume = 1, QuoteVolume = price, TradeCount = 1,
                }
                : KLine.Invalid(open, close));
        }

        return result;
    }

    /// <summary>
    /// Returns a random walk of closing prices.
    /// </summary>
    private static double[] RandomCloses(int count, int seed = 7)
    {
        var random = new Random(seed);
        var result = new double[count];
        var price = 100.0;

        for (var i = 0; i < count; i++)
            result[i] = price *= Math.Exp(0.05 * (random.NextDouble() - 0.5));

        return result;
    }

    [TestMethod]
    public void BuyAndHoldEarnsWhatThePriceDoes()
    {
        var candles = Candles(Start, Day, 100, 110, 121, 108.9);

        var report = Run(candles, 1, [new BuyAndHoldStrategy()], NoFee);

        report.Begin.Should().Be(Start.AddDays(1));
        report.End.Should().Be(candles[^1].CloseTime);
        report.CandleCount.Should().Be(3);
        report.GapCount.Should().Be(0);
        report.Days.Should().Equal(Start.AddDays(1), Start.AddDays(2), Start.AddDays(3));
        report.FullDays.Should().Be(3);

        var result = report.Bots.Should().ContainSingle().Subject;
        result.Name.Should().Be("Buy and hold");
        result.IsAvailable.Should().BeTrue();
        result.Trades.Should().Be(1);
        result.TimeInMarket.Should().Be(1);
        result.Equity.Should().HaveCount(3);
        result.Equity[2].Should().BeApproximately(1.089, Precision);
        result.Total.TotalReturn.Should().BeApproximately(0.089, Precision);
        // The days bring +10 %, +10 % and -10 %.
        result.Total.MeanDailyReturn.Should().BeApproximately(0.1 / 3, Precision);
        result.Total.DailyDeviation.Should().BeApproximately(Math.Sqrt(0.04 / 3), Precision);
        result.Total.SharpeRatio.Should().BeApproximately(Math.Sqrt(365.0 / 12), 1e-9);
    }

    [TestMethod]
    public void PositionTakenAfterACandleEarnsTheReturnOfTheNextOne()
    {
        var candles = Candles(Start, Day, 100, 110, 121, 108.9, 130);
        // In for the second candle, out for the third, in for the fourth and the fifth.
        var strategy = new ScriptedStrategy(true, false, true, true, false);

        var result = Run(candles, 1, [strategy], NoFee).Bots[0];

        result.Equity.Select(x => Math.Round(x, 12)).Should().Equal(
            1.1, 1.1, Math.Round(1.1 * 0.9, 12), Math.Round(1.1 * 0.9 * 130 / 108.9, 12));
        result.TimeInMarket.Should().Be(0.75);
        // The decision after the last candle is not carried out: nothing follows it.
        result.Trades.Should().Be(3);
    }

    [TestMethod]
    public void FeeIsChargedOnEveryPurchaseAndSaleButNotOnTheFinalValue()
    {
        var candles = Candles(Start, Day, 100, 110, 121, 108.9);
        var options = new BacktestOptions(FeeRate: 0.01);

        IReferenceStrategy[] strategies =
        [
            new BuyAndHoldStrategy(), new ScriptedStrategy(true, false, true, true),
            new ScriptedStrategy(new bool[4]),
        ];

        var report = Run(candles, 1, strategies, options);

        report.Bots[0].Total.TotalReturn.Should().BeApproximately(0.99 * 1.089 - 1, Precision);
        report.Bots[0].Equity[0].Should().BeApproximately(0.99 * 1.1, Precision);
        report.Bots[1].Total.TotalReturn.Should()
            .BeApproximately(0.99 * 1.1 * 0.99 * 0.99 * 0.9 - 1, Precision);
        report.Bots[1].Trades.Should().Be(3);
        report.Bots[2].Total.TotalReturn.Should().Be(0);
        report.Bots[2].Trades.Should().Be(0);
        report.Bots[2].TimeInMarket.Should().Be(0);
    }

    [TestMethod]
    public void NothingIsTradedAtACandleWithoutTrading()
    {
        var candles = Candles(Start, Day, 100, null, 120, 132, null, 132);
        // The strategy wants out during the first gap and in during the second one.
        var leaving = new ScriptedStrategy(true, false, true, true, true, true);
        var entering = new ScriptedStrategy(false, false, false, false, true, false);

        var report = Run(candles, 1, [leaving, entering], NoFee);

        report.GapCount.Should().Be(2);
        report.Bots[0].Total.TotalReturn.Should().BeApproximately(0.32, Precision);
        report.Bots[0].Trades.Should().Be(1);
        report.Bots[1].Total.TotalReturn.Should().Be(0);
        report.Bots[1].Trades.Should().Be(0);
    }

    [TestMethod]
    public void StrategyIsNotTestedOnThePeriodItWasFittedTo()
    {
        var candles = Candles(Start, Day, 100, 110, 121);
        var tooEarly = new ScriptedStrategy(true, true, true) { AvailableFrom = Start.AddDays(1).AddHours(1) };
        var inTime = new ScriptedStrategy(true, true, true) { AvailableFrom = Start.AddDays(1) };

        var report = Run(candles, 1, [tooEarly, inTime], NoFee);

        report.Bots[0].IsAvailable.Should().BeFalse();
        report.Bots[0].Problem.Should().Contain("fitted").And.Contain("2026-03-02 01:00");
        report.Bots[0].Total.Should().BeNull();
        report.Bots[0].Equity.Should().BeEmpty();
        report.Bots[1].IsAvailable.Should().BeTrue();
        report.Bots[1].Total.TotalReturn.Should().BeApproximately(0.21, Precision);
    }

    [TestMethod]
    public void DailyFiguresAreTakenFromTheDaysThePeriodCoversCompletely()
    {
        // 48 hourly candles: the period starts at noon of the first day and ends at noon of the third.
        var closes = Enumerable.Range(0, 49).Select(x => (double?)(100 + x)).ToArray();
        var candles = Candles(Start.AddHours(11), Hour, closes);

        var report = Run(candles, 1, [new BuyAndHoldStrategy()], NoFee);

        report.Days.Should().Equal(Start, Start.AddDays(1), Start.AddDays(2));
        report.FullDays.Should().Be(1);

        var figures = report.Bots[0].Total;
        figures.TotalReturn.Should().BeApproximately(0.48, Precision);
        // The only full day runs from the close of 23:00 (112) to the close of 23:00 of the next day (136).
        figures.MeanDailyReturn.Should().BeApproximately(136.0 / 112 - 1, Precision);
        figures.DailyDeviation.Should().BeNull();

        // The figures of the months are taken from the full days as well.
        var month = report.Bots[0].Regimes.Should().ContainSingle().Subject;
        month.Key.Should().Be(MarketRegime.Rising);
        month.Value.TotalReturn.Should().BeApproximately(0.48, Precision);
        month.Value.MeanDailyReturn.Should().BeApproximately(136.0 / 112 - 1, Precision);
        month.Value.DailyDeviation.Should().BeNull();
        report.Bots[0].Equity.Select(x => Math.Round(x, 12)).Should().Equal(1.12, 1.36, 1.48);
    }

    [TestMethod]
    public void MonthsAreSortedByWhatThePriceDidInThem()
    {
        // March rises by 20 %, April falls by 15 %, May gains 3 %; the candle before March closes at 100.
        var closes = new List<double?> { 100 };
        closes.AddRange(Enumerable.Range(1, 31).Select(x => (double?)(100 + 20.0 * x / 31)));
        closes.AddRange(Enumerable.Range(1, 30).Select(x => (double?)(120 - 18.0 * x / 30)));
        closes.AddRange(Enumerable.Range(1, 31).Select(x => (double?)(102 + 3.06 * x / 31)));
        var candles = Candles(Start.AddDays(-1), Day, closes.ToArray());

        var report = Run(candles, 1, [new BuyAndHoldStrategy(), new ScriptedStrategy(new bool[93])], NoFee);

        report.Months.Should().BeEquivalentTo(new Dictionary<MarketRegime, int>
        {
            [MarketRegime.Rising] = 1, [MarketRegime.Falling] = 1, [MarketRegime.Flat] = 1,
        });

        var hold = report.Bots[0];
        hold.Regimes[MarketRegime.Rising].TotalReturn.Should().BeApproximately(0.2, Precision);
        hold.Regimes[MarketRegime.Falling].TotalReturn.Should().BeApproximately(-0.15, Precision);
        hold.Regimes[MarketRegime.Flat].TotalReturn.Should().BeApproximately(0.03, Precision);
        hold.Regimes[MarketRegime.Rising].MeanDailyReturn.Should().BeGreaterThan(0);
        hold.Regimes[MarketRegime.Falling].MeanDailyReturn.Should().BeLessThan(0);
        hold.Total.TotalReturn.Should().BeApproximately(1.2 * 0.85 * 1.03 - 1, Precision);

        var cash = report.Bots[1];
        cash.Regimes.Values.Should().OnlyContain(x => x.TotalReturn == 0);
    }

    [TestMethod]
    public void MonthIsJudgedFromTheLastCloseBeforeIt()
    {
        // The whole rise of March happens on its first day.
        var closes = new double?[] { 100 }.Concat(Enumerable.Repeat((double?)112, 31)).ToArray();
        var candles = Candles(Start.AddDays(-1), Day, closes);

        var report = Run(candles, 1, [new BuyAndHoldStrategy()], NoFee);

        report.Months.Should().BeEquivalentTo(new Dictionary<MarketRegime, int> { [MarketRegime.Rising] = 1 });
        report.Bots[0].Regimes[MarketRegime.Rising].TotalReturn.Should().BeApproximately(0.12, Precision);
    }

    [TestMethod]
    public void PartOfAMonthAtTheEdgeOfThePeriodCountsWithItsOwnDays()
    {
        // Hourly candles: the last two days of March are quiet, the first candle of April jumps by 15 %
        // and the period ends in the evening of the first of April.
        var closes = new double?[] { 100 }.Concat(Enumerable.Repeat((double?)100, 48))
            .Concat(Enumerable.Repeat((double?)115, 20)).ToArray();
        var candles = Candles(new DateTime(2026, 3, 29, 23, 0, 0, DateTimeKind.Utc), Hour, closes);

        var report = Run(candles, 1, [new BuyAndHoldStrategy()], NoFee);

        report.Days.Should().HaveCount(3);
        report.FullDays.Should().Be(2);
        report.Months.Should().BeEquivalentTo(new Dictionary<MarketRegime, int>
        {
            [MarketRegime.Flat] = 1, [MarketRegime.Rising] = 1,
        });

        var regimes = report.Bots[0].Regimes;
        regimes[MarketRegime.Flat].TotalReturn.Should().Be(0);
        regimes[MarketRegime.Flat].MeanDailyReturn.Should().Be(0);
        regimes[MarketRegime.Rising].TotalReturn.Should().BeApproximately(0.15, Precision);
        // The first of April is not covered completely, so it has no daily figures.
        regimes[MarketRegime.Rising].MeanDailyReturn.Should().BeNull();
    }

    [TestMethod]
    public void GapRightBeforeThePeriodDelaysTheFirstPurchase()
    {
        var candles = Candles(Start, Day, 100, null, 110, 121);

        var result = Run(candles, 2, [new BuyAndHoldStrategy()], NoFee).Bots[0];

        // Nothing can be bought at the candle without trading, so the first candle of the period is missed.
        result.Total.TotalReturn.Should().BeApproximately(0.1, Precision);
        result.Trades.Should().Be(1);
        result.TimeInMarket.Should().Be(0.5);
    }

    [TestMethod]
    public void LastDaysOfThePeriodCanBeSetAsideForChecking()
    {
        // Ten days: +10 % a day for six days, then -10 % a day for four.
        var closes = new double?[] { 100 }
            .Concat(Enumerable.Range(1, 6).Select(x => (double?)(100 * Math.Pow(1.1, x))))
            .Concat(Enumerable.Range(1, 4).Select(x => (double?)(100 * Math.Pow(1.1, 6) * Math.Pow(0.9, x)))).ToArray();
        var candles = Candles(Start, Day, closes);
        IReferenceStrategy[] strategies = [new BuyAndHoldStrategy()];

        var split = Run(candles, 1, strategies, new BacktestOptions(FeeRate: 0, CheckShare: 0.4));
        var whole = Run(candles, 1, strategies, NoFee);

        split.CheckBegin.Should().Be(Start.AddDays(7));
        whole.CheckBegin.Should().BeNull();
        whole.Bots[0].Tuning.Should().BeNull();
        whole.Bots[0].Check.Should().BeNull();

        var result = split.Bots[0];
        result.Total.Should().Be(whole.Bots[0].Total);
        result.Tuning.TotalReturn.Should().BeApproximately(Math.Pow(1.1, 6) - 1, Precision);
        result.Tuning.MeanDailyReturn.Should().BeApproximately(0.1, Precision);
        result.Tuning.DailyDeviation.Should().BeApproximately(0, 1e-9);
        result.Check.TotalReturn.Should().BeApproximately(Math.Pow(0.9, 4) - 1, Precision);
        result.Check.MeanDailyReturn.Should().BeApproximately(-0.1, Precision);
    }

    [TestMethod]
    public void TradesOfTheTuningPartAreCountedApart()
    {
        // Arrange: a candle of history and ten days, of which the last four are set aside. The bot buys after
        // the candles 0 and 4, sells after the candles 2 and 6 (the last one of the tuning part), and buys
        // again after the candle 7, the first one of the check part, to sell after the candle 8.
        var candles = Candles(Start, Day, Enumerable.Range(0, 11).Select(x => (double?)(100 + x)).ToArray());
        IReferenceStrategy[] strategies =
        [
            new ScriptedStrategy(true, true, false, false, true, true, false, true, false, false, false),
            new BuyAndHoldStrategy(),
        ];

        // Act
        var split = Run(candles, 1, strategies, new BacktestOptions(FeeRate: 0, CheckShare: 0.4));
        var whole = Run(candles, 1, strategies, NoFee);

        // Assert: what is traded at the last close of the tuning part belongs to it, what is traded at the
        // first close of the check part does not.
        split.CheckBegin.Should().Be(Start.AddDays(7));
        split.Bots[0].Trades.Should().Be(6);
        split.Bots[0].TuningTrades.Should().Be(4);
        split.Bots[1].Trades.Should().Be(1);
        split.Bots[1].TuningTrades.Should().Be(1);
        whole.Bots[0].Trades.Should().Be(6);
        whole.Bots[0].TuningTrades.Should().BeNull();
    }

    [TestMethod]
    public void TradesOfAGridWithinTheCandlesOfTheTuningPartBelongToIt()
    {
        // Arrange: a grid trades within a candle, at its levels. A day of history and ten days of hourly
        // candles, the last three of which are set aside.
        var closes = RandomCloses(24 + 10 * 24, 3).Select(x => (double?)x).ToArray();
        var candles = Candles(Start, Hour, closes);
        using var context = new BotContext("Binance", "BTCUSDT", new TimeGranularity("1h", Hour), null);
        var definition = BotCatalog.Find("grid").CreateDefinition();
        using var bot = BotCatalog.Find(definition).Prepare(definition, context);
        var tuningEnd = 24 + 7 * 24;

        // Act: the whole period, and the tuning part alone.
        var split = Backtester.Run(candles, 24, [bot.CreateSetup(candles, null)],
            new BacktestOptions(FeeRate: 0, CheckShare: 0.3)).Bots[0];
        var tuning = Backtester.Run(candles.Take(tuningEnd).ToList(), 24,
            [bot.CreateSetup(candles.Take(tuningEnd).ToList(), null)], NoFee).Bots[0];

        // Assert: the trades of the tuning part are those the bot makes if the history ends with that part.
        split.TuningTrades.Should().Be(tuning.Trades).And.BeGreaterThan(4);
        split.Trades.Should().BeGreaterThan(tuning.Trades + 4, "the grid goes on trading in the check part");
    }

    [TestMethod]
    public void DailyFiguresOfThePartsAreThoseOfTheirFullDays()
    {
        // A day of history, four full days and half a day; the last two days are set aside.
        var closes = RandomCloses(24 + 4 * 24 + 12);
        var candles = Candles(Start, Hour, closes.Select(x => (double?)x).ToArray());

        var report = Run(candles, 24, [new BuyAndHoldStrategy()],
            new BacktestOptions(FeeRate: 0, CheckShare: 0.4));

        report.Days.Should().HaveCount(5);
        report.FullDays.Should().Be(4);
        report.CheckBegin.Should().Be(Start.AddDays(4));

        // The check part is a full day and half a day: its return is that of both,
        // its daily figures are those of the full day alone.
        var check = report.Bots[0].Check;
        check.TotalReturn.Should().BeApproximately(closes[131] / closes[95] - 1, Precision);
        check.MeanDailyReturn.Should().BeApproximately(closes[119] / closes[95] - 1, Precision);

        var tuning = report.Bots[0].Tuning;
        tuning.TotalReturn.Should().BeApproximately(closes[95] / closes[23] - 1, Precision);
        tuning.MeanDailyReturn.Should().BeApproximately(
            (closes[47] / closes[23] + closes[71] / closes[47] + closes[95] / closes[71]) / 3 - 1, Precision);
    }

    [TestMethod]
    public void StrategySeesNoMoreHistoryThanItAsksFor()
    {
        // What the Bollinger strategy holds depends on what happened before, so it would matter how much
        // history there is before the period, if the strategy were shown all of it.
        var differing = 0;

        for (var seed = 1; seed <= 12; seed++)
        {
            var closes = RandomCloses(2600, seed);
            var candles = Candles(Start, Hour, closes.Select(x => (double?)x).ToArray());
            IReferenceStrategy[] strategies =
                [new BollingerStrategy(), new MacdStrategy(), new MovingAverageStrategy()];

            var longHistory = Run(candles, 1500, strategies, new BacktestOptions());
            var shortHistory = Run(candles.Skip(1500 - 200).ToList(), 200, strategies,
                new BacktestOptions());

            for (var i = 0; i < strategies.Length; i++)
            {
                shortHistory.Bots[i].Total.Should().Be(longHistory.Bots[i].Total, strategies[i].Name);
                shortHistory.Bots[i].Trades.Should().Be(longHistory.Bots[i].Trades);
                longHistory.Bots[i].MissingHistory.Should().Be(0);
            }

            // The strategy is given the candles from the one its warm-up begins with.
            var bollinger = new BollingerStrategy();
            var shown = bollinger.Decide(closes.Skip(1500 - 1 - bollinger.WarmUp).ToArray()).Skip(bollinger.WarmUp);
            var whole = bollinger.Decide(closes).Skip(1499);
            var expected = 1.0;
            var held = shown.ToArray();

            for (var i = 1500; i < closes.Length; i++)
                if (held[i - 1500])
                    expected *= closes[i] / closes[i - 1];

            if (!whole.SequenceEqual(held))
                differing++;

            var trades = held.Take(held.Length - 1).Zip(held.Skip(1).Take(held.Length - 2))
                .Count(x => x.First != x.Second) + (held[0] ? 1 : 0);
            longHistory.Bots[0].Trades.Should().Be(trades);
            Run(candles, 1500, strategies, NoFee).Bots[0].Total.TotalReturn
                .Should().BeApproximately(expected - 1, 1e-9);
        }

        // The test would say nothing if the whole history gave the same decisions anyway.
        differing.Should().BeGreaterThan(0);
    }

    [TestMethod]
    public void StrategyWithoutEnoughHistoryIsMarkedOrNotTested()
    {
        var closes = RandomCloses(200);
        var candles = Candles(Start, Hour, closes.Select(x => (double?)x).ToArray());
        IReferenceStrategy[] strategies =
        [
            new BuyAndHoldStrategy(), new MovingAverageStrategy(20), new MovingAverageStrategy(50),
            new MovingAverageStrategy(198), new MovingAverageStrategy(199), new CrossoverStrategy(20, 1000),
        ];

        var report = Run(candles, 30, strategies, NoFee);

        report.Bots.Select(x => x.IsAvailable).Should().Equal(true, true, true, true, false, false);
        // 29 candles before the candle of the first decision: enough for 20, 21 short of 50.
        report.Bots.Take(4).Select(x => x.MissingHistory).Should().Equal(0, 0, 21, 169);
        report.Bots[4].Problem.Should().Contain("199 candles").And.Contain("only 200");
        report.Bots[5].Problem.Should().Contain("1,000 candles");
        report.Bots[5].Total.Should().BeNull();

        // What can still be tested decides on all there is.
        var decisions = new MovingAverageStrategy(50).Decide(closes);
        var expected = 1.0;

        for (var i = 30; i < closes.Length; i++)
            if (decisions[i - 1])
                expected *= closes[i] / closes[i - 1];

        report.Bots[2].Total.TotalReturn.Should().BeApproximately(expected - 1, Precision);
    }

    [TestMethod]
    public void CheckPartIsAtLeastOneDayAndLeavesAtLeastOneForTuning()
    {
        Backtester.GetCheckFrom(10, 0).Should().Be(10);
        Backtester.GetCheckFrom(10, 0.3).Should().Be(7);
        Backtester.GetCheckFrom(10, 0.25).Should().Be(8);
        // The share is rounded to whole days, not cut off.
        Backtester.GetCheckFrom(10, 0.29).Should().Be(7);
        Backtester.GetCheckFrom(10, 0.34).Should().Be(7);
        Backtester.GetCheckFrom(10, 0.36).Should().Be(6);
        Backtester.GetCheckFrom(10, 0.01).Should().Be(9);
        Backtester.GetCheckFrom(10, 0.9).Should().Be(1);
        Backtester.GetCheckFrom(2, 0.9).Should().Be(1);
        Backtester.GetCheckFrom(2, 0.01).Should().Be(1);
        // A single day can't be split.
        Backtester.GetCheckFrom(1, 0.5).Should().Be(1);
        Backtester.GetCheckFrom(0, 0.5).Should().Be(0);

        var candles = Candles(Start, Day, 100, 110);
        var report = Run(candles, 1, [new BuyAndHoldStrategy()], new BacktestOptions(0, 0.1, 0.5));
        report.CheckBegin.Should().BeNull();
        report.Bots[0].Tuning.Should().BeNull();
    }

    [TestMethod]
    public void KindOfMonthThatDoesNotOccurHasNoFigures()
    {
        var candles = Candles(Start, Day, 100, 101, 102, 103);

        var report = Run(candles, 1, [new BuyAndHoldStrategy()], new BacktestOptions(0, 0.5));

        report.Months.Should().BeEquivalentTo(new Dictionary<MarketRegime, int> { [MarketRegime.Flat] = 1 });
        report.Bots[0].Regimes.Keys.Should().Equal(MarketRegime.Flat);
    }

    [TestMethod]
    public void InvalidArgumentsAreRefused()
    {
        var candles = Candles(Start, Day, 100, 110, 121);
        IReferenceStrategy[] strategies = [new BuyAndHoldStrategy()];

        var actions = new Action[]
        {
            () => Run(candles, 0, strategies, NoFee),
            () => Run(candles, 3, strategies, NoFee),
            () => Run(Candles(Start, Day, null, 110, 121), 1, strategies, NoFee),
            () => Run(Candles(Start, 7 * Day, 100, 110, 121), 1, strategies, NoFee),
            () => Run(Candles(Start, 7 * Hour, 100, 110, 121), 1, strategies, NoFee),
            () => Run(candles, 1, strategies, new BacktestOptions(FeeRate: 1)),
            () => Run(candles, 1, strategies, new BacktestOptions(FeeRate: -0.1)),
            () => Run(candles, 1, strategies, new BacktestOptions(RegimeThreshold: 0)),
            () => Run(candles, 1, strategies, new BacktestOptions(CheckShare: 0.91)),
            () => Run(candles, 1, strategies, new BacktestOptions(CheckShare: -0.01)),
            () => Run(candles, 1, strategies, new BacktestOptions(CheckShare: double.NaN)),
            () => Run(candles, 1, [new ScriptedStrategy(true)], NoFee),
            () => Run(null, 1, strategies, NoFee),
        };

        foreach (var action in actions)
            action.Should().Throw<Exception>();
    }

    [TestMethod]
    public void StandardStrategiesAreTheConventionalOnes()
    {
        var strategies = ReferenceStrategies.CreateStandard();

        strategies.Select(x => x.Name).Should().Equal("Buy and hold", "SMA(20)", "SMA(20/50) crossover",
            "MACD(12,26,9)", "Bollinger(20,2)");
        strategies.Select(x => x.WarmUp).Should().Equal(0, 20, 50, 175, 19);
        strategies.Should().OnlyContain(x => x.AvailableFrom == null && !string.IsNullOrEmpty(x.Rule));
    }

    [TestMethod]
    public void DecisionsDoNotDependOnTheCandlesThatFollow()
    {
        var closes = RandomCloses(300);

        foreach (var strategy in ReferenceStrategies.CreateStandard())
        {
            var decisions = strategy.Decide(closes);
            decisions.Should().HaveCount(closes.Length);

            foreach (var length in new[] { 1, 19, 20, 21, 34, 35, 50, 51, 137, 299 })
                strategy.Decide(closes.Take(length).ToArray()).Should().Equal(decisions.Take(length),
                    $"{strategy.Name} must decide from the past only");
        }
    }

    [TestMethod]
    public void NoStrategyHoldsTheCoinBeforeItsIndicatorExists()
    {
        var closes = RandomCloses(300);
        // The number of candles each indicator needs for its first value.
        var needed = new[] { 20, 50, 34, 20 };
        var strategies = ReferenceStrategies.CreateStandard().Skip(1).ToArray();

        for (var i = 0; i < strategies.Length; i++)
        {
            var decisions = strategies[i].Decide(closes);

            decisions.Take(needed[i] - 1).Should().OnlyContain(x => !x, strategies[i].Name);
            decisions.Should().Contain(true, strategies[i].Name);
        }
    }

    [TestMethod]
    public void DecisionsWithinThePeriodDoNotDependOnWhereTheHistoryStarts()
    {
        var closes = RandomCloses(2000, seed: 11);

        foreach (var strategy in ReferenceStrategies.CreateStandard().Where(x => x is not BollingerStrategy))
        {
            var decisions = strategy.Decide(closes);

            // The same candles with no more history than the strategy asks for.
            foreach (var first in new[] { 300, 777, 1500 })
            {
                var begin = first - 1 - strategy.WarmUp;
                var shorter = strategy.Decide(closes.Skip(begin).ToArray());

                shorter.Skip(first - 1 - begin).Should().Equal(decisions.Skip(first - 1), strategy.Name);
            }
        }
    }

    [TestMethod]
    public void MovingAverageHoldsWhileThePriceIsAboveIt()
    {
        var decisions = new MovingAverageStrategy(3).Decide([1, 2, 3, 4, 3, 1]);

        decisions.Should().Equal(false, false, true, true, false, false);
    }

    [TestMethod]
    public void CrossoverHoldsWhileTheShortAverageIsAboveTheLongOne()
    {
        var decisions = new CrossoverStrategy(2, 3).Decide([1, 2, 3, 4, 3, 1, 1]);

        decisions.Should().Equal(false, false, true, true, true, false, false);
    }

    [TestMethod]
    public void MacdHoldsWhileTheLineIsAboveItsSignal()
    {
        var closes = RandomCloses(200, seed: 3);
        var macd = BAnalyzerCore.TechnicalAnalysis.TechnicalIndicators.Macd(closes);

        var decisions = new MacdStrategy().Decide(closes);

        decisions.Should().Equal(closes.Select((_, i) => macd.Line[i] > macd.Signal[i]));
        decisions.Should().Contain(true).And.Contain(false);
    }

    [TestMethod]
    public void BollingerBuysBelowTheLowerBandAndSellsAboveTheUpperOne()
    {
        var decisions = new BollingerStrategy(3, 1).Decide([10, 10, 10, 7, 7, 10, 13, 13]);

        decisions.Should().Equal(false, false, false, true, true, false, false, false);
    }

    [TestMethod]
    public void ProbabilityStrategyHoldsAboveTheThreshold()
    {
        var strategy = new ProbabilityStrategy("RNN", [0.6, 0.5, double.NaN, 0.51], 0.5, Start);

        strategy.Decide([1, 2, 3, 4]).Should().Equal(true, false, false, true);
        strategy.AvailableFrom.Should().Be(Start);
        strategy.Name.Should().Be("RNN");
        strategy.Rule.Should().Contain("0.5");

        // The probabilities are those of a whole history; the strategy decides for the last candles of it.
        strategy.Decide([2, 3, 4]).Should().Equal(false, false, true);
        strategy.Decide([4]).Should().Equal(true);
        strategy.HasPrediction(0).Should().BeTrue();
        strategy.HasPrediction(2).Should().BeFalse();
        strategy.HasPrediction(4).Should().BeFalse();

        var wrongLength = () => strategy.Decide([1, 2, 3, 4, 5]);
        wrongLength.Should().Throw<ArgumentException>();
        var wrongThreshold = () => new ProbabilityStrategy("RNN", [0.6], 1, null);
        wrongThreshold.Should().Throw<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void InvalidParametersOfStrategiesAreRefused()
    {
        var actions = new Action[]
        {
            () => _ = new MovingAverageStrategy(0),
            () => _ = new CrossoverStrategy(5, 5),
            () => _ = new CrossoverStrategy(0, 5),
            () => _ = new MacdStrategy(26, 12),
            () => _ = new MacdStrategy(12, 26, 0),
            () => _ = new BollingerStrategy(0),
            () => _ = new BollingerStrategy(20, 0),
        };

        foreach (var action in actions)
            action.Should().Throw<ArgumentOutOfRangeException>();
    }
}
