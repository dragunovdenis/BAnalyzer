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
/// Tests of the general bot: the steps of a ladder, the money of its slots, the grid,
/// and that the rules the backtester had before are ladders that decide exactly as they did.
/// </summary>
[TestClass]
public class LadderTest
{
    /// <summary>
    /// The beginning of the test histories.
    /// </summary>
    private static readonly DateTime Start = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// An indicator with the given values, whatever the prices are.
    /// </summary>
    private sealed class FixedIndicator(bool tradesAtLevel, params double[] values) : IBotIndicator
    {
        public string Description => "given values";
        public int WarmUp => 0;
        public DateTime? AvailableFrom => null;
        public bool TradesAtLevel => tradesAtLevel;
        public double[] Compute(IReadOnlyList<double> closes) => values.Skip(values.Length - closes.Count).ToArray();
    }

    /// <summary>
    /// Returns a bot on given values of an indicator that is not the price.
    /// </summary>
    private static LadderSetup OnValues(LadderDirection direction, params LadderStep[] steps) =>
        new("Test", "Does what its levels say.", new FixedIndicator(false), direction, steps);

    /// <summary>
    /// Returns a bot on the price with the given steps.
    /// </summary>
    private static LadderSetup OnPrice(LadderDirection direction, params LadderStep[] steps) =>
        new("Test", "Does what its levels say.", new PriceIndicator(), direction, steps);

    /// <summary>
    /// Feeds the given values of the indicator to a bot with the given setup, the first one as its start,
    /// and returns the number of steps that are in the coin after each of them.
    /// </summary>
    private static int[] CountInCoin(LadderSetup setup, params double[] values)
    {
        var bot = new LadderBot(setup);
        var fills = new List<LadderFill>();
        var result = new int[values.Length];

        for (var i = 0; i < values.Length; i++)
        {
            if (i == 0)
                bot.Start(values[i], 100, fills);
            else
                bot.Step(values[i], 100, 100, 100, 100, fills);

            result[i] = Enumerable.Range(0, bot.StepCount).Count(bot.IsInCoin);
        }

        fills.Should().OnlyContain(x => x.Price == 100, "a bot that is not on the price trades at the close");
        return result;
    }

    /// <summary>
    /// Returns whether a bot with one step holds the coin after each of the candles with the given closing
    /// prices, if it starts at the first of them.
    /// </summary>
    internal static bool[] Hold(LadderSetup setup, double[] closes)
    {
        var values = setup.Indicator.Compute(closes);
        var bot = new LadderBot(setup);
        var fills = new List<LadderFill>();
        var result = new bool[closes.Length];

        for (var i = 0; i < closes.Length; i++)
        {
            if (i == 0)
                bot.Start(values[i], closes[i], fills);
            else
                bot.Step(values[i], closes[i], closes[i], closes[i], closes[i], fills);

            result[i] = bot.IsInCoin(0);
        }

        return result;
    }

    /// <summary>
    /// Returns a candle with the given prices.
    /// </summary>
    private static KLine Candle(int index, double open, double low, double high, double close) => new()
    {
        OpenTime = Start.AddHours(index), CloseTime = Start.AddHours(index + 1).AddMilliseconds(-1), OpenPrice = open,
        LowPrice = low, HighPrice = high, ClosePrice = close, Volume = 1, QuoteVolume = close, TradeCount = 1,
    };

    /// <summary>
    /// Returns a random walk of closing prices, rounded to cents as the prices of an exchange are,
    /// with stretches in which the price does not move.
    /// </summary>
    private static double[] MarketLikeCloses(int count, int seed)
    {
        var random = new Random(seed);
        var result = new double[count];
        var price = 100.0;

        for (var i = 0; i < count; i++)
        {
            // Every now and then the price stands still for a while.
            if (random.Next(40) != 0 || i == 0)
                price *= Math.Exp(0.03 * (random.NextDouble() - 0.5));
            else
                for (var j = 0; j < 25 && i < count - 1; j++)
                    result[i++] = Math.Round(price, 2);

            result[i] = Math.Round(price, 2);
        }

        return result;
    }

    [TestMethod]
    public void TrendStepHoldsWhileTheIndicatorIsAboveItsLevel()
    {
        var setup = OnValues(LadderDirection.Trend, new LadderStep(0, 0));

        // At the level is not above it, and without a value there is no reason to hold.
        CountInCoin(setup, 1, -1, 0, 2, double.NaN, 3, 3).Should().Equal(1, 0, 0, 1, 0, 1, 1);
        CountInCoin(setup, double.NaN, 0, 1e-300, -1e-300).Should().Equal(0, 0, 1, 0);
    }

    [TestMethod]
    public void TrendStepWithALowerSellLevelDoesNotFlipAtEveryCrossing()
    {
        var setup = OnValues(LadderDirection.Trend, new LadderStep(0.55, 0.50));

        CountInCoin(setup, 0.52, 0.56, 0.53, 0.51, 0.50, 0.54, 0.55, 0.551, 0.50001, double.NaN)
            .Should().Equal(0, 1, 1, 1, 0, 0, 0, 1, 1, 0);

        // With both levels at the higher one the same values make five changes instead of three.
        CountInCoin(OnValues(LadderDirection.Trend, new LadderStep(0.55, 0.55)),
                0.52, 0.56, 0.53, 0.51, 0.50, 0.54, 0.55, 0.551, 0.50001, double.NaN)
            .Should().Equal(0, 1, 0, 0, 0, 0, 0, 1, 0, 0);
    }

    [TestMethod]
    public void ReversionStepBuysBelowOneLevelAndSellsAboveTheOther()
    {
        var setup = OnValues(LadderDirection.Reversion, new LadderStep(30, 70));

        // At a level is neither below nor above it.
        CountInCoin(setup, 50, 30, 29, 45, 70, 71, 30, 29.9, double.NaN, 20)
            .Should().Equal(0, 0, 1, 1, 1, 0, 0, 1, 0, 1);
        // A step whose condition holds at the start buys at once.
        CountInCoin(setup, 10, 50).Should().Equal(1, 1);
    }

    [TestMethod]
    public void SeveralStepsBuyInPortions()
    {
        var setup = OnValues(LadderDirection.Reversion, new LadderStep(35, 75), new LadderStep(30, 70),
            new LadderStep(25, 65), new LadderStep(20, 60));

        CountInCoin(setup, 36, 34, 28, 19, 60, 60.5, 72, 76).Should().Equal(0, 1, 2, 4, 4, 3, 1, 0);

        // A trend follower adds to what it has as the signal gets stronger.
        var trend = OnValues(LadderDirection.Trend, new LadderStep(0, -1), new LadderStep(2, 1),
            new LadderStep(4, 3));
        CountInCoin(trend, -2, 1, 2.5, 5, 3.5, 3, 0.5, -1).Should().Equal(0, 1, 2, 3, 3, 2, 1, 0);
    }

    [TestMethod]
    public void BotReportsTheStepsThatChangeAndWhatTheyTradeAt()
    {
        var bot = new LadderBot(OnValues(LadderDirection.Reversion, new LadderStep(30, 70), new LadderStep(20, 60)));
        var fills = new List<LadderFill>();

        bot.IsStarted.Should().BeFalse();
        bot.Start(25, 200, fills);
        bot.IsStarted.Should().BeTrue();
        bot.StartPrice.Should().Be(200);
        fills.Should().Equal(new LadderFill(0, true, 200));

        fills.Clear();
        bot.Step(15, 201, 190, 210, 195, fills);
        fills.Should().Equal(new LadderFill(1, true, 195));

        fills.Clear();
        bot.Step(65, 195, 195, 230, 220, fills);
        fills.Should().Equal(new LadderFill(1, false, 220));
        bot.IsInCoin(0).Should().BeTrue();
        bot.IsInCoin(1).Should().BeFalse();

        var startAgain = () => bot.Start(25, 200, fills);
        startAgain.Should().Throw<InvalidOperationException>();
        var stepUnstarted = () => new LadderBot(OnValues(LadderDirection.Trend, new LadderStep(0, 0)))
            .Step(1, 1, 1, 1, 1, fills);
        stepUnstarted.Should().Throw<InvalidOperationException>();
        var startAtNothing = () => new LadderBot(OnValues(LadderDirection.Trend, new LadderStep(0, 0)))
            .Start(1, 0, fills);
        startAtNothing.Should().Throw<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void StepsThatContradictTheirDirectionAreRefused()
    {
        var indicator = new FixedIndicator(false);
        var none = () => new LadderSetup("n", "r", indicator, LadderDirection.Trend, []);
        var trendUp = () => OnValues(LadderDirection.Trend, new LadderStep(0, 0.1));
        var reversionFlat = () => OnValues(LadderDirection.Reversion, new LadderStep(30, 30));
        var reversionDown = () => OnValues(LadderDirection.Reversion, new LadderStep(30, 20));
        var noLevel = () => OnValues(LadderDirection.Trend, new LadderStep(double.NaN, 0));
        var relative = () => new LadderSetup("n", "r", indicator, LadderDirection.Trend, [new LadderStep(1, 1)], true);

        none.Should().Throw<ArgumentException>();
        trendUp.Should().Throw<ArgumentException>().WithMessage("*at or below*");
        reversionFlat.Should().Throw<ArgumentException>().WithMessage("*above*");
        reversionDown.Should().Throw<ArgumentException>();
        noLevel.Should().Throw<ArgumentException>();
        relative.Should().Throw<ArgumentException>().WithMessage("*price*");

        // A trend step may never sell.
        OnValues(LadderDirection.Trend, new LadderStep(0, double.NegativeInfinity)).Steps.Should().HaveCount(1);
    }

    [TestMethod]
    public void GridBuysAtEachLevelAndSellsOneLevelHigher()
    {
        // The example of the design: levels 90, 95, 100, 105, 110 and a start at 102.
        var setup = GridPreset.CreateSetup(90, 110, 4, false, false);
        var bot = new LadderBot(setup);
        var fills = new List<LadderFill>();

        setup.Steps.Should().Equal(new LadderStep(90, 95), new LadderStep(95, 100), new LadderStep(100, 105),
            new LadderStep(105, 110));

        // The step whose buy level is above the price buys at once, at the price.
        bot.Start(102, 102, fills);
        fills.Should().Equal(new LadderFill(3, true, 102));

        // The price falls to 94: the steps at 100 and at 95 buy at their levels.
        fills.Clear();
        bot.Step(94, 101, 94, 101, 94, fills);
        fills.Should().BeEquivalentTo([new LadderFill(2, true, 100), new LadderFill(1, true, 95)]);

        // It rises to 106: they sell one level higher; the step that sells at 110 keeps the coin.
        fills.Clear();
        bot.Step(106, 95, 95, 106, 106, fills);
        fills.Should().BeEquivalentTo([new LadderFill(1, false, 100), new LadderFill(2, false, 105)]);
        Enumerable.Range(0, 4).Select(bot.IsInCoin).Should().Equal(false, false, false, true);

        // Below the range everything is in the coin, and nothing more is bought.
        fills.Clear();
        bot.Step(80, 104, 80, 104, 80, fills);
        fills.Should().BeEquivalentTo([new LadderFill(2, true, 100), new LadderFill(1, true, 95),
            new LadderFill(0, true, 90)]);
        fills.Clear();
        bot.Step(70, 80, 70, 80, 70, fills);
        fills.Should().BeEmpty();

        // Above the range everything is in USDT.
        bot.Step(120, 71, 71, 120, 120, fills);
        fills.Should().BeEquivalentTo([new LadderFill(0, false, 95), new LadderFill(1, false, 100),
            new LadderFill(2, false, 105), new LadderFill(3, false, 110)]);
        fills.Clear();
        bot.Step(130, 120, 120, 130, 130, fills);
        fills.Should().BeEmpty();
    }

    [TestMethod]
    public void OrderAtALevelIsFilledByATouchAndAtTheOpenIfTheCandleOpensBeyondIt()
    {
        var setup = OnPrice(LadderDirection.Reversion, new LadderStep(100, 105));
        var fills = new List<LadderFill>();

        LadderBot StartedAt(double price)
        {
            var result = new LadderBot(setup);
            result.Start(price, price, fills);
            fills.Clear();
            return result;
        }

        // A low a little above the level does not fill the order; a low exactly at it does.
        var bot = StartedAt(102);
        bot.Step(101, 102, 100.01, 102, 101, fills);
        fills.Should().BeEmpty();
        bot.Step(101, 101, 100, 101, 101, fills);
        fills.Should().Equal(new LadderFill(0, true, 100));

        // The same for the order to sell.
        fills.Clear();
        bot.Step(104, 101, 101, 104.99, 104, fills);
        fills.Should().BeEmpty();
        bot.Step(104, 104, 104, 105, 104, fills);
        fills.Should().Equal(new LadderFill(0, false, 105));

        // A candle that opens below the level to buy at pays its opening price, which is the better one.
        fills.Clear();
        bot = StartedAt(102);
        bot.Step(98, 97, 96, 99, 98, fills);
        fills.Should().Equal(new LadderFill(0, true, 97));

        // A candle that opens above the level to sell at gets its opening price.
        fills.Clear();
        bot.Step(108, 107, 106, 109, 108, fills);
        fills.Should().Equal(new LadderFill(0, false, 107));
    }

    [TestMethod]
    public void StepChangesOnceWithinACandleThatTouchesBothItsLevels()
    {
        var bot = new LadderBot(OnPrice(LadderDirection.Reversion, new LadderStep(100, 105)));
        var fills = new List<LadderFill>();
        bot.Start(102, 102, fills);

        // The candle does not tell which of the two levels it reached first: only the purchase counts.
        bot.Step(104, 102, 99, 106, 104, fills);
        fills.Should().Equal(new LadderFill(0, true, 100));

        fills.Clear();
        bot.Step(104, 104, 99, 106, 104, fills);
        fills.Should().Equal(new LadderFill(0, false, 105));
    }

    [TestMethod]
    public void TrendLadderOnThePriceBuysABreakoutAndSellsTheFallBack()
    {
        var bot = new LadderBot(OnPrice(LadderDirection.Trend, new LadderStep(110, 100)));
        var fills = new List<LadderFill>();
        bot.Start(105, 105, fills);
        fills.Should().BeEmpty();

        // The price comes up to the level: the order is filled there, or at the open of a candle above it.
        bot.Step(108, 105, 104, 109.9, 108, fills);
        fills.Should().BeEmpty();
        bot.Step(111, 108, 108, 112, 111, fills);
        fills.Should().Equal(new LadderFill(0, true, 110));

        fills.Clear();
        bot.Step(101, 111, 100.5, 111, 101, fills);
        fills.Should().BeEmpty();
        bot.Step(96, 95, 94, 97, 96, fills);
        fills.Should().Equal(new LadderFill(0, false, 95));

        fills.Clear();
        bot.Step(116, 115, 114, 117, 116, fills);
        fills.Should().Equal(new LadderFill(0, true, 115));

        // A bot that starts above its level buys at once.
        var above = new LadderBot(OnPrice(LadderDirection.Trend, new LadderStep(110, 100)));
        fills.Clear();
        above.Start(120, 120, fills);
        fills.Should().Equal(new LadderFill(0, true, 120));
    }

    [TestMethod]
    public void CandleWithoutUsablePricesCountsAsItsClose()
    {
        var bot = new LadderBot(OnPrice(LadderDirection.Reversion, new LadderStep(100, 105)));
        var fills = new List<LadderFill>();
        bot.Start(102, 102, fills);

        // The low says 0, which no price is: the candle is its close, which is above the level.
        bot.Step(101, double.NaN, 0, double.NaN, 101, fills);
        fills.Should().BeEmpty();

        // A high below the close is replaced by the close.
        bot.Step(99, 101, 101, 90, 99, fills);
        fills.Should().Equal(new LadderFill(0, true, 100));

        // So is a high below the close of a candle that rises through the level to sell at.
        fills.Clear();
        bot.Step(106, 104, 103, 100, 106, fills);
        fills.Should().Equal(new LadderFill(0, false, 105));
        var noClose = () => bot.Step(99, 99, 99, 99, double.NaN, fills);
        noClose.Should().Throw<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void LevelsCanBeGivenRelativeToThePriceAtTheStart()
    {
        var setup = GridPreset.CreateSetup(-10, 10, 2, true, false);
        setup.RelativeToStartPrice.Should().BeTrue();
        setup.Name.Should().Be("Grid -10 % … +10 %, 2 grids");

        var bot = new LadderBot(setup);
        var fills = new List<LadderFill>();
        bot.Start(250, 250, fills);

        bot.GetBuyLevel(0).Should().BeApproximately(225, 1e-9);
        bot.GetSellLevel(0).Should().BeApproximately(250, 1e-9);
        bot.GetBuyLevel(1).Should().BeApproximately(250, 1e-9);
        bot.GetSellLevel(1).Should().BeApproximately(275, 1e-9);

        // The same bot started at another price has its levels there.
        var other = new LadderBot(setup);
        other.Start(40, 40, fills);
        other.GetBuyLevel(0).Should().BeApproximately(36, 1e-9);
        other.GetSellLevel(1).Should().BeApproximately(44, 1e-9);
    }

    [TestMethod]
    public void LevelsAreSpreadByEqualStepsOrEqualPercentages()
    {
        LevelSpacing.Spread(100, 400, 3, LevelSpacing.Arithmetic).Should().Equal(100, 250, 400);
        LevelSpacing.Spread(100, 400, 3, LevelSpacing.Geometric).Should().Equal(100, 200, 400);
        LevelSpacing.Spread(35, 20, 4, LevelSpacing.Arithmetic).Should().Equal(35, 30, 25, 20);
        LevelSpacing.Spread(7, 9, 1, LevelSpacing.Arithmetic).Should().Equal(7);

        var levels = LevelSpacing.Spread(90, 110, 5, LevelSpacing.Geometric);
        levels[0].Should().Be(90);
        levels[^1].Should().Be(110);
        levels.Zip(levels.Skip(1), (x, y) => y / x).Should().OnlyContain(x => Math.Abs(x - levels[1] / 90) < 1e-12);

        var negative = () => LevelSpacing.Spread(-1, 5, 3, LevelSpacing.Geometric);
        negative.Should().Throw<ArgumentException>();
        var nothing = () => LevelSpacing.Spread(1, 5, 0, LevelSpacing.Arithmetic);
        nothing.Should().Throw<ArgumentOutOfRangeException>();

        var grid = GridPreset.CreateSetup(100, 400, 2, false, true);
        grid.Steps.Should().Equal(new LadderStep(100, 200), new LadderStep(200, 400));
        grid.Name.Should().Be("Grid 100 … 400, 2 grids, equal percentages");
    }

    [TestMethod]
    public void MoneyOfASlotGoesThroughItsRoundTripsWithItsGainsAndFees()
    {
        var account = new SlotAccount(2, 0.001);
        account.SlotCount.Should().Be(2);
        account.GetValue(123).Should().Be(1);
        account.GetMoney(0).Should().Be(0.5);

        account.Apply(new LadderFill(0, true, 100));
        account.GetCoins(0).Should().BeApproximately(0.5 / 100 * 0.999, 1e-15);
        account.GetMoney(0).Should().Be(0);
        account.SlotsInCoin.Should().Be(1);
        account.GetValue(110).Should().BeApproximately(0.5 + 0.5 / 100 * 0.999 * 110, 1e-15);

        // The gain of the round trip stays in the slot: the next purchase is made with more money.
        account.Apply(new LadderFill(0, false, 110));
        var afterFirst = 0.5 * 1.1 * 0.999 * 0.999;
        account.GetMoney(0).Should().BeApproximately(afterFirst, 1e-15);
        account.GetCoins(0).Should().Be(0);
        account.Apply(new LadderFill(0, true, 50));
        account.GetCoins(0).Should().BeApproximately(afterFirst / 50 * 0.999, 1e-15);

        // The other slot has not moved.
        account.GetMoney(1).Should().Be(0.5);
        account.TradeCount.Should().Be(3);
        account.SlotsInCoin.Should().Be(1);

        var buyTwice = () => account.Apply(new LadderFill(0, true, 50));
        buyTwice.Should().Throw<InvalidOperationException>();
        var sellNothing = () => account.Apply(new LadderFill(1, false, 50));
        sellNothing.Should().Throw<InvalidOperationException>();
        var noPrice = () => account.Apply(new LadderFill(1, true, 0));
        noPrice.Should().Throw<ArgumentOutOfRangeException>();
        var noSlots = () => new SlotAccount(0, 0);
        noSlots.Should().Throw<ArgumentOutOfRangeException>();
        var wrongFee = () => new SlotAccount(1, 1);
        wrongFee.Should().Throw<ArgumentOutOfRangeException>();

        // Without a fee and with any capital the value is what the prices make of it.
        var free = new SlotAccount(4, 0, 1000);
        free.Apply(new LadderFill(2, true, 20));
        free.GetValue(30).Should().BeApproximately(750 + 250 * 1.5, 1e-9);
    }

    [TestMethod]
    public void BacktestOfAGridTradesAtTheLevelsWithTheSlotsOfTheSteps()
    {
        // The example of the design again: a start at 102, a fall to 94, a rise to 106.
        var candles = new List<KLine>
        {
            Candle(0, 102, 102, 102, 102), Candle(1, 101, 94, 101, 94), Candle(2, 95, 95, 106, 106),
        };
        var grid = GridPreset.CreateSetup(90, 110, 4, false, false);

        var report = Backtester.Run(candles, 1, [grid, BuyAndHoldPreset.CreateSetup()],
            new BacktestOptions(FeeRate: 0));

        // A quarter each: bought at 102 and kept; bought at 100, sold at 105; bought at 95, sold at 100; unused.
        var result = report.Bots[0];
        var expected = 0.25 / 102 * 106 + 0.25 * 1.05 + 0.25 / 95 * 100 + 0.25;
        result.Total.TotalReturn.Should().BeApproximately(expected - 1, 1e-12);
        result.Trades.Should().Be(5);
        // One slot of four was in the coin during the first candle, three during the second.
        result.TimeInMarket.Should().BeApproximately((1 + 3) / 8.0, 1e-12);

        // With a fee every one of the five changes costs its share.
        var withFee = Backtester.Run(candles, 1, [grid], new BacktestOptions(FeeRate: 0.01)).Bots[0];
        var expectedWithFee = 0.25 / 102 * 0.99 * 106 + 0.25 * 1.05 * 0.99 * 0.99 +
                              0.25 / 95 * 100 * 0.99 * 0.99 + 0.25;
        withFee.Total.TotalReturn.Should().BeApproximately(expectedWithFee - 1, 1e-12);

        report.Bots[1].Total.TotalReturn.Should().BeApproximately(106.0 / 102 - 1, 1e-12);
        report.Bots[1].Trades.Should().Be(1);
        report.Bots[1].TimeInMarket.Should().Be(1);
    }

    [TestMethod]
    public void BacktestFillsAnOrderThatOnlyTheWickOfACandleReaches()
    {
        // The candles open and close away from the levels: only their lows and highs touch them.
        var candles = new List<KLine>
        {
            Candle(0, 102, 102, 102, 102), Candle(1, 102, 99.5, 102.5, 102), Candle(2, 102, 101.5, 105.5, 103),
            Candle(3, 103, 102, 104, 103),
        };

        var report = Backtester.Run(candles, 1, [OnPrice(LadderDirection.Reversion, new LadderStep(100, 105))],
            new BacktestOptions(FeeRate: 0));

        report.Bots[0].Trades.Should().Be(2);
        report.Bots[0].Total.TotalReturn.Should().BeApproximately(0.05, 1e-12);
        // In the coin during the second candle of three.
        report.Bots[0].TimeInMarket.Should().BeApproximately(1 / 3.0, 1e-12);
    }

    [TestMethod]
    public void BacktestDoesNotStartABotAtTheLastCandle()
    {
        // The candle before the period is one without trading, and the period is a single candle.
        var candles = new List<KLine>
        {
            Candle(0, 100, 100, 100, 100), KLine.Invalid(Start.AddHours(1), Start.AddHours(2).AddMilliseconds(-1)),
            Candle(2, 100, 90, 110, 105),
        };

        var report = Backtester.Run(candles, 2, [BuyAndHoldPreset.CreateSetup(),
            OnPrice(LadderDirection.Reversion, new LadderStep(200, 300))], new BacktestOptions(FeeRate: 0.01));

        // What would be bought at the last close could earn nothing but its fee.
        report.Bots.Should().OnlyContain(x => x.IsAvailable && x.Trades == 0 && x.TimeInMarket == 0);
        report.Bots.Should().OnlyContain(x => x.Total.TotalReturn == 0);
    }

    [TestMethod]
    public void BacktestCountsAnOrderFilledWithinTheLastCandleButNoDecisionAtItsClose()
    {
        var candles = new List<KLine>
        {
            Candle(0, 102, 102, 102, 102), Candle(1, 102, 101, 103, 102), Candle(2, 102, 99, 102, 99),
        };
        var grid = OnPrice(LadderDirection.Reversion, new LadderStep(100, 105));
        var atClose = new LadderSetup("Close", "Buys below 100.", new FixedIndicator(false, 102, 102, 99),
            LadderDirection.Reversion, [new LadderStep(100, 105)]);

        var report = Backtester.Run(candles, 1, [grid, atClose], new BacktestOptions(FeeRate: 0));

        // The order at 100 was waiting and is filled on the way down; what was bought is worth 99 at the end.
        report.Bots[0].Trades.Should().Be(1);
        report.Bots[0].Total.TotalReturn.Should().BeApproximately(99.0 / 100 - 1, 1e-12);
        // A purchase at the last close would earn nothing, so it is not made.
        report.Bots[1].Trades.Should().Be(0);
        report.Bots[1].Total.TotalReturn.Should().Be(0);
    }

    /// <summary>
    /// The strategies the backtester had and the bots that replace them, with the settings of both.
    /// </summary>
    private static IEnumerable<(IReferenceStrategy Strategy, LadderSetup Bot)> Replacements()
    {
        yield return (new BuyAndHoldStrategy(), BuyAndHoldPreset.CreateSetup());

        foreach (var period in new[] { 2, 5, 20, 50, 137 })
            yield return (new MovingAverageStrategy(period), MovingAveragePreset.CreateSetup(period));

        foreach (var (shortPeriod, longPeriod) in new[] { (1, 2), (5, 30), (20, 50), (49, 50), (20, 200) })
            yield return (new CrossoverStrategy(shortPeriod, longPeriod),
                CrossoverPreset.CreateSetup(shortPeriod, longPeriod));

        foreach (var (fast, slow, signal) in new[] { (12, 26, 9), (5, 13, 4), (2, 3, 2), (25, 26, 9) })
            yield return (new MacdStrategy(fast, slow, signal), MacdPreset.CreateSetup(fast, slow, signal));

        foreach (var (period, width) in new[] { (20, 2.0), (10, 1.5), (5, 1.9), (2, 0.9), (50, 0.1), (20, 4.3) })
            yield return (new BollingerStrategy(period, width), BollingerPreset.CreateSetup(period, width));
    }

    /// <summary>
    /// Checks that the given bot does on the given closing prices what the given strategy did: the same
    /// position after every candle, the same trades and the same money, in the figures of the report too.
    /// </summary>
    private static void CheckSame(IReferenceStrategy strategy, LadderSetup bot, double[] closes, int first,
        double feeRate, string because)
    {
        bot.Name.Should().Be(strategy.Name);
        bot.Rule.Should().Be(strategy.Rule);
        bot.WarmUp.Should().Be(strategy.WarmUp, strategy.Name);

        // Candle by candle, from the first candle on.
        Hold(bot, closes).Should().Equal(strategy.Decide(closes), $"{strategy.Name} {because}");

        // In a backtest, against the engine as it was: everything in or out, the money multiplied through.
        var candles = BacktesterTest.Candles(Start, 3600, closes.Select(x => (double?)x).ToArray());
        var report = Backtester.Run(candles, first, [bot, ReferenceStrategies.ToBot(strategy)],
            new BacktestOptions(FeeRate: feeRate));
        var begin = Math.Max(0, first - 1 - strategy.WarmUp);
        var decisions = new bool[closes.Length];
        strategy.Decide(closes.Skip(begin).ToArray()).CopyTo(decisions, begin);
        var expected = ReferenceStrategies.Replay(closes, Enumerable.Repeat(true, closes.Length).ToArray(), first,
            decisions, feeRate);

        var result = report.Bots[0];
        result.IsAvailable.Should().BeTrue();
        result.Trades.Should().Be(expected.Trades, $"{strategy.Name} {because}");
        result.TimeInMarket.Should().BeApproximately((double)expected.CandlesHeld / (closes.Length - first), 1e-15);

        // The value at the end of each day.
        for (var day = 0; day < result.Equity.Count; day++)
        {
            var lastOfDay = Math.Min(closes.Length - 1, first + (day + 1) * 24 - 1);
            result.Equity[day].Should().BeApproximately(expected.Equity[lastOfDay - first],
                1e-12 * expected.Equity[lastOfDay - first], $"{strategy.Name} {because}, day {day}");
        }

        // The figures are those of the same decisions made by the bot that copies the strategy.
        result.Total.TotalReturn.Should().BeApproximately(report.Bots[1].Total.TotalReturn, 1e-12);
        (result.Total.SharpeRatio ?? 0).Should().BeApproximately(report.Bots[1].Total.SharpeRatio ?? 0, 1e-9);
        result.Total.SharpeRatio.HasValue.Should().Be(report.Bots[1].Total.SharpeRatio.HasValue);
        result.Trades.Should().Be(report.Bots[1].Trades);
    }

    [TestMethod]
    public void EveryStrategyTheBacktesterHadIsALadderThatDecidesTheSame()
    {
        var replacements = Replacements().ToArray();

        foreach (var seed in new[] { 1, 2, 3, 4, 5, 6 })
        {
            // A smooth random walk, and one that looks like a market: prices in cents that sometimes stand still.
            var smooth = PredictionDatasetTest.RandomCandles(1500, seed).Select(x => x.ClosePrice).ToArray();
            var marketLike = MarketLikeCloses(1500, seed);

            foreach (var (strategy, bot) in replacements)
            {
                CheckSame(strategy, bot, smooth, 24 * 40, 0.001, $"on the random walk {seed}");
                CheckSame(strategy, bot, marketLike, 24 * 40, 0.001, $"on the market-like prices {seed}");
            }
        }

        // The prices that stand still do make bands without width and averages that equal the price.
        var still = MarketLikeCloses(1500, 1);
        Enumerable.Range(30, still.Length - 30).Count(x => still.Skip(x - 20).Take(20).Distinct().Count() == 1)
            .Should().BeGreaterThan(5);
    }

    [TestMethod]
    public void LadderOfAStrategyDecidesTheSameWithoutFeesAndWithLittleHistory()
    {
        var closes = MarketLikeCloses(700, 9);

        foreach (var (strategy, bot) in Replacements().Where(x => x.Strategy.WarmUp < 250))
        {
            CheckSame(strategy, bot, closes, 24 * 12, 0, "without a fee");
            // Less history before the period than the bot asks for.
            CheckSame(strategy, bot, closes, 24, 0.002, "with a day of history");
        }
    }

    [TestMethod]
    public void BandPositionIsBelowZeroAndAboveOneExactlyOutsideTheBand()
    {
        // The rounding of a division must not move a price across a band.
        BandPositionIndicator.GetPosition(99.99999999999999, 100, 300).Should().BeNegative();
        BandPositionIndicator.GetPosition(100, 100, 300).Should().Be(0);
        BandPositionIndicator.GetPosition(300, 100, 300).Should().Be(1);
        BandPositionIndicator.GetPosition(300.00000000000006, 100, 300).Should().BeGreaterThan(1);
        BandPositionIndicator.GetPosition(200, 100, 300).Should().Be(0.5);
        BandPositionIndicator.GetPosition(1e-320, 0, 1e300).Should().BeInRange(0, 1);

        // A band without width: the price in it is neither low nor high.
        BandPositionIndicator.GetPosition(5, 5, 5).Should().Be(0.5);
        BandPositionIndicator.GetPosition(4, 5, 5).Should().BeNegative();
        BandPositionIndicator.GetPosition(6, 5, 5).Should().BeGreaterThan(1);
        BandPositionIndicator.GetPosition(5, double.NaN, double.NaN).Should().Be(double.NaN);
    }

    [TestMethod]
    public void RsiBotBuysLowAndSellsHigh()
    {
        var closes = PredictionDatasetTest.RandomCandles(600, 3).Select(x => x.ClosePrice).ToArray();
        var setup = RsiPreset.CreateSetup(14, 30, 70);
        var rsi = BAnalyzerCore.TechnicalAnalysis.TechnicalIndicators.Rsi(closes, 14);

        RsiPreset.CreateSetup(7, 25.5, 60).Name.Should().Be("RSI(7, 25.5/60)");
        setup.Name.Should().Be("RSI(14, 30/70)");
        setup.WarmUp.Should().Be(140);
        setup.Direction.Should().Be(LadderDirection.Reversion);
        setup.Indicator.Compute(closes).Should().Equal(rsi);

        // Levels a random walk reaches often enough to say something.
        var hold = Hold(RsiPreset.CreateSetup(14, 40, 60), closes);
        var expected = false;

        for (var i = 0; i < closes.Length; i++)
        {
            expected = double.IsNaN(rsi[i]) ? false : rsi[i] < 40 || (expected && !(rsi[i] > 60));
            hold[i].Should().Be(expected, $"candle {i}");
        }

        hold.Should().Contain(true).And.Contain(false);
        hold.Zip(hold.Skip(1)).Count(x => x.First != x.Second).Should().BeGreaterThan(3);
    }
}
