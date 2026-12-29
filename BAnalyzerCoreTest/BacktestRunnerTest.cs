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
using BAnalyzerCore.Cache;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="BacktestRunner"/>.
/// </summary>
[TestClass]
public class BacktestRunnerTest
{
    /// <summary>
    /// Name of the exchange of the test histories.
    /// </summary>
    private const string Exchange = "Binance";

    /// <summary>
    /// The size of the candles of the test histories.
    /// </summary>
    private static readonly TimeGranularity Hourly = new("1h", 3600);

    /// <summary>
    /// The settings of the test backtests.
    /// </summary>
    private static readonly BacktestOptions Options = new(FeeRate: 0.001);

    /// <summary>
    /// Folder of the test files.
    /// </summary>
    private string _folder;

    /// <summary>
    /// What the fake exchange has, by symbol.
    /// </summary>
    private readonly Dictionary<string, List<KLine>> _listed = new();

    /// <summary>
    /// "True" while the fake exchange can't be reached.
    /// </summary>
    private bool _isDown;

    /// <summary>
    /// The symbols the history was requested for.
    /// </summary>
    private readonly List<string> _requested = new();

    /// <summary>
    /// The moments the history was requested from.
    /// </summary>
    private readonly List<DateTime> _requestedFrom = new();

    [TestInitialize]
    public void Initialize() =>
        _folder = Path.Combine(Path.GetTempPath(), "BAnalyzerBacktestTest-" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// Returns an exchange that puts the listed candles into the storage when asked to bring a history up to date.
    /// </summary>
    private StubToolClient CreateClient() => new([])
    {
        CacheHistoryHandler = (symbol, granularity, from, cache, _, _) =>
        {
            _requested.Add(symbol);
            _requestedFrom.Add(from);

            if (_isDown)
                return Task.FromResult(false);

            var grid = cache.GetAssetViewThreadSafe(symbol).GetGridThreadSafe(granularity);

            if (grid.Blocks.Count == 0 && _listed.TryGetValue(symbol, out var candles))
                grid.AppendThreadSafe(candles);

            return Task.FromResult(true);
        },
    };

    /// <summary>
    /// Returns the storage of the test histories.
    /// </summary>
    private HistoryStore CreateStore() => new(Path.Combine(_folder, "Cache"));

    /// <summary>
    /// Makes the given backtest right after the last listed candle of its symbol has closed.
    /// </summary>
    private Task<BacktestOutcome> RunAsync(BacktestRequest request, HistoryStore store = null) =>
        BacktestRunner.RunAsync(store ?? CreateStore(), CreateClient(), request,
            new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc), null, CancellationToken.None);

    [TestMethod]
    public async Task ReplaysTheStandardStrategiesOverTheRequestedPeriod()
    {
        var candles = PredictionDatasetTest.RandomCandles(300);
        _listed["BTCUSDT"] = candles;
        var (from, to) = (candles[100].OpenTime, candles[250].OpenTime);
        var messages = new List<string>();
        var progress = new SynchronousProgress(messages.Add);

        var outcome = await BacktestRunner.RunAsync(CreateStore(), CreateClient(),
            new BacktestRequest(Exchange, " btcusdt ", Hourly, from, to, Options),
            new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc), progress, CancellationToken.None);

        outcome.Problem.Should().BeNull();
        outcome.Warning.Should().BeNull();
        outcome.Report.Begin.Should().Be(from);
        outcome.Report.End.Should().Be(candles[249].CloseTime);
        outcome.Report.CandleCount.Should().Be(150);
        outcome.Report.Strategies.Select(x => x.Name).Should().Equal(
            BacktestStrategies.CreateStandard().Select(x => x.Name));
        outcome.Report.Strategies.Should().OnlyContain(x => x.IsAvailable);

        // Bought at the close of the candle before the period, valued at the last close of the period.
        var expected = 0.999 * candles[249].ClosePrice / candles[99].ClosePrice - 1;
        outcome.Report.Strategies[0].Total.TotalReturn.Should().BeApproximately(expected, 1e-12);
        _requested.Should().Equal("BTCUSDT");
        messages.Should().HaveCount(2);
    }

    /// <summary>
    /// Reports the progress on the thread that makes it.
    /// </summary>
    private sealed class SynchronousProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    [TestMethod]
    public async Task EveryStrategyHasEnoughHistoryToDecideBeforeThePeriod()
    {
        var candles = PredictionDatasetTest.RandomCandles(300);
        _listed["BTCUSDT"] = candles;
        var closes = candles.Select(x => x.ClosePrice).ToArray();

        var outcome = await RunAsync(new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[100].OpenTime,
            candles[250].OpenTime, new BacktestOptions(FeeRate: 0)));

        // The crossover decides after the candle before the period as it would on the whole history.
        var crossover = new CrossoverStrategy();
        var decisions = crossover.Decide(closes);
        var expected = 1.0;

        for (var i = 100; i < 250; i++)
            if (decisions[i - 1])
                expected *= closes[i] / closes[i - 1];

        var result = outcome.Report.Strategies.Single(x => x.Name == crossover.Name);
        result.Total.TotalReturn.Should().BeApproximately(expected - 1, 1e-12);
    }

    [TestMethod]
    public async Task HistoryBeforeThePeriodIsLongEnoughForTheSlowestStrategy()
    {
        var candles = PredictionDatasetTest.RandomCandles(900);
        _listed["BTCUSDT"] = candles;
        var closes = candles.Select(x => x.ClosePrice).ToArray();
        var store = CreateStore();

        var outcome = await RunAsync(new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[500].OpenTime,
            candles[800].OpenTime, new BacktestOptions(FeeRate: 0)), store);

        // The MACD needs the longest history of all; with it, it decides as it would on the whole history.
        var macd = new MacdStrategy();
        var decisions = macd.Decide(closes);
        var expected = 1.0;

        for (var i = 500; i < 800; i++)
            if (decisions[i - 1])
                expected *= closes[i] / closes[i - 1];

        var result = outcome.Report.Strategies.Single(x => x.Name == macd.Name);
        result.Total.TotalReturn.Should().BeApproximately(expected - 1, 1e-12);
        result.Trades.Should().BeGreaterThan(5);

        // That many candles before the period, and not one more, were asked from the storage.
        var slowest = BacktestStrategies.CreateStandard().Max(x => x.WarmUp);
        slowest.Should().Be(macd.WarmUp);
        _requestedFrom.Should().Equal(candles[500 - slowest - 1].OpenTime);
    }

    [TestMethod]
    public async Task CandleThatIsStillFormingIsLeftOut()
    {
        var candles = PredictionDatasetTest.RandomCandles(300);
        _listed["BTCUSDT"] = candles;
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[100].OpenTime,
            candles[299].OpenTime.AddDays(1), Options);

        // The last candle has been open for half an hour.
        var outcome = await BacktestRunner.RunAsync(CreateStore(), CreateClient(), request,
            candles[299].OpenTime.AddMinutes(30), null, CancellationToken.None);

        outcome.Problem.Should().BeNull();
        outcome.Report.End.Should().Be(candles[298].CloseTime);
        outcome.Report.CandleCount.Should().Be(199);
    }

    [TestMethod]
    public async Task LastStoredCandleIsNotTrustedWhenTheHistoryCouldNotBeUpdated()
    {
        var candles = PredictionDatasetTest.RandomCandles(300);
        _listed["BTCUSDT"] = candles;
        var store = CreateStore();
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[100].OpenTime,
            candles[299].OpenTime.AddDays(1), Options);

        // The history is stored while its last candle is forming; the exchange is down from then on.
        var duringLastCandle = candles[299].OpenTime.AddMinutes(30);
        await BacktestRunner.RunAsync(store, CreateClient(), request, duringLastCandle, null, CancellationToken.None);
        _isDown = true;

        var later = await BacktestRunner.RunAsync(store, CreateClient(), request, duringLastCandle.AddDays(2), null,
            CancellationToken.None);
        var earlierPeriod = await BacktestRunner.RunAsync(store, CreateClient(),
            request with { ToUtc = candles[200].OpenTime }, duringLastCandle.AddDays(2), null, CancellationToken.None);

        // By now the candle looks closed, but what is stored of it is half a candle.
        later.Warning.Should().Contain("up to date");
        later.Report.End.Should().Be(candles[298].CloseTime);
        later.Report.CandleCount.Should().Be(199);

        // A period that ends before the last stored candle loses nothing.
        earlierPeriod.Report.End.Should().Be(candles[199].CloseTime);
        earlierPeriod.Report.CandleCount.Should().Be(100);
    }

    [TestMethod]
    public async Task RequestIsCheckedBeforeAnythingIsDownloaded()
    {
        _listed["BTCUSDT"] = PredictionDatasetTest.RandomCandles(300);
        var candles = _listed["BTCUSDT"];
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[100].OpenTime, candles[250].OpenTime,
            Options);
        var (trained, _, _) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        var path = new PredictorModelStore(Path.Combine(_folder, "Models")).Save(model);

        (await RunAsync(request with { Options = new BacktestOptions(FeeRate: 1) })).Problem.Should().Contain("fee");
        (await RunAsync(request with { Options = new BacktestOptions(FeeRate: -0.1) })).Problem.Should().Contain("fee");
        (await RunAsync(request with { Options = null })).Problem.Should().Contain("fee");
        (await RunAsync(request with { Options = new BacktestOptions(0.001, 0) })).Problem.Should().Contain("month");
        (await RunAsync(request with { ModelPath = path, ModelThreshold = 1 })).Problem
            .Should().Contain("probability");
        (await RunAsync(request with { ModelPath = path, ModelThreshold = double.NaN })).Problem
            .Should().Contain("probability");
        _requested.Should().BeEmpty();

        // A period that begins at the beginning of time is just a period before the history.
        var fromTheBeginning = await RunAsync(request with { FromUtc = DateTime.MinValue.AddHours(1) });
        fromTheBeginning.Problem.Should().BeNull();
        fromTheBeginning.Report.Begin.Should().Be(candles[1].OpenTime);
    }

    [TestMethod]
    public async Task StoredHistoryIsUsedWithAWarningWhenTheExchangeDoesNotAnswer()
    {
        var candles = PredictionDatasetTest.RandomCandles(300);
        _listed["BTCUSDT"] = candles;
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[100].OpenTime, candles[250].OpenTime,
            Options);
        var first = await RunAsync(request);
        _isDown = true;

        var second = await RunAsync(request);
        var withoutHistory = await RunAsync(request with { Symbol = "ETHUSDT" });

        second.Problem.Should().BeNull();
        second.Warning.Should().Contain("BTCUSDT").And.Contain("up to date");
        second.Report.Strategies[0].Total.Should().Be(first.Report.Strategies[0].Total);
        withoutHistory.Report.Should().BeNull();
        withoutHistory.Problem.Should().Contain("no candles of ETHUSDT");
    }

    [TestMethod]
    public async Task PeriodBeforeTheHistoryStartsWithItsSecondCandle()
    {
        var candles = PredictionDatasetTest.RandomCandles(300);
        // The exchange reports a gap before the first candle it has.
        _listed["BTCUSDT"] = candles.Take(3).Select(x => KLine.Invalid(x.OpenTime, x.CloseTime))
            .Concat(candles.Skip(3)).ToList();

        var outcome = await RunAsync(new BacktestRequest(Exchange, "BTCUSDT", Hourly,
            candles[0].OpenTime.AddDays(-30), candles[250].OpenTime, Options));

        outcome.Problem.Should().BeNull();
        outcome.Warning.Should().Contain("begins later");
        outcome.Report.Begin.Should().Be(candles[4].OpenTime);
        outcome.Report.CandleCount.Should().Be(246);
    }

    [TestMethod]
    public async Task UnusableRequestsAreRefused()
    {
        var candles = PredictionDatasetTest.RandomCandles(300);
        _listed["BTCUSDT"] = candles;
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[100].OpenTime, candles[250].OpenTime,
            Options);

        (await RunAsync(request with { Symbol = " " })).Problem.Should().Contain("symbol");
        (await RunAsync(request with { Exchange = null })).Problem.Should().Contain("exchange");
        (await RunAsync(request with { Granularity = new TimeGranularity("1w", 7 * 86400) })).Problem
            .Should().Contain("size");
        (await RunAsync(request with { Granularity = TimeGranularity.Invalid })).Problem.Should().Contain("size");
        (await RunAsync(request with { ToUtc = request.FromUtc })).Problem.Should().Contain("empty");
        var later = candles[299].OpenTime.AddDays(1);
        (await RunAsync(request with { FromUtc = later, ToUtc = later.AddDays(1) })).Problem
            .Should().Contain("no candles");
        _requested.Should().OnlyContain(x => x == "BTCUSDT");
    }

    [TestMethod]
    public async Task CancellationIsNotSwallowed()
    {
        _listed["BTCUSDT"] = PredictionDatasetTest.RandomCandles(300);
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, _listed["BTCUSDT"][100].OpenTime,
            _listed["BTCUSDT"][250].OpenTime, Options);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var action = () => BacktestRunner.RunAsync(CreateStore(), CreateClient(), request, DateTime.UtcNow, null,
            cancellation.Token);

        await action.Should().ThrowAsync<OperationCanceledException>();
    }

    [TestMethod]
    public async Task NetworkIsTestedOnTheCandlesItHasNotSeen()
    {
        var (trained, _, candles) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        var path = new PredictorModelStore(Path.Combine(_folder, "Models")).Save(model);
        _listed["BTCUSDT"] = candles;
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);
        var to = candles[^1].OpenTime.AddHours(1);
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, unseen, to, new BacktestOptions(FeeRate: 0),
            path, 0.5);

        var honest = await RunAsync(request);
        var tooEarly = await RunAsync(request with { FromUtc = unseen.AddHours(-1) });

        unseen.Should().Be(model.Info.Test.Begin).And.BeAfter(model.Info.Validation.End);
        honest.Problem.Should().BeNull();
        honest.Report.Begin.Should().Be(unseen);

        var result = honest.Report.Strategies.Should().HaveCount(6).And.Subject.Last();
        result.Name.Should().Be("RNN (P(up) > 0.50)");
        result.IsAvailable.Should().BeTrue();

        // The position after each candle is the prediction the network makes from the candles up to it.
        var probabilities = model.PredictSeries(candles);
        var first = candles.FindIndex(x => x.OpenTime == unseen);
        var expected = 1.0;

        for (var i = first; i < candles.Count; i++)
            if (probabilities[i - 1] > 0.5)
                expected *= candles[i].ClosePrice / candles[i - 1].ClosePrice;

        result.Total.TotalReturn.Should().BeApproximately(expected - 1, 1e-12);

        // The other strategies are still tested when the network can't be.
        tooEarly.Problem.Should().BeNull();
        tooEarly.Report.Strategies.Take(5).Should().OnlyContain(x => x.IsAvailable);
        tooEarly.Report.Strategies[5].IsAvailable.Should().BeFalse();
        tooEarly.Report.Strategies[5].Problem.Should().Contain("fitted");
    }

    [TestMethod]
    public async Task NetworkWithAnAuxiliaryCoinGetsTheCandlesOfThatCoin()
    {
        var (trained, _, candles, auxiliary) = PredictorModelStoreTest.TrainAuxiliaryModel();
        using var model = trained;
        var path = new PredictorModelStore(Path.Combine(_folder, "Models")).Save(model);
        _listed["SOLUSDT"] = candles;
        _listed["BTCUSDT"] = auxiliary;
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);
        var request = new BacktestRequest(Exchange, "SOLUSDT", Hourly, unseen, candles[^1].OpenTime.AddHours(1),
            new BacktestOptions(FeeRate: 0), path, 0.5);

        var outcome = await RunAsync(request);

        outcome.Problem.Should().BeNull();
        _requested.Should().Equal("SOLUSDT", "BTCUSDT");

        var probabilities = model.PredictSeries(candles, auxiliary);
        var first = candles.FindIndex(x => x.OpenTime == unseen);
        var expected = 1.0;

        for (var i = first; i < candles.Count; i++)
            if (probabilities[i - 1] > 0.5)
                expected *= candles[i].ClosePrice / candles[i - 1].ClosePrice;

        outcome.Report.Strategies[5].Total.TotalReturn.Should().BeApproximately(expected - 1, 1e-12);
    }

    [TestMethod]
    public async Task NetworkThatCanNotPredictIsNotReportedAsTested()
    {
        var (trained, _, candles, auxiliary) = PredictorModelStoreTest.TrainAuxiliaryModel();
        using var model = trained;
        var path = new PredictorModelStore(Path.Combine(_folder, "Models")).Save(model);
        _listed["SOLUSDT"] = candles;
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);
        var request = new BacktestRequest(Exchange, "SOLUSDT", Hourly, unseen, candles[^1].OpenTime.AddHours(1),
            new BacktestOptions(FeeRate: 0), path, 0.5);

        // The exchange has nothing of the auxiliary coin.
        var withoutAuxiliary = await RunAsync(request);

        // The auxiliary coin has a gap in the middle of the period.
        var first = candles.FindIndex(x => x.OpenTime == unseen);
        var gap = auxiliary.FindIndex(x => x.OpenTime == candles[first + 10].OpenTime);
        _listed["BTCUSDT"] = auxiliary.Select((x, i) => i == gap ? KLine.Invalid(x.OpenTime, x.CloseTime) : x).ToList();
        var withGap = await RunAsync(request);

        withoutAuxiliary.Problem.Should().BeNull();
        withoutAuxiliary.Report.Strategies.Take(5).Should().OnlyContain(x => x.IsAvailable);
        var result = withoutAuxiliary.Report.Strategies.Should().HaveCount(6).And.Subject.Last();
        result.IsAvailable.Should().BeFalse();
        result.Name.Should().Be("RNN (P(up) > 0.50)");
        result.Problem.Should().Contain("could not predict any candle").And.Contain("BTCUSDT");
        result.Total.Should().BeNull();

        // Every prediction that looks at the missing candle is missing: as many as the network looks back.
        withGap.Report.Strategies[5].IsAvailable.Should().BeTrue();
        withGap.Warning.Should().Contain($"no prediction after {model.Info.RequiredCandles} of ")
            .And.Contain("BTCUSDT");
    }

    [TestMethod]
    public async Task HistoryBeforeThePeriodIsLongEnoughForADeepNetwork()
    {
        // A network that looks further back than any other strategy needs.
        var candles = PredictionDatasetTest.RandomCandles(2000);
        var extractor = new FeatureExtractor(FeatureSet.Core, 4);
        var data = DatasetBuilder.Build(candles, extractor, new DatasetOptions(190));
        var training = new TrainingOptions { HiddenLayers = [4], MaxEpochs = 1 };
        using var model = PredictorModel.Create(RnnTrainer.Train(data, training, null, CancellationToken.None), data,
            extractor, training, Exchange, "BTCUSDT", Hourly, new DateTime(2026, 5, 6, 7, 8, 9, DateTimeKind.Utc));
        var path = new PredictorModelStore(Path.Combine(_folder, "Models")).Save(model);
        _listed["BTCUSDT"] = candles;
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);

        var outcome = await RunAsync(new BacktestRequest(Exchange, "BTCUSDT", Hourly, unseen,
            candles[^1].OpenTime.AddHours(1), new BacktestOptions(FeeRate: 0), path, 0.5));

        model.Info.RequiredCandles.Should().BeGreaterThan(BacktestStrategies.CreateStandard().Max(x => x.WarmUp));
        outcome.Problem.Should().BeNull();
        // The network has a prediction after every candle, from the one before the period on.
        outcome.Warning.Should().BeNull();
        outcome.Report.Strategies[5].IsAvailable.Should().BeTrue();

        var first = candles.FindIndex(x => x.OpenTime == unseen);
        _requestedFrom.Should().Equal(candles[first - model.Info.RequiredCandles - 2].OpenTime);
    }

    [TestMethod]
    public void NetworkWithoutTestPeriodCanNotBeTested()
    {
        var (trained, _, _) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        var untested = model.Info with { Test = new SegmentInfo() };
        var incomplete = model.Info with { Test = null };

        BacktestRunner.Matches(model.Info, Exchange, "BTCUSDT", Hourly).Should().BeTrue();
        BacktestRunner.Matches(untested, Exchange, "BTCUSDT", Hourly).Should().BeFalse();
        BacktestRunner.Matches(incomplete, Exchange, "BTCUSDT", Hourly).Should().BeFalse();
        BacktestRunner.GetFirstUnseenTime(untested).Should().Be(DateTime.MaxValue);
        BacktestRunner.GetFirstUnseenTime(incomplete).Should().Be(DateTime.MaxValue);
    }

    [TestMethod]
    public async Task NetworkThatCanNotBeUsedIsReported()
    {
        var (trained, _, candles) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        var folder = Path.Combine(_folder, "Models");
        var path = new PredictorModelStore(folder).Save(model);
        _listed["BTCUSDT"] = candles;
        _listed["ETHUSDT"] = candles;
        var request = new BacktestRequest(Exchange, "ETHUSDT", Hourly, candles[100].OpenTime, candles[250].OpenTime,
            Options, path);
        var broken = Path.Combine(folder, "broken.rnnmodel");
        File.WriteAllText(broken, "not a model");

        var otherMarket = await RunAsync(request);
        var unreadable = await RunAsync(request with { Symbol = "BTCUSDT", ModelPath = broken });
        var missing = await RunAsync(request with { Symbol = "BTCUSDT", ModelPath = Path.Combine(folder, "none") });

        otherMarket.Report.Should().BeNull();
        otherMarket.Problem.Should().Contain("BTCUSDT").And.Contain("not the market");
        unreadable.Problem.Should().Contain("could not be loaded");
        missing.Problem.Should().Contain("could not be loaded");
        _requested.Should().BeEmpty();
    }

    [TestMethod]
    public void NetworksAreOfferedForTheirOwnMarketOnly()
    {
        var (trained, _, _) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        var folder = Path.Combine(_folder, "Models");
        new PredictorModelStore(folder).Save(model);

        BacktestRunner.FindModels(folder, "binance", "btcusdt", new TimeGranularity("OneHour", 3600))
            .Should().ContainSingle().Which.Info.Id.Should().Be(model.Info.Id);
        BacktestRunner.FindModels(folder, "ByBit", "BTCUSDT", Hourly).Should().BeEmpty();
        BacktestRunner.FindModels(folder, Exchange, "ETHUSDT", Hourly).Should().BeEmpty();
        BacktestRunner.FindModels(folder, Exchange, "BTCUSDT", new TimeGranularity("15m", 900)).Should().BeEmpty();
        BacktestRunner.FindModels(Path.Combine(_folder, "Nowhere"), Exchange, "BTCUSDT", Hourly).Should().BeEmpty();
        BacktestRunner.FindModels(null, Exchange, "BTCUSDT", Hourly).Should().BeEmpty();
        BacktestRunner.Matches(null, Exchange, "BTCUSDT", Hourly).Should().BeFalse();
    }

    [TestMethod]
    public void OnlyCandleSizesThatDivideADayAreSupported()
    {
        BacktestRunner.IsSupported(new TimeGranularity("15m", 900)).Should().BeTrue();
        BacktestRunner.IsSupported(new TimeGranularity("1d", 86400)).Should().BeTrue();
        BacktestRunner.IsSupported(new TimeGranularity("1w", 7 * 86400)).Should().BeFalse();
        BacktestRunner.IsSupported(new TimeGranularity("7h", 7 * 3600)).Should().BeFalse();
        BacktestRunner.IsSupported(TimeGranularity.Invalid).Should().BeFalse();
    }
}
