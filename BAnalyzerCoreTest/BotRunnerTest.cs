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
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.TradeSim;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of the bots of the Trade Simulator, with a clock and an exchange under the control of the test.
/// </summary>
[TestClass]
public class BotRunnerTest
{
    /// <summary>
    /// Name of the exchange.
    /// </summary>
    private const string Exchange = "Binance";

    /// <summary>
    /// The symbol the bots trade.
    /// </summary>
    private string Symbol { get; set; } = "BTCUSDT";

    /// <summary>
    /// The size of the candles.
    /// </summary>
    private static readonly TimeGranularity Hourly = new("1h", 3600);

    /// <summary>
    /// Folder of the test files.
    /// </summary>
    private string _folder;

    /// <summary>
    /// The clock.
    /// </summary>
    private ManualTimeProvider _clock;

    /// <summary>
    /// The candles the exchange has or is going to have, by symbol.
    /// </summary>
    private readonly Dictionary<string, List<KLine>> _candles = new();

    /// <summary>
    /// The current price; "null" if there is none.
    /// </summary>
    private double? _price;

    /// <summary>
    /// "True" while the candles can't be loaded.
    /// </summary>
    private bool _isDown;

    /// <summary>
    /// The exchange publishes a candle this much later than it should.
    /// </summary>
    private TimeSpan _delay;

    /// <summary>
    /// The number of times the candles were asked for.
    /// </summary>
    private int _requests;

    /// <summary>
    /// The number of times the price was asked for.
    /// </summary>
    private int _priceRequests;

    /// <summary>
    /// If set, the price is only given when this task has completed.
    /// </summary>
    private Task _priceGate;

    [TestInitialize]
    public void Initialize()
    {
        _folder = Path.Combine(Path.GetTempPath(), "BAnalyzerBotRunnerTest-" + Guid.NewGuid().ToString("N"));
        _clock = new ManualTimeProvider(new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// Returns the exchange: it shows the candles that have closed by the clock and, with a wrong price,
    /// the one that is still forming.
    /// </summary>
    private StubToolClient CreateClient() => new([])
    {
        CacheHistoryHandler = (symbol, granularity, from, cache, _, _) =>
        {
            _requests++;

            if (_isDown)
                return Task.FromResult(false);

            // Like the real client: everything since the last candle that is stored, which may have been
            // stored while it was forming, and what is asked for before that.
            var now = _clock.UtcNow - _delay;
            var grid = cache.GetAssetViewThreadSafe(symbol).GetGridThreadSafe(granularity);
            var begin = grid.Blocks.Count > 0 && grid.Blocks[^1].Data[^1].OpenTime < from
                ? grid.Blocks[^1].Data[^1].OpenTime : from;
            var shown = _candles[symbol].Where(x => x.OpenTime >= begin && x.OpenTime <= now)
                .Select(x => x.CloseTime < now || x.IsInvalid() ? x : Forming(x)).ToArray();

            if (shown.Length > 0)
                grid.AppendThreadSafe(shown);

            return Task.FromResult(true);
        },
        PriceHandler = async symbol =>
        {
            Interlocked.Increment(ref _priceRequests);

            if (_priceGate != null)
                await _priceGate;

            return _price is { } price ? new PriceData(price, symbol, _clock.UtcNow) : null;
        },
    };

    /// <summary>
    /// Returns the given candle as it may look before it has closed.
    /// </summary>
    private static KLine Forming(KLine candle) => new()
    {
        OpenTime = candle.OpenTime, CloseTime = candle.CloseTime, OpenPrice = candle.OpenPrice, HighPrice = 1e6,
        LowPrice = 1e-6, ClosePrice = candle.ClosePrice * 3, Volume = 1, QuoteVolume = 1, TradeCount = 1,
    };

    /// <summary>
    /// The storage of the bots.
    /// </summary>
    private RunningBotFileStore Store => new(Path.Combine(_folder, "bots"));

    /// <summary>
    /// The folder of the networks.
    /// </summary>
    private string ModelsFolder => Path.Combine(_folder, "Models");

    /// <summary>
    /// Returns a runner of the stored bots.
    /// </summary>
    private BotRunner CreateRunner(IRunningBotStore store = null)
    {
        var client = CreateClient();
        return new BotRunner(x => x == Exchange ? client : null, new HistoryStore(Path.Combine(_folder, "Cache")),
            store ?? Store, ModelsFolder, _clock);
    }

    /// <summary>
    /// Returns a definition of the given preset with the given values in place of the default ones.
    /// </summary>
    private static BotDefinition Define(string preset, params (string Key, string Value)[] values)
    {
        var result = BotCatalog.Find(preset).CreateDefinition();

        foreach (var (key, value) in values)
            result.SetValue(key, value);

        return result;
    }

    /// <summary>
    /// Returns a request to start a bot with the given definition.
    /// </summary>
    private BotStartRequest Request(BotDefinition definition, decimal capital = 10_000m) =>
        new(definition, Exchange, Symbol, Hourly, capital, 0.001m);

    /// <summary>
    /// Starts a bot with the given definition.
    /// </summary>
    private async Task<RunningBot> StartAsync(BotRunner runner, BotDefinition definition,
        decimal capital = 10_000m)
    {
        var (bot, problem) = await runner.StartAsync(Request(definition, capital));
        problem.Should().BeNull();
        return bot;
    }

    /// <summary>
    /// Moves the clock to shortly after the close of the candle with the given index, sets the price
    /// to what the candle closed at and lets the runner work.
    /// </summary>
    private async Task CloseAsync(BotRunner runner, int index)
    {
        var candle = _candles[Symbol][index];
        _clock.UtcNow = candle.OpenTime + Hourly.Span + TimeSpan.FromSeconds(3);

        if (!candle.IsInvalid())
            _price = candle.ClosePrice;

        await runner.TickAsync();
    }

    /// <summary>
    /// Returns the kinds of the records of the journal of the given bot.
    /// </summary>
    private static IEnumerable<BotJournalKind> Kinds(RunningBot bot) => bot.Journal.Select(x => x.Kind);

    /// <summary>
    /// Checks that the steps of the given bot own what its account holds.
    /// </summary>
    private static void CheckBooks(RunningBot bot)
    {
        bot.Slots.Sum(x => x.Money).Should().Be(bot.Simulator.GetBalance("USDT"));
        bot.Slots.Sum(x => x.Coins).Should().Be(bot.Simulator.GetBalance(bot.Asset));
        bot.Slots.Should().OnlyContain(x => x.InCoin ? x.Money == 0 && x.Coins > 0 : x.Coins == 0);
        RunningBotState.Validate(bot.Snapshot()).Should().BeNull();
    }

    /// <summary>
    /// Runs a bot over the candles from "first" on and checks that it trades as it does in a backtest.
    /// </summary>
    private async Task CheckAgainstBacktestAsync(BotDefinition definition, int first, int restartAt = -1)
    {
        var candles = _candles[Symbol];
        var auxiliary = _candles.FirstOrDefault(x => x.Key != Symbol).Value;
        var context = new BotContext(Exchange, Symbol, Hourly, ModelsFolder);
        using var prepared = BotCatalog.Find(definition).Prepare(definition, context);
        prepared.Problem.Should().BeNull();
        var backtest = Backtester.Run(candles, first, [prepared.CreateSetup(candles, auxiliary)],
            new BacktestOptions(FeeRate: 0.001)).Bots[0];
        context.Dispose();

        // Started while the last candle before the period is forming, so that it is the first one decided on.
        _clock.UtcNow = candles[first - 1].OpenTime.AddMinutes(20);
        _price = candles[first - 2].ClosePrice;
        var runner = CreateRunner();
        var bot = await StartAsync(runner, definition);
        await runner.TickAsync();
        bot.HasDecided.Should().BeFalse("the candle has not closed yet");

        for (var i = first - 1; i < candles.Count - 1; i++)
        {
            if (i == restartAt)
            {
                runner.Shutdown();
                runner = CreateRunner();
                bot = runner.Bots.Should().ContainSingle().Subject;
            }

            await CloseAsync(runner, i);
            bot.Problem.Should().BeNull();
        }

        bot.Name.Should().Be(backtest.Name);
        bot.Simulator.Trades.Should().HaveCount(backtest.Trades, bot.Name);
        backtest.Trades.Should().BeGreaterThan(3, bot.Name);
        Kinds(bot).Should().NotContain([BotJournalKind.Gap, BotJournalKind.Refused]);
        CheckBooks(bot);

        // The account rounds its amounts, the backtest does not.
        bot.SetPrice((decimal)candles[^1].ClosePrice);
        ((double)bot.Return!.Value).Should().BeApproximately(backtest.Total.TotalReturn, 1e-6, bot.Name);
        runner.Shutdown();
    }

    /// <summary>
    /// Checks the given bots, one after the other, against their backtests.
    /// </summary>
    private async Task CheckAllAgainstBacktestAsync(params BotDefinition[] definitions)
    {
        _candles[Symbol] = PredictionDatasetTest.RandomCandles(600, 3);

        foreach (var definition in definitions)
        {
            await CheckAgainstBacktestAsync(definition, 200);
            Directory.Delete(_folder, recursive: true);
        }
    }

    [TestMethod]
    public Task TrendFollowersMakeTheTradesOfTheirBacktest() => CheckAllAgainstBacktestAsync(
        Define("sma", ("period", "10")), Define("crossover", ("short", "3"), ("long", "12")),
        Define("macd", ("fast", "4"), ("slow", "9"), ("signal", "3")));

    [TestMethod]
    public Task BetsOnAReturnMakeTheTradesOfTheirBacktest() => CheckAllAgainstBacktestAsync(
        Define("bollinger", ("period", "10"), ("width", "1.5")),
        Define("rsi", ("period", "7"), ("buy", "40"), ("sell", "60")),
        Define("custom", ("indicator", "rsi"), ("period", "7"), ("direction", "reversion"), ("steps", "4"),
            ("first", "45"), ("last", "30"), ("distance", "20")));

    [TestMethod]
    public async Task BotGoesOnAfterARestartAsIfNothingHadHappened()
    {
        _candles[Symbol] = PredictionDatasetTest.RandomCandles(400, 5);
        await CheckAgainstBacktestAsync(Define("sma", ("period", "10")), 100, restartAt: 250);
    }

    [TestMethod]
    public async Task CandlesWithoutTradingAreHandledAsInTheBacktest()
    {
        var candles = PredictionDatasetTest.RandomCandles(400, 6);

        foreach (var i in new[] { 95, 150, 151, 152, 230, 301 })
            candles[i] = KLine.Invalid(candles[i].OpenTime, candles[i].CloseTime);

        _candles[Symbol] = candles;
        await CheckAgainstBacktestAsync(Define("sma", ("period", "10")), 100);
    }

    [TestMethod]
    public async Task BotFollowsANetworkAsInTheBacktest()
    {
        var (trained, _, candles) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        var fileName = Path.GetFileName(new PredictorModelStore(ModelsFolder).Save(model));
        _candles[Symbol] = candles;
        var first = candles.FindIndex(x => x.OpenTime == BacktestRunner.GetFirstUnseenTime(model.Info));

        await CheckAgainstBacktestAsync(NetworkPreset.CreateDefinition(fileName, 0.5), first);
    }

    [TestMethod]
    public async Task BotFollowsANetworkWithASecondCoinAsInTheBacktest()
    {
        var (trained, _, candles, auxiliary) = PredictorModelStoreTest.TrainAuxiliaryModel();
        using var model = trained;
        var fileName = Path.GetFileName(new PredictorModelStore(ModelsFolder).Save(model));
        Symbol = model.Info.Symbol;
        _candles[Symbol] = candles;
        // The second coin has a gap within the period, for which there is no prediction.
        var first = candles.FindIndex(x => x.OpenTime == BacktestRunner.GetFirstUnseenTime(model.Info));
        var gap = auxiliary.FindIndex(x => x.OpenTime == candles[first + 10].OpenTime);
        auxiliary[gap] = KLine.Invalid(auxiliary[gap].OpenTime, auxiliary[gap].CloseTime);
        _candles[model.Info.AuxiliarySymbol] = auxiliary;

        await CheckAgainstBacktestAsync(NetworkPreset.CreateDefinition(fileName, 0.5), first);
    }

    [TestMethod]
    public async Task HaltLongerThanWhatIsLoadedAtOnceIsHandledAsInTheBacktest()
    {
        var candles = PredictionDatasetTest.RandomCandles(500, 6);

        for (var i = 150; i < 360; i++)
            candles[i] = KLine.Invalid(candles[i].OpenTime, candles[i].CloseTime);

        _candles[Symbol] = candles;
        // The first decisions after the halt need the price before it; no gap may be recorded.
        await CheckAgainstBacktestAsync(Define("sma", ("period", "10")), 100);
    }

    [TestMethod]
    public async Task CandlesMissedBeforeOneWithoutTradingAreRecordedToo()
    {
        var candles = PredictionDatasetTest.RandomCandles(200, 6);

        foreach (var i in new[] { 120, 121, 150 })
            candles[i] = KLine.Invalid(candles[i].OpenTime, candles[i].CloseTime);

        _candles[Symbol] = candles;
        _price = 100;
        _clock.UtcNow = candles[100].OpenTime.AddMinutes(30);
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("sma", ("period", "10")));
        await CloseAsync(runner, 100);
        bot.HasDecided.Should().BeTrue();

        // 101 to 149 were missed, two of which had nothing to decide on; the one at hand has no trading.
        await CloseAsync(runner, 150);
        bot.Journal.Where(x => x.Kind == BotJournalKind.Gap).Should().ContainSingle()
            .Which.Text.Should().Contain("47 candles");
        bot.LastCandleUtc.Should().Be(candles[150].OpenTime);
        Store.Load().States[0].LastCandleUtc.Should().Be(candles[150].OpenTime);

        // It is done with that candle, and has missed nothing before the next one.
        var requests = _requests;
        _clock.UtcNow += TimeSpan.FromMinutes(5);
        await runner.TickAsync();
        _requests.Should().Be(requests);
        await CloseAsync(runner, 151);
        Kinds(bot).Count(x => x == BotJournalKind.Gap).Should().Be(1);
        bot.LastPrice.Should().Be((decimal)candles[151].ClosePrice);
    }

    [TestMethod]
    public async Task ClockThatWasAheadDoesNotStopABot()
    {
        var candles = PredictionDatasetTest.RandomCandles(200, 6);
        _candles[Symbol] = candles;
        _price = 100;
        // The clock is five hours ahead when the bots are started.
        _clock.UtcNow = candles[105].OpenTime.AddMinutes(30);
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("sma", ("period", "10")));
        var grid = await StartAsync(runner, Define("grid"));
        await runner.TickAsync();

        _clock.UtcNow = candles[100].OpenTime.AddMinutes(30);
        await runner.TickAsync();
        bot.LastCandleUtc.Should().Be(candles[99].OpenTime);
        await CloseAsync(runner, 100);
        bot.HasDecided.Should().BeTrue();
        bot.LastCandleUtc.Should().Be(candles[100].OpenTime);
        grid.LastPrice.Should().Be((decimal)candles[100].ClosePrice);
        Kinds(bot).Should().NotContain(BotJournalKind.Gap);
    }

    [TestMethod]
    public async Task BotWithoutItsNetworkIsNotStartedAndWaitsIfItIsLostLater()
    {
        var (trained, _, candles) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        var path = new PredictorModelStore(ModelsFolder).Save(model);
        var definition = NetworkPreset.CreateDefinition(Path.GetFileName(path), 0.5);
        _candles[Symbol] = candles;
        var first = candles.FindIndex(x => x.OpenTime == BacktestRunner.GetFirstUnseenTime(model.Info));
        _clock.UtcNow = candles[first].OpenTime.AddMinutes(5);
        _price = 100;

        var runner = CreateRunner();
        var (none, problem) = await runner.StartAsync(Request(NetworkPreset.CreateDefinition("no.rnnmodel", 0.5)));
        none.Should().BeNull();
        problem.Should().Contain("could not be loaded");
        runner.Bots.Should().BeEmpty();

        await StartAsync(runner, definition);
        runner.Shutdown();
        File.Move(path, path + ".away");

        var later = CreateRunner();
        await CloseAsync(later, first);
        later.Bots[0].Problem.Should().Contain("could not be loaded");
        later.Bots[0].HasDecided.Should().BeFalse();

        File.Move(path + ".away", path);
        await later.TickAsync();
        later.Bots[0].HasDecided.Should().BeFalse("it is only tried again after a while");
        _clock.UtcNow += BotRunner.PrepareRetryDelay;
        await later.TickAsync();
        later.Bots[0].Problem.Should().BeNull();
        later.Bots[0].HasDecided.Should().BeTrue();
        later.Shutdown();
    }

    [TestMethod]
    public async Task BotDecidesOncePerCandleAndOnlyOnFinalOnes()
    {
        var candles = PredictionDatasetTest.RandomCandles(100, 2);
        _candles[Symbol] = candles;
        _price = 100;
        _clock.UtcNow = candles[50].OpenTime.AddMinutes(59);
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("sma", ("period", "10")));
        await runner.TickAsync();
        _requests.Should().Be(0);

        // Right after the close there is nothing to ask for yet.
        _clock.UtcNow = candles[51].OpenTime.AddSeconds(1);
        await runner.TickAsync();
        _requests.Should().Be(0);

        // The exchange still shows the candle as forming: its clock is behind ours.
        _delay = TimeSpan.FromSeconds(8);
        _clock.UtcNow = candles[51].OpenTime.AddSeconds(3);
        await runner.TickAsync();
        _requests.Should().Be(1);
        bot.HasDecided.Should().BeFalse();
        bot.Problem.Should().BeNull();

        _clock.UtcNow = candles[51].OpenTime.AddSeconds(9);
        await runner.TickAsync();
        bot.HasDecided.Should().BeTrue();
        bot.LastCandleUtc.Should().Be(candles[50].OpenTime);
        _requests.Should().Be(2);

        // The rest of the hour the bot has nothing to do.
        foreach (var minute in new[] { 1, 10, 30, 59 })
        {
            _clock.UtcNow = candles[51].OpenTime.AddMinutes(minute);
            await runner.TickAsync();
        }

        _requests.Should().Be(2);

        // A coin the exchange shows no new candle of: after a while the last one is taken for final.
        _delay = TimeSpan.Zero;
        candles.RemoveRange(52, candles.Count - 52);
        _clock.UtcNow = candles[51].OpenTime.AddHours(1).AddSeconds(3);
        await runner.TickAsync();
        bot.LastCandleUtc.Should().Be(candles[50].OpenTime);
        _clock.UtcNow = candles[51].OpenTime.AddHours(1) + BotRunner.FinalDelay - TimeSpan.FromSeconds(1);
        await runner.TickAsync();
        bot.LastCandleUtc.Should().Be(candles[50].OpenTime);
        // It is asked for less and less often until then.
        _clock.UtcNow = candles[51].OpenTime.AddHours(1) + BotRunner.FinalDelay + BotRunner.RetryDelay;
        await runner.TickAsync();
        bot.LastCandleUtc.Should().Be(candles[51].OpenTime);
    }

    [TestMethod]
    public async Task BotThatCanNotReachTheExchangeSaysSoAndTriesAgain()
    {
        var candles = PredictionDatasetTest.RandomCandles(100, 2);
        _candles[Symbol] = candles;
        _price = 100;
        _clock.UtcNow = candles[50].OpenTime.AddMinutes(30);
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("sma", ("period", "10")));

        _isDown = true;
        await CloseAsync(runner, 50);
        bot.Problem.Should().Contain("could not be loaded from Binance");
        await runner.TickAsync();
        _requests.Should().Be(1, "it waits before it tries again");

        // The candles are back but there is no price.
        _isDown = false;
        _price = null;
        _clock.UtcNow += BotRunner.RetryDelay;
        await runner.TickAsync();
        bot.Problem.Should().Contain("no price");
        bot.HasDecided.Should().BeFalse();

        _price = 100;
        _clock.UtcNow += BotRunner.RetryDelay;
        await runner.TickAsync();
        bot.Problem.Should().BeNull();
        bot.HasDecided.Should().BeTrue();
        Kinds(bot).Should().NotContain(BotJournalKind.Gap, "no candle was missed");

        // The exchange is far behind with its candles.
        _delay = TimeSpan.FromHours(2);
        _clock.UtcNow = candles[54].OpenTime.AddSeconds(3);
        await runner.TickAsync();
        bot.Problem.Should().Contain("has not published");
        bot.LastCandleUtc.Should().Be(candles[50].OpenTime);
    }

    [TestMethod]
    public async Task CoinWithTooFewCandlesIsWaitedFor()
    {
        _candles[Symbol] = PredictionDatasetTest.RandomCandles(100, 2).Take(30).ToList();
        _price = 100;
        _clock.UtcNow = _candles[Symbol][5].OpenTime.AddMinutes(30);
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("sma", ("period", "10")));

        for (var i = 5; i < 10; i++)
        {
            await CloseAsync(runner, i);
            bot.HasDecided.Should().BeFalse();
            bot.Problem.Should().Contain("needs 11 candles").And.Contain($"only {i + 1}");
        }

        await CloseAsync(runner, 10);
        bot.HasDecided.Should().BeTrue();
        bot.Problem.Should().BeNull();
        Kinds(bot).Should().NotContain(BotJournalKind.Gap);
    }

    [TestMethod]
    public async Task WhatHappenedDuringAPauseIsRecordedAndNotMadeUpFor()
    {
        // Rising, then falling, then rising: the bot holds, and would have sold and bought again.
        var closes = Enumerable.Range(0, 100).Select(x => (double?)(x < 40 ? 100 + x : x < 60 ? 180 - x : 60 + x));
        _candles[Symbol] = BacktesterTest.Candles(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), 3600,
            closes.ToArray());
        _clock.UtcNow = _candles[Symbol][20].OpenTime.AddMinutes(30);
        _price = 119;
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("sma", ("period", "5")));
        await CloseAsync(runner, 20);
        bot.Slots.Should().ContainSingle().Which.InCoin.Should().BeTrue();

        runner.Pause(bot);
        bot.Status.Should().Be(BotRunStatus.Paused);

        for (var i = 21; i < 80; i++)
            await CloseAsync(runner, i);

        bot.Simulator.Trades.Should().ContainSingle("a paused bot does nothing");
        runner.Resume(bot).Should().BeNull();
        await runner.TickAsync();

        // The price is above its average again: the bot goes on holding, whatever happened in between.
        bot.Simulator.Trades.Should().ContainSingle();
        bot.LastCandleUtc.Should().Be(_candles[Symbol][79].OpenTime);
        Kinds(bot).Should().Equal(BotJournalKind.Started, BotJournalKind.Bought, BotJournalKind.Paused,
            BotJournalKind.Resumed, BotJournalKind.Gap);
        bot.Journal[^1].Text.Should().Contain("58 candles").And.Contain("not made up");

        // Interrupted during the fall, the bot is brought to the state the rule asks for now, at the price of now.
        runner.Pause(bot);
        _candles[Symbol].AddRange(BacktesterTest.Candles(_candles[Symbol][^1].OpenTime.AddHours(1), 3600,
            Enumerable.Range(0, 20).Select(x => (double?)(150 - x)).ToArray()));
        await CloseAsync(runner, 110);
        runner.Resume(bot);
        await runner.TickAsync();
        bot.Simulator.Trades.Should().HaveCount(2);
        bot.Simulator.Trades[^1].Side.Should().Be(TradeSide.Sell);
        bot.Simulator.Trades[^1].Price.Should().Be(140);
        CheckBooks(bot);
    }

    [TestMethod]
    public async Task ShortPauseWithinACandleIsNoGap()
    {
        var candles = PredictionDatasetTest.RandomCandles(100, 2);
        _candles[Symbol] = candles;
        _price = 100;
        _clock.UtcNow = candles[50].OpenTime.AddMinutes(30);
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("sma", ("period", "10")));
        await CloseAsync(runner, 50);

        runner.Pause(bot);
        _clock.UtcNow += TimeSpan.FromMinutes(20);
        runner.Resume(bot);
        await CloseAsync(runner, 51);
        Kinds(bot).Should().NotContain(BotJournalKind.Gap);
        bot.LastCandleUtc.Should().Be(candles[51].OpenTime);
    }

    [TestMethod]
    public async Task GridTradesWhenThePriceReachesItsLevels()
    {
        _price = 102;
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("grid", ("units", "price"), ("lower", "90"), ("upper", "110"),
            ("grids", "4")), 1_000m);
        bot.HasDecided.Should().BeFalse();

        async Task ShowAsync(double price)
        {
            _price = price;
            _clock.UtcNow += TimeSpan.FromSeconds(5);
            await runner.TickAsync();
        }

        // The example of the design: the part whose grid lies above the price buys at once.
        await ShowAsync(102);
        bot.Slots.Select(x => x.InCoin).Should().Equal(false, false, false, true);
        bot.Slots.Take(3).Should().OnlyContain(x => x.Money == 250);

        // A level is traded at the price of the moment, which is never better than what was seen.
        await ShowAsync(100.01);
        bot.Simulator.Trades.Should().HaveCount(1);
        await ShowAsync(99.8);
        bot.Simulator.Trades.Should().HaveCount(2);
        bot.Simulator.Trades[^1].Price.Should().Be(99.8m);
        await ShowAsync(94);
        bot.Slots.Select(x => x.InCoin).Should().Equal(false, true, true, true);
        await ShowAsync(106);
        bot.Slots.Select(x => x.InCoin).Should().Equal(false, false, false, true);
        bot.Simulator.Trades.Should().HaveCount(5);
        CheckBooks(bot);

        // The gain of a round trip stays in its slot.
        bot.Slots[1].Money.Should().BeApproximately(250m / 94 * 106 * 0.999m * 0.999m, 1e-5m);
        bot.Slots[0].Money.Should().Be(250);
        bot.Return.Should().BeApproximately(bot.Value!.Value / 1000 - 1, 1e-12m);
        bot.Journal[^1].Text.Should().Contain("Step 3").And.Contain("sell level 105");
        _requests.Should().Be(0, "a grid needs no candles");
    }

    [TestMethod]
    public async Task JournalShowsThePriceOfAGridWithAllItsDigits()
    {
        _price = 104321.74;
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("grid", ("units", "price"), ("lower", "104321.55"),
            ("upper", "104321.95"), ("grids", "2")));

        foreach (var price in new[] { 104321.74, 104321.96 })
        {
            _price = price;
            _clock.UtcNow += TimeSpan.FromSeconds(5);
            await runner.TickAsync();
        }

        var texts = bot.Journal.Select(x => x.Text).ToArray();
        texts.Should().Contain(x => x.Contains("the price is 104321.74, the buy level 104321.75"));
        texts.Should().Contain(x => x.Contains("the price is 104321.96, the sell level 104321.95"));
    }

    [TestMethod]
    public async Task GridInPercentKeepsItsLevelsOverARestart()
    {
        _price = 200;
        var runner = CreateRunner();
        await StartAsync(runner, Define("grid", ("lower", "-10"), ("upper", "10"), ("grids", "2")));
        await runner.TickAsync();
        runner.Shutdown();

        _price = 185;
        _clock.UtcNow += TimeSpan.FromMinutes(1);
        runner = CreateRunner();
        await runner.TickAsync();
        runner.Bots[0].Slots.Select(x => x.InCoin).Should().Equal([false, true], "the levels are 180, 200 and 220");

        _price = 179;
        await runner.TickAsync();
        runner.Bots[0].Slots.Select(x => x.InCoin).Should().Equal(true, true);
        runner.Bots[0].Simulator.Trades.Select(x => x.Price).Should().Equal(185, 179);
    }

    [TestMethod]
    public async Task PriceThatStandsStillAtALevelIsTradedOnce()
    {
        _price = 105;
        var runner = CreateRunner();
        // Buys at 110 or more and sells at 110 or less.
        var bot = await StartAsync(runner, Define("custom", ("indicator", "price"), ("units", "price"),
            ("first", "110")));
        await runner.TickAsync();
        _price = 110;

        for (var i = 0; i < 10; i++)
        {
            _clock.UtcNow += TimeSpan.FromSeconds(5);
            await runner.TickAsync();
        }

        bot.Simulator.Trades.Should().ContainSingle();
    }

    [TestMethod]
    public async Task GridRecordsThatItWasNotFollowingThePrice()
    {
        _price = 100;
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("grid"));
        await runner.TickAsync();

        // A price that is late by less than the tolerance is no gap.
        _price = null;
        _clock.UtcNow += TimeSpan.FromSeconds(60);
        await runner.TickAsync();
        bot.Problem.Should().Contain("no price");
        _price = 100.5;
        await runner.TickAsync();
        bot.Problem.Should().BeNull();
        Kinds(bot).Should().NotContain(BotJournalKind.Gap);

        // The application is closed for a day, in which the price falls by several levels.
        runner.Shutdown();
        _clock.UtcNow += TimeSpan.FromDays(1);
        _price = 90;
        runner = CreateRunner();
        bot = runner.Bots[0];
        await runner.TickAsync();

        Kinds(bot).Should().Contain(BotJournalKind.Gap);
        bot.Journal.First(x => x.Kind == BotJournalKind.Gap).Text.Should().Contain("2026-05-01 00:01");
        // What the levels ask for now is bought at the price of now.
        bot.Simulator.Trades.Should().NotBeEmpty().And.OnlyContain(x => x.Price == 90 || x.Price == 100);
        CheckBooks(bot);
        // The gap is recorded once.
        _clock.UtcNow += TimeSpan.FromSeconds(5);
        await runner.TickAsync();
        Kinds(bot).Count(x => x == BotJournalKind.Gap).Should().Be(1);
    }

    [TestMethod]
    public async Task RefusedOrderIsRecordedOnceAndTriedAgain()
    {
        // A coin so expensive that the money buys less than the smallest amount.
        _price = 1e13;
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("hold"), 10m);

        for (var i = 0; i < 5; i++)
        {
            _price += 1e9;
            _clock.UtcNow += TimeSpan.FromSeconds(5);
            await runner.TickAsync();
        }

        bot.Slots[0].InCoin.Should().BeFalse();
        Kinds(bot).Count(x => x == BotJournalKind.Refused).Should().Be(1);
        bot.Journal[^1].Text.Should().Contain("too small");

        _price = 100;
        await runner.TickAsync();
        bot.Slots[0].InCoin.Should().BeTrue();
        bot.Slots[0].Coins.Should().Be(0.0999m);
        CheckBooks(bot);
    }

    [TestMethod]
    public async Task BotThatIsPausedOrRemovedWhileItWaitsForTheExchangeDoesNotTrade()
    {
        _price = 100;
        var runner = CreateRunner();
        var paused = await StartAsync(runner, Define("hold"));
        var deleted = await StartAsync(runner, Define("hold"));

        var gate = new TaskCompletionSource();
        _priceGate = gate.Task;
        _priceRequests = 0;
        var tick = runner.TickAsync();
        // A second tick leaves the bots that are waiting alone.
        runner.TickAsync().IsCompleted.Should().BeTrue();
        runner.Pause(paused);
        runner.Delete(deleted).Should().BeNull();
        gate.SetResult();
        await tick;

        paused.HasDecided.Should().BeFalse();
        deleted.HasDecided.Should().BeFalse();
        paused.Simulator.Trades.Should().BeEmpty();
        Store.Load().States.Should().ContainSingle().Which.Id.Should().Be(paused.Id);
        // The bots of a coin share the request for its price.
        _priceRequests.Should().Be(1);
    }

    [TestMethod]
    public async Task BotThatIsStoppedWhileItWaitsForTheExchangeDoesNotTradeAnyMore()
    {
        _price = 100;
        var runner = CreateRunner();
        var empty = await StartAsync(runner, Define("hold"));
        var gate = new TaskCompletionSource();
        _priceGate = gate.Task;
        var tick = runner.TickAsync();

        // The bot holds nothing: it is stopped at once, and does not buy when the price arrives.
        var stop = runner.StopAsync(empty, sell: false);
        stop.IsCompleted.Should().BeTrue();
        empty.Status.Should().Be(BotRunStatus.Stopped);
        gate.SetResult();
        await tick;
        empty.Simulator.Trades.Should().BeEmpty();
        Kinds(empty).Should().Equal(BotJournalKind.Started, BotJournalKind.Stopped);
        empty.HoldingReturn.Should().BeApproximately(-0.001m, 1e-12m);

        // A grid with a part of its money in the coin, at a price that asks for more.
        _priceGate = null;
        var grid = await StartAsync(runner, Define("grid", ("units", "price"), ("lower", "80"), ("upper", "120"),
            ("grids", "4")));
        await runner.TickAsync();
        grid.Slots.Count(x => x.InCoin).Should().Be(1);
        gate = new TaskCompletionSource();
        _priceGate = gate.Task;
        _price = 85;
        tick = runner.TickAsync();
        stop = runner.StopAsync(grid, sell: true);
        gate.SetResult();
        await tick;
        (await stop).Should().BeNull();
        grid.Simulator.Trades.Select(x => x.Side).Should().Equal(TradeSide.Buy, TradeSide.Sell);
        CheckBooks(grid);

        // A bot that could not be stopped goes on.
        _priceGate = null;
        _price = 100;
        var other = await StartAsync(runner, Define("grid"));
        await runner.TickAsync();
        _price = null;
        (await runner.StopAsync(other, sell: true)).Should().Contain("no price");
        _price = 70;
        await runner.TickAsync();
        other.Slots.Should().OnlyContain(x => x.InCoin);
    }

    [TestMethod]
    public async Task HaltOfARealExchangeIsNoGapOfTheBot()
    {
        // The exchange delivers nothing at all until the trading goes on, and then the empty candles at once.
        var begin = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var exchange = new FakeKLineExchange(begin, begin);

        for (var i = 300; i < 500; i++)
            exchange.Downtime.Add(begin.AddHours(i));

        var client = new StubToolClient([])
        {
            CacheHistoryHandler = (symbol, granularity, from, cache, _, token) =>
            {
                exchange.Now = _clock.UtcNow;
                return BAnalyzerCore.ExchangeClient<ClientBinance>.CacheHistoryAsync(exchange, symbol, granularity,
                    from, _clock.UtcNow, cache, null, token);
            },
            PriceHandler = symbol => Task.FromResult<IPriceData>(new PriceData(100, symbol, _clock.UtcNow)),
        };

        _clock.UtcNow = begin.AddHours(280).AddMinutes(20);
        var runner = new BotRunner(_ => client, new HistoryStore(Path.Combine(_folder, "Cache")), Store, null, _clock);
        var bot = await StartAsync(runner, Define("sma", ("period", "10")));

        async Task CloseHourAsync(int index)
        {
            _clock.UtcNow = begin.AddHours(index + 1).AddSeconds(3);
            await runner.TickAsync();

            // No candle follows the last one before the halt, so it takes a while until that one is final.
            if (index == 299)
            {
                _clock.UtcNow += BotRunner.FinalDelay + BotRunner.RetryDelay;
                await runner.TickAsync();
                bot.LastCandleUtc.Should().Be(begin.AddHours(299));
            }
        }

        for (var i = 280; i < 520; i++)
        {
            await CloseHourAsync(i);

            if (i is >= 300 and < 499)
                bot.Problem.Should().Contain("has not published");
            else
                bot.Problem.Should().BeNull($"candle {i}");
        }

        bot.LastCandleUtc.Should().Be(begin.AddHours(519));
        Kinds(bot).Should().NotContain(BotJournalKind.Gap);

        // What the bot really misses is counted, also beyond what it loads to decide.
        await CloseHourAsync(619);
        bot.Journal[^1].Text.Should().Contain("99 candles");
    }

    [TestMethod]
    public async Task CandlesWithoutTradingAreNotCountedAsMissedWhereverTheyAre()
    {
        var candles = PredictionDatasetTest.RandomCandles(300, 6);

        for (var i = 150; i < 210; i++)
            candles[i] = KLine.Invalid(candles[i].OpenTime, candles[i].CloseTime);

        _candles[Symbol] = candles;
        _price = 100;
        _clock.UtcNow = candles[139].OpenTime.AddMinutes(20);
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("sma", ("period", "10")));
        await CloseAsync(runner, 139);
        await CloseAsync(runner, 230);

        // 140 to 149 and 210 to 229.
        bot.Journal.Single(x => x.Kind == BotJournalKind.Gap).Text.Should().Contain("30 candles");
    }

    [TestMethod]
    public async Task ClockThatIsBehindForAWhileMakesNoGap()
    {
        var candles = PredictionDatasetTest.RandomCandles(200, 6);
        _candles[Symbol] = candles;
        _price = 100;
        _clock.UtcNow = candles[100].OpenTime.AddMinutes(20);
        var runner = CreateRunner();
        await StartAsync(runner, Define("sma", ("period", "10")));

        for (var i = 100; i < 106; i++)
            await CloseAsync(runner, i);

        runner.Shutdown();
        runner = CreateRunner();
        var bot = runner.Bots[0];
        _clock.UtcNow = candles[103].OpenTime.AddMinutes(20);
        await runner.TickAsync();
        bot.LastCandleUtc.Should().Be(candles[105].OpenTime);
        await CloseAsync(runner, 106);
        bot.LastCandleUtc.Should().Be(candles[106].OpenTime);
        Kinds(bot).Should().NotContain(BotJournalKind.Gap);
    }

    [TestMethod]
    public async Task BotOnCandlesThatIsPausedOrRemovedWhileItWaitsDoesNotTrade()
    {
        var closes = Enumerable.Range(0, 60).Select(x => (double?)(100 + x)).ToArray();
        _candles[Symbol] = BacktesterTest.Candles(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), 3600, closes);
        _clock.UtcNow = _candles[Symbol][30].OpenTime.AddMinutes(30);
        _price = 130;
        var runner = CreateRunner();
        var paused = await StartAsync(runner, Define("sma", ("period", "5")));
        var deleted = await StartAsync(runner, Define("sma", ("period", "5")));
        var untouched = await StartAsync(runner, Define("sma", ("period", "5")));

        var gate = new TaskCompletionSource();
        _priceGate = gate.Task;
        _priceRequests = 0;
        var tick = CloseAsync(runner, 30);

        // Until the bots have their candles and wait for the price.
        for (var i = 0; i < 500 && _priceRequests == 0; i++)
            await Task.Delay(10);

        _priceRequests.Should().BeGreaterThan(0);
        runner.Pause(paused);
        runner.Delete(deleted).Should().BeNull();
        gate.SetResult();
        await tick;

        untouched.Simulator.Trades.Should().ContainSingle();
        paused.Simulator.Trades.Should().BeEmpty();
        paused.HasDecided.Should().BeFalse();
        deleted.Simulator.Trades.Should().BeEmpty();
        Store.Load().States.Select(x => x.Id).Should().BeEquivalentTo(paused.Id, untouched.Id);
    }

    [TestMethod]
    public async Task TwoBotsThatAreStartedAtOnceDoNotExceedTheLimit()
    {
        _price = 100;
        var runner = CreateRunner();

        for (var i = 0; i < BotRunner.MaxRunning - 1; i++)
            await StartAsync(runner, Define("hold"));

        var gate = new TaskCompletionSource();
        _priceGate = gate.Task;
        var one = runner.StartAsync(Request(Define("hold")));
        gate.SetResult();
        (await one).Problem.Should().BeNull();

        // Asked for before the last place was taken, answered after.
        runner.Pause(runner.Bots[0]);
        gate = new TaskCompletionSource();
        _priceGate = gate.Task;
        var late = runner.StartAsync(Request(Define("hold")));
        runner.Resume(runner.Bots[0]).Should().BeNull();
        gate.SetResult();
        (await late).Problem.Should().Contain("No more than 10");
        runner.RunningCount.Should().Be(BotRunner.MaxRunning);
    }

    [TestMethod]
    public async Task MoneyThatCanNotBeDividedEvenlyIsNotLost()
    {
        _price = 100;
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("grid", ("grids", "7")), 1000.00000001m);
        await runner.TickAsync();
        bot.Slots.Should().HaveCount(7);
        CheckBooks(bot);

        foreach (var price in new[] { 93.0, 87, 101, 111, 79, 125 })
        {
            _price = price;
            _clock.UtcNow += TimeSpan.FromSeconds(5);
            await runner.TickAsync();
            CheckBooks(bot);
        }

        bot.Simulator.Trades.Should().HaveCountGreaterThan(10);
        runner.Shutdown();
        var loaded = Store.Load();
        loaded.Problems.Should().BeEmpty();
        loaded.States.Should().ContainSingle();
    }

    [TestMethod]
    public async Task RefusalThatWasOverIsRecordedWhenItComesAgain()
    {
        _price = 100;
        var runner = CreateRunner();
        // Buys above a price at which its money is less than the smallest amount of the coin.
        var bot = await StartAsync(runner, Define("custom", ("indicator", "price"), ("units", "price"),
            ("first", "1000000000")), 10m);

        foreach (var price in new[] { 100, 1e13, 1.1e13, 100, 1e13 })
        {
            _price = price;
            _clock.UtcNow += TimeSpan.FromSeconds(5);
            await runner.TickAsync();
        }

        Kinds(bot).Count(x => x == BotJournalKind.Refused).Should().Be(2);
        bot.LastPrice.Should().Be(1e13m);
    }

    [TestMethod]
    public async Task StoppedBotHasSoldOrKeepsWhatItHolds()
    {
        _price = 100;
        var runner = CreateRunner();
        var sold = await StartAsync(runner, Define("hold"));
        var kept = await StartAsync(runner, Define("hold"));
        await runner.TickAsync();

        _price = null;
        (await runner.StopAsync(sold, sell: true)).Should().Contain("no price");
        sold.Status.Should().Be(BotRunStatus.Running);

        _price = 120;
        (await runner.StopAsync(sold, sell: true)).Should().BeNull();
        (await runner.StopAsync(kept, sell: false)).Should().BeNull();

        sold.Status.Should().Be(BotRunStatus.Stopped);
        sold.Simulator.GetBalance("BTC").Should().Be(0);
        sold.Value.Should().BeApproximately(10_000 * 1.2m * 0.999m * 0.999m, 1e-4m);
        sold.Return.Should().BeApproximately(1.2m * 0.999m * 0.999m - 1, 1e-8m);
        sold.HoldingReturn.Should().BeApproximately(1.2m * 0.999m - 1, 1e-8m);
        kept.Simulator.GetBalance("BTC").Should().BeGreaterThan(0);
        CheckBooks(sold);
        CheckBooks(kept);

        // A stopped bot does nothing any more, but what it kept is still valued.
        _price = 50;
        _clock.UtcNow += TimeSpan.FromMinutes(1);
        await runner.TickAsync();
        kept.Simulator.Trades.Should().ContainSingle();
        await runner.RefreshPricesAsync();
        // The result of the one is final, and so is what it is compared with; the other goes on with the price.
        sold.HoldingReturn.Should().BeApproximately(1.2m * 0.999m - 1, 1e-8m);
        kept.HoldingReturn.Should().BeApproximately(0.5m * 0.999m - 1, 1e-8m);
        kept.Value.Should().BeApproximately(10_000 * 0.5m * 0.999m, 1e-4m);
        sold.Value.Should().BeApproximately(10_000 * 1.2m * 0.999m * 0.999m, 1e-4m);
        (await runner.StopAsync(kept, sell: true)).Should().Contain("already");

        var loaded = Store.Load().States;
        loaded.Should().HaveCount(2).And.OnlyContain(x => x.Status == BotRunStatus.Stopped);
        var resume = () => runner.Resume(kept);
        resume.Should().Throw<InvalidOperationException>();
    }

    [TestMethod]
    public async Task RequestsThatMakeNoBotAreRefused()
    {
        _price = 100;
        var runner = CreateRunner();
        var valid = Request(Define("hold"));

        async Task<string> TryAsync(BotStartRequest request)
        {
            var (bot, problem) = await runner.StartAsync(request);
            (bot == null).Should().Be(problem != null);
            return problem;
        }

        (await TryAsync(valid with { Symbol = "ETHBTC" })).Should().Contain("against USDT");
        (await TryAsync(valid with { Exchange = "Nowhere" })).Should().Contain("not available");
        (await TryAsync(valid with { Capital = 9.99m })).Should().Contain("capital");
        (await TryAsync(valid with { Capital = 2_000_000_000m })).Should().Contain("capital");
        (await TryAsync(valid with { FeeRate = 0.11m })).Should().Contain("fee");
        (await TryAsync(valid with { FeeRate = -0.01m })).Should().Contain("fee");
        (await TryAsync(valid with { Granularity = new TimeGranularity("1w", 7 * 86400) })).Should().Contain("day");
        (await TryAsync(valid with { Definition = new BotDefinition { PresetId = "x" } }))
            .Should().Contain("not known");
        (await TryAsync(valid with { Definition = Define("sma", ("period", "1")) })).Should().Contain("2 to 500");
        // More decimals than an amount can have.
        (await TryAsync(valid with { Capital = 10.123456789m })).Should().Contain("decimal places");
        _price = null;
        (await TryAsync(valid)).Should().Contain("no price");
        runner.Bots.Should().BeEmpty();
        Store.Load().States.Should().BeEmpty();

        _price = 100;

        for (var i = 0; i < BotRunner.MaxRunning; i++)
            (await TryAsync(valid)).Should().BeNull();

        (await TryAsync(valid)).Should().Contain("No more than 10");
        runner.RunningCount.Should().Be(10);
        var bot = runner.Bots[3];
        runner.Pause(bot);
        (await TryAsync(valid)).Should().BeNull();
        runner.Resume(bot).Should().Contain("No more than 10");
        bot.Status.Should().Be(BotRunStatus.Paused);
    }

    /// <summary>
    /// A storage that can be made to fail.
    /// </summary>
    private sealed class FailingStore(IRunningBotStore inner) : IRunningBotStore
    {
        public bool IsFailing { get; set; }
        public int Saves { get; private set; }
        public RunningBotsLoadResult Load() => inner.Load();
        public void Delete(string id) => (IsFailing ? throw new IOException("read-only") : inner).Delete(id);

        public void Save(RunningBotState state)
        {
            if (IsFailing)
                throw new IOException("the disk is full");

            Saves++;
            inner.Save(state);
        }
    }

    [TestMethod]
    public async Task BotThatCouldNotBeSavedIsSavedLater()
    {
        _price = 100;
        var store = new FailingStore(Store);
        var runner = CreateRunner(store);
        var bot = await StartAsync(runner, Define("hold"));
        store.Saves.Should().Be(1);

        store.IsFailing = true;
        await runner.TickAsync();
        bot.SaveError.Should().Contain("disk is full");
        bot.Simulator.Trades.Should().ContainSingle();
        runner.Delete(bot).Should().Contain("could not be deleted");
        runner.Bots.Should().ContainSingle();

        store.IsFailing = false;
        _clock.UtcNow += TimeSpan.FromSeconds(5);
        await runner.TickAsync();
        bot.SaveError.Should().BeNull();
        Store.Load().States[0].Account.Trades.Should().ContainSingle();

        // A bot that only watches the price is saved now and then, not with every price.
        var saves = store.Saves;

        for (var i = 0; i < 70; i++)
        {
            _price += 0.01;
            _clock.UtcNow += TimeSpan.FromSeconds(5);
            await runner.TickAsync();
        }

        (store.Saves - saves).Should().Be(1);
    }

    [TestMethod]
    public async Task FilesThatAreNoBotsAreReportedAndLeftAlone()
    {
        _price = 100;
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("grid"));
        await runner.TickAsync();
        runner.Shutdown();
        var store = Store;
        var good = File.ReadAllText(store.GetFilePath(bot.Id));

        File.WriteAllText(Path.Combine(store.Folder, "broken.xml"), "<no");
        File.WriteAllText(Path.Combine(store.Folder, "copy.xml"), good);
        File.WriteAllText(Path.Combine(store.Folder, "newer.xml"),
            good.Replace(bot.Id, "newer").Replace("<Version>1</Version>", "<Version>9</Version>"));
        var money = bot.Slots[0].Money.ToString(System.Globalization.CultureInfo.InvariantCulture);
        File.WriteAllText(Path.Combine(store.Folder, "changed.xml"), good.Replace(bot.Id, "changed")
            .Replace($"<Money>{money}</Money>", "<Money>12345</Money>"));

        var loaded = store.Load();
        loaded.States.Should().ContainSingle().Which.Id.Should().Be(bot.Id);
        loaded.Problems.Should().HaveCount(4);
        loaded.Problems.Should().ContainSingle(x => x.Contains("newer.xml") && x.Contains("newer version"));
        loaded.Problems.Should().ContainSingle(x => x.Contains("copy.xml") && x.Contains("renamed or copied"));
        loaded.Problems.Should().ContainSingle(x => x.Contains("changed.xml") && x.Contains("does not add up"));

        runner = CreateRunner();
        runner.LoadProblems.Should().HaveCount(4);
        runner.Delete(runner.Bots[0]).Should().BeNull();
        runner.Shutdown();
        Directory.GetFiles(store.Folder).Select(Path.GetFileName).Should()
            .BeEquivalentTo("broken.xml", "copy.xml", "newer.xml", "changed.xml");
        new RunningBotFileStore(Path.Combine(_folder, "nothing")).Load().States.Should().BeEmpty();
    }

    [TestMethod]
    public async Task StateSurvivesItsWayThroughTheFile()
    {
        _price = 100;
        var runner = CreateRunner();
        var bot = await StartAsync(runner, Define("grid"));
        await runner.TickAsync();
        runner.Pause(bot);

        var before = bot.Snapshot();
        var after = Store.Load().States.Should().ContainSingle().Subject;
        after.Should().BeEquivalentTo(before);
        after.CreatedUtc.Kind.Should().Be(DateTimeKind.Utc);
        new RunningBot(after).Snapshot().Should().BeEquivalentTo(before);
    }

    [TestMethod]
    public void JournalIsKeptWithinItsLimit()
    {
        var bot = RunningBot.Create(Define("hold"), Exchange, Symbol, Hourly, 100, 0, 5, _clock.UtcNow);

        for (var i = 0; i < RunningBot.MaxJournalLength + 10; i++)
            bot.RecordGap($"gap {i}", _clock.UtcNow);

        bot.Journal.Should().HaveCount(RunningBot.MaxJournalLength);
        bot.Journal[^1].Text.Should().Be($"gap {RunningBot.MaxJournalLength + 9}");
        bot.Journal[0].Text.Should().Be("gap 10");
    }

    [TestMethod]
    public void LadderGoesOnFromAStoredState()
    {
        var setup = GridPreset.CreateSetup(-10, 10, 2, true, false);
        var bot = new LadderBot(setup, 200, [true, false]);
        bot.IsStarted.Should().BeTrue();
        bot.StartPrice.Should().Be(200);
        bot.IsInCoin(0).Should().BeTrue();
        bot.IsInCoin(1).Should().BeFalse();
        bot.GetBuyLevel(0).Should().BeApproximately(180, 1e-9);
        bot.GetSellLevel(1).Should().BeApproximately(220, 1e-9);

        var wrongCount = () => new LadderBot(setup, 200, [true]);
        wrongCount.Should().Throw<ArgumentException>();
        var wrongPrice = () => new LadderBot(setup, 0, [true, false]);
        wrongPrice.Should().Throw<ArgumentOutOfRangeException>();
    }
}
