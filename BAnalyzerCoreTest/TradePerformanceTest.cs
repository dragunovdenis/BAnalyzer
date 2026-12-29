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

using BAnalyzerCore.TradeSim;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="PerformanceCalculator"/> and <see cref="PriceHistory"/>.
/// </summary>
[TestClass]
public class TradePerformanceTest
{
    /// <summary>
    /// Tolerance of the comparisons of the figures.
    /// </summary>
    private const double Precision = 1e-12;

    /// <summary>
    /// The first day of the test accounts.
    /// </summary>
    private static readonly DateTime Day0 = new(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// No current prices.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, decimal> NoPrices = new Dictionary<string, decimal>();

    /// <summary>
    /// Returns the given hour of the day with the given index.
    /// </summary>
    private static DateTime At(int day, int hour = 12) => Day0.AddDays(day).AddHours(hour);

    /// <summary>
    /// Returns an empty account with the given fee rate.
    /// </summary>
    private static TradeSimulator Create(decimal feeRate = 0m)
    {
        var sim = new TradeSimulator();
        sim.SetFeeRate(feeRate, out _).Should().BeTrue();
        return sim;
    }

    /// <summary>
    /// Deposits the given amount of USDT.
    /// </summary>
    private static void Deposit(TradeSimulator sim, decimal amount, DateTime time) =>
        sim.Deposit(amount, time, out _).Should().BeTrue();

    /// <summary>
    /// Withdraws the given amount of USDT.
    /// </summary>
    private static void Withdraw(TradeSimulator sim, decimal amount, DateTime time) =>
        sim.Withdraw(amount, time, out _).Should().BeTrue();

    /// <summary>
    /// Buys the given coin for the given amount of USDT.
    /// </summary>
    private static void Buy(TradeSimulator sim, string coin, decimal quote, decimal price, DateTime time) =>
        sim.Execute(new TradeOrder("Binance", coin + "USDT", TradeSide.Buy, quote, AmountUnit.Quote),
            price, price, 0.005m, time).Success.Should().BeTrue();

    /// <summary>
    /// Sells the given amount of the given coin (the whole balance by default).
    /// </summary>
    private static void Sell(TradeSimulator sim, string coin, decimal price, DateTime time, decimal? amount = null) =>
        sim.Execute(new TradeOrder("Binance", coin + "USDT", TradeSide.Sell, amount ?? sim.GetBalance(coin),
            AmountUnit.Coin), price, price, 0.005m, time).Success.Should().BeTrue();

    /// <summary>
    /// The closing prices of a coin on the consecutive days starting from the first one
    /// ("null" stands for a day without a price).
    /// </summary>
    private static (string Coin, decimal?[] Closes) Closes(string coin, params decimal?[] closes) => (coin, closes);

    /// <summary>
    /// Builds a history from the given daily prices and the given prices at single moments.
    /// </summary>
    private static PriceHistory History(DateTime start, (string Coin, decimal?[] Closes)[] coins,
        params (string Coin, DateTime Time, decimal Price)[] prices)
    {
        var closes = coins.ToDictionary(x => x.Coin, x => (IReadOnlyList<DailyPrice>)x.Closes
            .Select((price, i) => (price, i)).Where(y => y.price != null)
            .Select(y => new DailyPrice(Day0.AddDays(y.i), y.price.Value)).ToArray());

        return new PriceHistory(start, closes, prices.ToDictionary(x => PricePoint.At(x.Coin, x.Time), x => x.Price));
    }

    /// <summary>
    /// Builds a dictionary of current prices.
    /// </summary>
    private static Dictionary<string, decimal> Prices(params (string Coin, decimal Price)[] prices) =>
        prices.ToDictionary(x => x.Coin, x => x.Price);

    [TestMethod]
    public void NothingIsMeasuredBeforeTheFirstDeposit()
    {
        var sim = Create();

        var report = PerformanceCalculator.Calculate(sim, PriceHistory.Empty, NoPrices, At(0));
        var needs = PerformanceCalculator.GetPriceNeeds(sim);

        report.IsAvailable.Should().BeFalse();
        report.Problem.Should().Contain("Deposit");
        report.SinceUtc.Should().BeNull();
        needs.StartUtc.Should().BeNull();
        needs.Coins.Should().BeEmpty();
        needs.Points.Should().BeEmpty();
    }

    [TestMethod]
    public void CashAloneEarnsNothingAndHasNoSharpeRatio()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));

        var report = PerformanceCalculator.Calculate(sim, PriceHistory.Empty, NoPrices, At(4));

        report.IsAvailable.Should().BeTrue();
        report.SinceUtc.Should().Be(At(0, 10));
        report.FullDays.Should().Be(3);
        report.PaidIn.Should().Be(1000m);
        report.Value.Should().Be(1000m);
        report.Profit.Should().Be(0m);
        report.UnpricedCoins.Should().BeEmpty();
        report.Trading.TotalReturn.Should().Be(0);
        report.Trading.MeanDailyReturn.Should().Be(0);
        report.Trading.DailyDeviation.Should().Be(0);
        report.Trading.SharpeRatio.Should().BeNull();
        report.Holding.Should().BeNull();
        report.HoldingProblem.Should().Contain("bought");
        report.HoldingMix.Should().BeEmpty();
    }

    [TestMethod]
    public void DailyFiguresOfABoughtAndHeldCoin()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        var history = History(At(0, 10), [Closes("BTC", 110m, 121m, 108.9m, 119.79m, 119m)],
            ("BTC", At(0, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, Prices(("BTC", 120m)), At(4));

        // The day of the deposit is not a full one; the three full days bring +10 %, -10 % and +10 %.
        report.FullDays.Should().Be(3);
        report.Trading.TotalReturn.Should().BeApproximately(0.2, Precision);
        report.Trading.MeanDailyReturn.Should().BeApproximately(0.1 / 3, Precision);
        report.Trading.DailyDeviation.Should().BeApproximately(Math.Sqrt(0.04 / 3), Precision);
        report.Trading.SharpeRatio.Should().BeApproximately(Math.Sqrt(365.0 / 12), 1e-9);
        report.PaidIn.Should().Be(1000m);
        report.Value.Should().Be(1200m);
        report.Profit.Should().Be(200m);

        // Holding from the start is exactly what was done.
        report.HoldingProblem.Should().BeNull();
        report.HoldingMix.Should().Equal(new HoldingShare("BTC", 1.0));
        report.Holding.TotalReturn.Should().BeApproximately(0.2, Precision);
        report.Holding.MeanDailyReturn.Should().BeApproximately(0.1 / 3, Precision);
        report.Holding.DailyDeviation.Should().BeApproximately(Math.Sqrt(0.04 / 3), Precision);
        report.Holding.SharpeRatio.Should().BeApproximately(Math.Sqrt(365.0 / 12), 1e-9);
    }

    [TestMethod]
    public void TheCurrentDayIsValuedAtItsLatestCloseWithoutACurrentPrice()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        var history = History(At(0, 10), [Closes("BTC", 110m, 121m, 108.9m, 119.79m, 119m)],
            ("BTC", At(0, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, NoPrices, At(4));

        report.Trading.TotalReturn.Should().BeApproximately(0.19, Precision);
        report.Holding.TotalReturn.Should().BeApproximately(0.19, Precision);
        // The current day does not take part in the daily figures.
        report.Trading.MeanDailyReturn.Should().BeApproximately(0.1 / 3, Precision);
    }

    [TestMethod]
    public void HoldingPaysTheFeeOfTheFirstPurchaseOnce()
    {
        var sim = Create(0.01m);
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        var history = History(At(0, 10), [Closes("BTC", 110m, 121m)], ("BTC", At(0, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, Prices(("BTC", 130m)), At(2));

        sim.GetBalance("BTC").Should().Be(9.9m);
        report.Value.Should().Be(1287m);
        report.Trading.TotalReturn.Should().BeApproximately(0.287, Precision);
        report.Holding.TotalReturn.Should().BeApproximately(0.287, Precision);
        report.Trading.MeanDailyReturn.Should().BeApproximately(0.1, Precision);
        report.Holding.MeanDailyReturn.Should().BeApproximately(0.1, Precision);
    }

    [TestMethod]
    public void WithoutThePriceAtTheStartHoldingBeginsAtTheFirstCloseAndPaysTheFee()
    {
        var sim = Create(0.01m);
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        // The only known price of a minute belongs to another moment.
        var history = History(At(0, 10), [Closes("BTC", 110m, 121m, 108.9m)], ("BTC", At(0, 9), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, Prices(("BTC", 121m)), At(2));

        report.Trading.TotalReturn.Should().BeApproximately(0.99 * 1.21 - 1, Precision);
        // Bought at 110 at the end of the first day, less the fee.
        report.Holding.TotalReturn.Should().BeApproximately(0.99 * 121 / 110 - 1, Precision);
        report.Holding.MeanDailyReturn.Should().BeApproximately(0.1, Precision);
    }

    [TestMethod]
    public void DepositsAndWithdrawalsAreNeitherGainsNorLosses()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        Deposit(sim, 1000m, At(1, 15));
        Withdraw(sim, 1000m, At(2, 15));
        var history = History(At(0, 10), [Closes("BTC", 100m, 110m, 110m, 110m)],
            ("BTC", At(0, 10), 100m), ("BTC", At(1, 15), 105m), ("BTC", At(2, 15), 110m));

        var report = PerformanceCalculator.Calculate(sim, history, Prices(("BTC", 110m)), At(3));

        // The second day: +5 % on 1000 up to the deposit, then 2100 from 2050.
        var expected = 1.05 * 2100 / 2050 - 1;
        report.Trading.TotalReturn.Should().BeApproximately(expected, Precision);
        report.Trading.MeanDailyReturn.Should().BeApproximately(expected / 2, Precision);
        report.FullDays.Should().Be(2);
        report.PaidIn.Should().Be(1000m);
        report.Value.Should().Be(1100m);
        report.Profit.Should().Be(100m);
        report.Holding.TotalReturn.Should().BeApproximately(0.1, Precision);
    }

    [TestMethod]
    public void DepositMadeByMistakeAndTakenBackChangesNothing()
    {
        var sim = Create();
        Deposit(sim, 10_000m, At(0, 10));
        Withdraw(sim, 9_000m, At(0, 10).AddMinutes(1));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10).AddMinutes(2));
        var history = History(At(0, 10), [Closes("BTC", 110m, 110m)], ("BTC", At(0, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, NoPrices, At(1));

        report.Trading.TotalReturn.Should().BeApproximately(0.1, Precision);
        report.Holding.TotalReturn.Should().BeApproximately(0.1, Precision);
        report.PaidIn.Should().Be(1000m);
        report.Profit.Should().Be(100m);
    }

    [TestMethod]
    public void LateDepositDoesNotDiluteTheGainMadeBeforeIt()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        Deposit(sim, 10_000m, At(1, 23));
        var closes = new[] { Closes("BTC", 100m, 200m, 200m) };
        var start = ("BTC", At(0, 10), 100m);

        var exact = PerformanceCalculator.Calculate(sim, History(At(0, 10), closes, start, ("BTC", At(1, 23), 200m)),
            NoPrices, At(2));
        // Without the price of the minute the deposit is taken to have been made a day earlier.
        var approximate = PerformanceCalculator.Calculate(sim, History(At(0, 10), closes, start), NoPrices, At(2));

        exact.Trading.TotalReturn.Should().BeApproximately(1.0, Precision);
        exact.Holding.TotalReturn.Should().BeApproximately(1.0, Precision);
        approximate.Trading.TotalReturn.Should().BeApproximately(12_000.0 / 11_000 - 1, Precision);
        approximate.Value.Should().Be(12_000m);
        approximate.PaidIn.Should().Be(11_000m);
    }

    [TestMethod]
    public void WithdrawalBeforeALossDoesNotSoftenIt()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Withdraw(sim, 500m, At(1, 8));
        Buy(sim, "BTC", 500m, 100m, At(1, 9));
        var history = History(At(0, 10), [Closes("BTC", 100m, 50m, 50m)], ("BTC", At(0, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, NoPrices, At(2));

        report.Trading.TotalReturn.Should().BeApproximately(-0.5, Precision);
        report.Holding.TotalReturn.Should().BeApproximately(-0.5, Precision);
    }

    [TestMethod]
    public void MoreCanBeWithdrawnThanWasPaidIn()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        Sell(sim, "BTC", 200m, At(1, 10));
        Withdraw(sim, 1500m, At(1, 11));
        var history = History(At(0, 10), [Closes("BTC", 100m, 200m, 200m)], ("BTC", At(0, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, NoPrices, At(2));

        report.Trading.TotalReturn.Should().BeApproximately(1.0, Precision);
        report.PaidIn.Should().Be(-500m);
        report.Value.Should().Be(500m);
        report.Profit.Should().Be(1000m);
    }

    [TestMethod]
    public void ForgottenCentsAreNotMeasured()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        Sell(sim, "BTC", 110m, At(1, 10), 9.99999m);
        Withdraw(sim, sim.GetBalance("USDT"), At(1, 11));
        // What is left of the coin loses half of its value afterwards.
        var history = History(At(0, 10), [Closes("BTC", 110m, 110m, 55m, 55m)],
            ("BTC", At(0, 10), 100m), ("BTC", At(1, 11), 110m));

        var report = PerformanceCalculator.Calculate(sim, history, NoPrices, At(3));

        sim.GetBalance("BTC").Should().Be(0.00001m);
        report.Trading.TotalReturn.Should().BeApproximately(0.1, Precision);
        report.Holding.TotalReturn.Should().BeApproximately(0.1, Precision);
        report.FullDays.Should().Be(0);
        report.Profit.Should().Be(99.9989m + 0.00055m);
    }

    [TestMethod]
    public void HoldingIsMeasuredOverTheSameTimeAsTheAccount()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        Sell(sim, "BTC", 110m, At(1, 10));
        Withdraw(sim, 1100m, At(1, 10));
        // The price doubles while the account is empty.
        Deposit(sim, 1000m, At(3, 10));
        Buy(sim, "BTC", 1000m, 200m, At(3, 10));
        var history = History(At(0, 10), [Closes("BTC", 105m, 150m, 180m, 220m, 220m, 220m)],
            ("BTC", At(0, 10), 100m), ("BTC", At(1, 10), 110m), ("BTC", At(3, 10), 200m));

        var report = PerformanceCalculator.Calculate(sim, history, NoPrices, At(5));

        // +5 % and +4.76 % up to the withdrawal, +10 % after the second deposit.
        report.Trading.TotalReturn.Should().BeApproximately(0.21, Precision);
        report.Holding.TotalReturn.Should().BeApproximately(0.21, Precision);
        // Only the last but one day is measured from the beginning to the end.
        report.FullDays.Should().Be(1);
        report.Holding.MeanDailyReturn.Should().BeApproximately(0.0, Precision);
    }

    [TestMethod]
    public void HoldingMixesTheCoinsByTheMoneySpentOnThem()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "ETH", 400m, 10m, At(0, 10));
        Buy(sim, "BTC", 600m, 100m, At(0, 10));
        Sell(sim, "ETH", 9m, At(1, 10));
        var history = History(At(0, 10), [Closes("BTC", 110m, 110m, 110m), Closes("ETH", 9m, 18m, 18m)],
            ("BTC", At(0, 10), 100m), ("ETH", At(0, 10), 10m));

        var report = PerformanceCalculator.Calculate(sim, history, NoPrices, At(2));

        report.HoldingMix.Select(x => x.Coin).Should().Equal("BTC", "ETH");
        report.HoldingMix[0].Weight.Should().BeApproximately(0.6, Precision);
        report.HoldingMix[1].Weight.Should().BeApproximately(0.4, Precision);
        // 0.6 * 1.1 + 0.4 * 0.9 = 1.02 after the first day for both; the sold coin doubles afterwards.
        report.Trading.TotalReturn.Should().BeApproximately(0.02, Precision);
        report.Holding.TotalReturn.Should().BeApproximately(0.38, Precision);
    }

    [TestMethod]
    public void CoinWithoutPriceAtTheStartWaitsInUsdtUntilItHasOne()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 500m, 100m, At(0, 10));
        Buy(sim, "NEW", 500m, 10m, At(2, 10));
        var history = History(At(0, 10),
            [Closes("BTC", 100m, 100m, 100m, 100m), Closes("NEW", null, null, 10m, 12m)], ("BTC", At(0, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, Prices(("BTC", 100m), ("NEW", 12m)), At(4));

        report.IsAvailable.Should().BeTrue();
        report.UnpricedCoins.Should().BeEmpty();
        report.Trading.TotalReturn.Should().BeApproximately(0.1, Precision);
        report.Holding.TotalReturn.Should().BeApproximately(0.1, Precision);
        report.FullDays.Should().Be(3);
    }

    [TestMethod]
    public void DayWithoutPriceIsValuedAtTheLastKnownOne()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        var history = History(At(0, 10), [Closes("BTC", 110m, null, 121m)], ("BTC", At(0, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, Prices(("BTC", 121m)), At(3));

        // Nothing on the second day, +10 % on the third.
        report.Trading.MeanDailyReturn.Should().BeApproximately(0.05, Precision);
        report.Trading.TotalReturn.Should().BeApproximately(0.21, Precision);
        report.UnpricedCoins.Should().BeEmpty();
    }

    [TestMethod]
    public void OnlyTheDaysMeasuredFromBeginningToEndAreFull()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Withdraw(sim, 1000m, At(1, 10));
        Deposit(sim, 500m, At(3, 10));

        var report = PerformanceCalculator.Calculate(sim, PriceHistory.Empty, NoPrices, At(6));

        // The account is filled on the first and on the fourth day and emptied on the second.
        report.FullDays.Should().Be(2);
        report.Trading.TotalReturn.Should().Be(0);
        report.PaidIn.Should().Be(500m);
        report.Value.Should().Be(500m);
    }

    [TestMethod]
    public void OnTheFirstDayThereIsOnlyTheReturnToDate()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        var history = History(At(0, 10), [Closes("BTC", 104m)], ("BTC", At(0, 10), 100m));

        var today = PerformanceCalculator.Calculate(sim, history, Prices(("BTC", 105m)), At(0, 15));
        // A minute after midnight the first day is over, but it was not a full one.
        var nextDay = PerformanceCalculator.Calculate(sim, history, Prices(("BTC", 105m)), At(1, 0).AddMinutes(1));

        foreach (var report in new[] { today, nextDay })
        {
            report.FullDays.Should().Be(0);
            report.Trading.MeanDailyReturn.Should().BeNull();
            report.Trading.DailyDeviation.Should().BeNull();
            report.Trading.SharpeRatio.Should().BeNull();
        }

        today.Trading.TotalReturn.Should().BeApproximately(0.05, Precision);
        today.Holding.TotalReturn.Should().BeApproximately(0.05, Precision);
        nextDay.Trading.TotalReturn.Should().BeApproximately(0.05, Precision);
    }

    [TestMethod]
    public void OneFullDayGivesAMeanButNoDeviation()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));
        var history = History(At(0, 10), [Closes("BTC", 110m, 121m, 121m)], ("BTC", At(0, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, NoPrices, At(2));

        report.FullDays.Should().Be(1);
        report.Trading.MeanDailyReturn.Should().BeApproximately(0.1, Precision);
        report.Trading.DailyDeviation.Should().BeNull();
        report.Trading.SharpeRatio.Should().BeNull();
    }

    [TestMethod]
    public void CoinWithoutPriceHistoryIsValuedAtItsLastTradePrice()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 500m, 100m, At(0, 10));
        Buy(sim, "ETH", 500m, 10m, At(0, 10));
        var history = History(At(0, 10), [Closes("BTC", 110m, 110m)], ("BTC", At(0, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, NoPrices, At(1));

        report.IsAvailable.Should().BeTrue();
        report.UnpricedCoins.Should().Equal("ETH");
        report.Value.Should().Be(1050m);
        report.Trading.TotalReturn.Should().BeApproximately(0.05, Precision);
        report.Holding.Should().BeNull();
        report.HoldingProblem.Should().Contain("ETH");
    }

    [TestMethod]
    public void CurrentPricesAloneMeasureTheFirstDayButNotTheHolding()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(0, 10));
        Buy(sim, "BTC", 1000m, 100m, At(0, 10));

        var report = PerformanceCalculator.Calculate(sim, PriceHistory.Empty, Prices(("BTC", 110m)), At(0, 15));

        report.IsAvailable.Should().BeTrue();
        report.UnpricedCoins.Should().BeEmpty();
        report.Trading.TotalReturn.Should().BeApproximately(0.1, Precision);
        report.Holding.Should().BeNull();
        report.HoldingProblem.Should().Contain("BTC");
        report.HoldingMix.Should().ContainSingle();
    }

    [TestMethod]
    public void HistoryThatDoesNotExplainTheBalancesIsRefused()
    {
        var unexplained = new TradeSimulator(new TradeSimState
        {
            Balances = new Dictionary<string, decimal> { ["USDT"] = 100m },
            Transfers = [new TransferRecord { TimeUtc = At(0), Asset = "USDT", Amount = 50m }],
        });
        var overdrawn = new TradeSimulator(new TradeSimState
        {
            Balances = new Dictionary<string, decimal> { ["USDT"] = 20m },
            Transfers =
            [
                new TransferRecord { TimeUtc = At(0), Asset = "USDT", Amount = 50m },
                new TransferRecord { TimeUtc = At(0), Asset = "USDT", Amount = -80m },
                new TransferRecord { TimeUtc = At(0), Asset = "USDT", Amount = 50m },
            ],
        });

        foreach (var sim in new[] { unexplained, overdrawn })
        {
            var report = PerformanceCalculator.Calculate(sim, PriceHistory.Empty, NoPrices, At(2));

            report.IsAvailable.Should().BeFalse();
            report.Problem.Should().Contain("do not add up");
            report.SinceUtc.Should().Be(At(0));
        }
    }

    /// <summary>
    /// Returns an account of format version 1 upgraded at the given moment: it holds USDT and BTC
    /// and has traded another coin before.
    /// </summary>
    private static TradeSimulator CreateUpgraded(DateTime upgradeTime)
    {
        var state = new TradeSimState
        {
            Version = 1,
            FeeRate = 0.001m,
            Balances = new Dictionary<string, decimal> { ["USDT"] = 500m, ["BTC"] = 2m },
            Trades =
            [
                new TradeRecord
                {
                    Id = 3, TimeUtc = At(-30), Exchange = "Binance", Symbol = "ETHUSDT", Asset = "ETH",
                    Side = TradeSide.Buy, Price = 10m, CoinAmount = 5m, QuoteAmount = 50m, FeeAsset = "ETH",
                },
            ],
            NextTradeId = 4,
            Transfers = null,
        };

        TradeSimState.Upgrade(state, upgradeTime).Should().BeTrue();
        return new TradeSimulator(state);
    }

    [TestMethod]
    public void UpgradedAccountIsMeasuredFromTheUpgrade()
    {
        var sim = CreateUpgraded(At(0, 10));
        var history = History(At(0, 10), [Closes("BTC", 110m, 121m, 119m)], ("BTC", At(0, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, Prices(("BTC", 120m)), At(2));
        var needs = PerformanceCalculator.GetPriceNeeds(sim);

        // The trade made before the upgrade is not measured, and its coin needs no prices.
        needs.Coins.Should().Equal("BTC");
        needs.StartUtc.Should().Be(At(0, 10));
        needs.Points.Should().Equal(PricePoint.At("BTC", At(0, 10)));
        report.IsAvailable.Should().BeTrue();
        report.SinceUtc.Should().Be(At(0, 10));
        report.PaidIn.Should().Be(700m);
        report.Value.Should().Be(740m);
        report.Profit.Should().Be(40m);
        report.Trading.TotalReturn.Should().BeApproximately(740.0 / 700 - 1, Precision);
        report.Trading.MeanDailyReturn.Should().BeApproximately(742.0 / 720 - 1, Precision);

        // The coins that were there already are held without a fee.
        report.HoldingMix.Should().Equal(new HoldingShare("BTC", 1.0));
        report.Holding.TotalReturn.Should().BeApproximately(0.2, Precision);
    }

    [TestMethod]
    public void UpgradedAccountWithoutThePriceAtTheUpgradeStartsAtTheCloseOfThatDay()
    {
        var sim = CreateUpgraded(At(0, 10));
        var history = History(At(0, 10), [Closes("BTC", 110m, 119m)]);

        var report = PerformanceCalculator.Calculate(sim, history, Prices(("BTC", 121m)), At(1));

        report.PaidIn.Should().Be(720m);
        report.Trading.TotalReturn.Should().BeApproximately(742.0 / 720 - 1, Precision);
        report.Holding.TotalReturn.Should().BeApproximately(0.1, Precision);
        report.UnpricedCoins.Should().BeEmpty();
    }

    [TestMethod]
    public void CoinThatWasNeverTradedAndHasNoPricesCountsAsNothing()
    {
        var sim = CreateUpgraded(At(0, 10));

        var report = PerformanceCalculator.Calculate(sim, PriceHistory.Empty, NoPrices, At(2));

        report.IsAvailable.Should().BeTrue();
        report.UnpricedCoins.Should().Equal("BTC");
        report.PaidIn.Should().Be(500m);
        report.Value.Should().Be(500m);
        report.Trading.TotalReturn.Should().Be(0);
        report.Holding.Should().BeNull();
    }

    [TestMethod]
    public void PricesAreNeededAtTheStartAndForTheCoinsHeldAtEachTransfer()
    {
        var sim = Create();
        var (start, second, third, fourth) = (At(0, 10), At(1, 10).AddSeconds(59), At(2, 10), At(3, 10));
        Deposit(sim, 1000m, start);
        Buy(sim, "BTC", 500m, 100m, start);
        Buy(sim, "ETH", 100m, 10m, start);
        Deposit(sim, 50m, second);
        Sell(sim, "ETH", 10m, At(1, 11));
        Withdraw(sim, 100m, third);
        // With (next to) no USDT the account may be empty, so every coin may have to be valued.
        Withdraw(sim, sim.GetBalance("USDT"), fourth);

        var needs = PerformanceCalculator.GetPriceNeeds(sim);

        needs.StartUtc.Should().Be(start);
        needs.Coins.Should().Equal("BTC", "ETH");
        needs.Points.Should().Equal(
            PricePoint.At("BTC", start), PricePoint.At("ETH", start),
            new PricePoint("BTC", At(1, 10)), new PricePoint("ETH", At(1, 10)),
            PricePoint.At("BTC", third),
            PricePoint.At("BTC", fourth), PricePoint.At("ETH", fourth));
    }

    [TestMethod]
    public void NeedsAreCoveredByWhatWasLoadedForTheSameStart()
    {
        var points = new[] { PricePoint.At("BTC", At(0)), PricePoint.At("BTC", At(1)) };
        var needs = new PriceNeeds(At(0), ["BTC"], points);

        needs.AreCoveredBy(null).Should().BeFalse();
        needs.AreCoveredBy(needs).Should().BeTrue();
        needs.AreCoveredBy(new PriceNeeds(At(0), ["ETH", "BTC"], [.. points, PricePoint.At("ETH", At(0))]))
            .Should().BeTrue();
        needs.AreCoveredBy(new PriceNeeds(At(0, 13), ["BTC"], points)).Should().BeFalse();
        needs.AreCoveredBy(new PriceNeeds(At(0), ["ETH"], points)).Should().BeFalse();
        needs.AreCoveredBy(new PriceNeeds(At(0), ["BTC"], points[..1])).Should().BeFalse();
        // Nothing is needed, so anything that was loaded will do.
        new PriceNeeds(null, [], []).AreCoveredBy(needs).Should().BeTrue();
        new PriceNeeds(At(5), [], []).AreCoveredBy(needs).Should().BeTrue();
    }

    [TestMethod]
    public void EventIsNeverPutBeforeItsPredecessorWhenTheClockWasSetBack()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(2, 10));
        Buy(sim, "BTC", 1000m, 100m, At(1, 10));
        var history = History(At(2, 10), [Closes("BTC", null, null, 110m, 110m, 110m)], ("BTC", At(2, 10), 100m));

        var report = PerformanceCalculator.Calculate(sim, history, NoPrices, At(4));

        report.IsAvailable.Should().BeTrue();
        report.FullDays.Should().Be(1);
        report.Trading.TotalReturn.Should().BeApproximately(0.1, Precision);
    }

    [TestMethod]
    public void TimeBeforeTheStartMeasuresNothingYet()
    {
        var sim = Create();
        Deposit(sim, 1000m, At(2, 10));

        var report = PerformanceCalculator.Calculate(sim, PriceHistory.Empty, NoPrices, At(0));

        report.IsAvailable.Should().BeTrue();
        report.FullDays.Should().Be(0);
        report.Trading.TotalReturn.Should().Be(0);
    }

    [TestMethod]
    public void DatesTooFarApartAreRefused()
    {
        var sim = Create();
        Deposit(sim, 1000m, new DateTime(1800, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Deposit(sim, 1000m, new DateTime(2400, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var report = PerformanceCalculator.Calculate(sim, PriceHistory.Empty, NoPrices, At(0));

        report.IsAvailable.Should().BeFalse();
        report.Problem.Should().Contain("dates");
    }

    [TestMethod]
    public void PriceHistoryKeepsOnePositivePricePerDayInOrder()
    {
        var history = new PriceHistory(At(0), new Dictionary<string, IReadOnlyList<DailyPrice>>
        {
            ["BTC"] =
            [
                new DailyPrice(Day0.AddDays(3), 13m), new DailyPrice(Day0.AddDays(1), 11m),
                new DailyPrice(Day0.AddDays(2), 0m), new DailyPrice(Day0.AddDays(1).AddHours(5), 11.5m),
            ],
            ["ETH"] = [new DailyPrice(Day0, -1m)],
            ["XRP"] = null,
        }, new Dictionary<PricePoint, decimal>
        {
            [new PricePoint("BTC", At(0).AddSeconds(30))] = 10m,
            [PricePoint.At("ETH", At(0))] = 0m,
        });

        history.Coins.Should().Equal("BTC");
        history.StartUtc.Should().Be(At(0));
        history.GetCloses("BTC").Select(x => x.Close).Should().Equal(11.5m, 13m);
        history.GetCloses("ETH").Should().BeEmpty();
        history.GetCloses(null).Should().BeEmpty();
        history.GetClose("BTC", Day0).Should().BeNull();
        history.GetClose("BTC", Day0.AddDays(1).AddHours(23)).Should().Be(11.5m);
        history.GetClose("BTC", Day0.AddDays(2)).Should().Be(11.5m);
        history.GetClose("BTC", Day0.AddDays(3)).Should().Be(13m);
        history.GetClose("BTC", Day0.AddDays(30)).Should().Be(13m);
        history.GetClose("ETH", Day0).Should().BeNull();
        history.GetClose(null, Day0).Should().BeNull();
        history.GetFirstClose("BTC", Day0).Should().Be(new DailyPrice(Day0.AddDays(1), 11.5m));
        history.GetFirstClose("BTC", Day0.AddDays(2)).Should().Be(new DailyPrice(Day0.AddDays(3), 13m));
        history.GetFirstClose("BTC", Day0.AddDays(4)).Should().BeNull();
        history.GetFirstClose("ETH", Day0).Should().BeNull();

        // A price belongs to its whole minute.
        history.Prices.Should().ContainSingle();
        history.GetPriceAt("BTC", At(0)).Should().Be(10m);
        history.GetPriceAt("BTC", At(0).AddSeconds(59)).Should().Be(10m);
        history.GetPriceAt("BTC", At(0).AddSeconds(60)).Should().BeNull();
        history.GetPriceAt("ETH", At(0)).Should().BeNull();
        history.GetPriceAt(null, At(0)).Should().BeNull();
    }
}
