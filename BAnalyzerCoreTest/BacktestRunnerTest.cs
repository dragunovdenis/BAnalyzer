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
    /// The folder of the test networks.
    /// </summary>
    private string ModelsFolder => Path.Combine(_folder, "Models");

    /// <summary>
    /// Stores the given network and returns the name of its file.
    /// </summary>
    private string Save(PredictorModel model) => Path.GetFileName(new PredictorModelStore(ModelsFolder).Save(model));

    /// <summary>
    /// Returns the bots every backtest starts with, followed by a bot that follows the network
    /// stored in the given file.
    /// </summary>
    private static IReadOnlyList<BotDefinition> WithNetwork(string fileName, double threshold = 0.5) =>
        [.. BotCatalog.CreateDefaultDefinitions(), NetworkPreset.CreateDefinition(fileName, threshold)];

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
        var candles = PredictionDatasetTest.RandomCandles(400);
        _listed["BTCUSDT"] = candles;
        var (from, to) = (candles[200].OpenTime, candles[350].OpenTime);
        var messages = new List<string>();
        var progress = new SynchronousProgress(messages.Add);

        var outcome = await BacktestRunner.RunAsync(CreateStore(), CreateClient(),
            new BacktestRequest(Exchange, " btcusdt ", Hourly, from, to, Options),
            new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc), progress, CancellationToken.None);

        outcome.Problem.Should().BeNull();
        outcome.Warning.Should().BeNull();
        outcome.Report.Begin.Should().Be(from);
        outcome.Report.End.Should().Be(candles[349].CloseTime);
        outcome.Report.CandleCount.Should().Be(150);
        outcome.Report.Bots.Select(x => x.Name).Should().Equal(
            ReferenceStrategies.CreateStandard().Select(x => x.Name));
        outcome.Report.Bots.Should().OnlyContain(x => x.IsAvailable);

        // Bought at the close of the candle before the period, valued at the last close of the period.
        var expected = 0.999 * candles[349].ClosePrice / candles[199].ClosePrice - 1;
        outcome.Report.Bots[0].Total.TotalReturn.Should().BeApproximately(expected, 1e-12);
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

        var result = outcome.Report.Bots.Single(x => x.Name == crossover.Name);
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

        var result = outcome.Report.Bots.Single(x => x.Name == macd.Name);
        result.Total.TotalReturn.Should().BeApproximately(expected - 1, 1e-12);
        result.Trades.Should().BeGreaterThan(5);

        // That many candles before the period, and not one more, were asked from the storage.
        var slowest = ReferenceStrategies.CreateStandard().Max(x => x.WarmUp);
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
        var tooMany = Enumerable.Repeat(new MovingAveragePreset().CreateDefinition(), BotCatalog.MaxBots + 1).ToArray();

        (await RunAsync(request with { Options = new BacktestOptions(FeeRate: 1) })).Problem.Should().Contain("fee");
        (await RunAsync(request with { Options = new BacktestOptions(FeeRate: -0.1) })).Problem.Should().Contain("fee");
        (await RunAsync(request with { Options = null })).Problem.Should().Contain("fee");
        (await RunAsync(request with { Options = new BacktestOptions(0.001, 0) })).Problem.Should().Contain("month");
        (await RunAsync(request with { Options = new BacktestOptions(CheckShare: 0.95) })).Problem
            .Should().Contain("checking");
        (await RunAsync(request with { Options = new BacktestOptions(CheckShare: -0.1) })).Problem
            .Should().Contain("checking");
        (await RunAsync(request with { Bots = [] })).Problem.Should().Contain("at least one bot");
        (await RunAsync(request with { Bots = [null] })).Problem.Should().Contain("empty entry");
        (await RunAsync(request with { Bots = tooMany })).Problem.Should().Contain($"{BotCatalog.MaxBots} bots");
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
        second.Report.Bots[0].Total.Should().Be(first.Report.Bots[0].Total);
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
        _listed["BTCUSDT"] = candles;
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);
        var to = candles[^1].OpenTime.AddHours(1);
        var fileName = Save(model);
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, unseen, to, new BacktestOptions(FeeRate: 0),
            WithNetwork(fileName), ModelsFolder);

        var honest = await RunAsync(request);
        var tooEarly = await RunAsync(request with { FromUtc = unseen.AddHours(-1) });

        unseen.Should().Be(model.Info.Test.Begin).And.BeAfter(model.Info.Validation.End);
        honest.Problem.Should().BeNull();
        honest.Report.Begin.Should().Be(unseen);

        var result = honest.Report.Bots.Should().HaveCount(6).And.Subject.Last();
        result.Name.Should().Be(NetworkPreset.GetName(fileName, 0.5)).And.StartWith("RNN ")
            .And.EndWith("(P(up) > 0.50)");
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
        tooEarly.Report.Bots.Take(5).Should().OnlyContain(x => x.IsAvailable);
        tooEarly.Report.Bots[5].IsAvailable.Should().BeFalse();
        tooEarly.Report.Bots[5].Problem.Should().Contain("fitted");
    }

    [TestMethod]
    public async Task NetworkWithAnAuxiliaryCoinGetsTheCandlesOfThatCoin()
    {
        var (trained, _, candles, auxiliary) = PredictorModelStoreTest.TrainAuxiliaryModel();
        using var model = trained;
        _listed["SOLUSDT"] = candles;
        _listed["BTCUSDT"] = auxiliary;
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);
        var request = new BacktestRequest(Exchange, "SOLUSDT", Hourly, unseen, candles[^1].OpenTime.AddHours(1),
            new BacktestOptions(FeeRate: 0), WithNetwork(Save(model)), ModelsFolder);

        var outcome = await RunAsync(request);

        outcome.Problem.Should().BeNull();
        _requested.Should().Equal("SOLUSDT", "BTCUSDT");

        var probabilities = model.PredictSeries(candles, auxiliary);
        var first = candles.FindIndex(x => x.OpenTime == unseen);
        var expected = 1.0;

        for (var i = first; i < candles.Count; i++)
            if (probabilities[i - 1] > 0.5)
                expected *= candles[i].ClosePrice / candles[i - 1].ClosePrice;

        outcome.Report.Bots[5].Total.TotalReturn.Should().BeApproximately(expected - 1, 1e-12);
    }

    [TestMethod]
    public async Task NetworkThatCanNotPredictIsNotReportedAsTested()
    {
        var (trained, _, candles, auxiliary) = PredictorModelStoreTest.TrainAuxiliaryModel();
        using var model = trained;
        _listed["SOLUSDT"] = candles;
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);
        var fileName = Save(model);
        var request = new BacktestRequest(Exchange, "SOLUSDT", Hourly, unseen, candles[^1].OpenTime.AddHours(1),
            new BacktestOptions(FeeRate: 0), WithNetwork(fileName), ModelsFolder);

        // The exchange has nothing of the auxiliary coin.
        var withoutAuxiliary = await RunAsync(request);

        // The auxiliary coin has a gap in the middle of the period.
        var first = candles.FindIndex(x => x.OpenTime == unseen);
        var gap = auxiliary.FindIndex(x => x.OpenTime == candles[first + 10].OpenTime);
        _listed["BTCUSDT"] = auxiliary.Select((x, i) => i == gap ? KLine.Invalid(x.OpenTime, x.CloseTime) : x).ToList();
        var withGap = await RunAsync(request);

        withoutAuxiliary.Problem.Should().BeNull();
        withoutAuxiliary.Report.Bots.Take(5).Should().OnlyContain(x => x.IsAvailable);
        var result = withoutAuxiliary.Report.Bots.Should().HaveCount(6).And.Subject.Last();
        result.IsAvailable.Should().BeFalse();
        result.Name.Should().Be(NetworkPreset.GetName(fileName, 0.5));
        result.Problem.Should().Contain("could not predict any candle").And.Contain("BTCUSDT");
        result.Total.Should().BeNull();

        // Every prediction that looks at the missing candle is missing: as many as the network looks back.
        withGap.Report.Bots[5].IsAvailable.Should().BeTrue();
        withGap.Warning.Should().Contain($"no prediction after {model.Info.RequiredCandles} of ")
            .And.Contain("BTCUSDT").And.StartWith(NetworkPreset.GetName(fileName, 0.5) + ": ");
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
        _listed["BTCUSDT"] = candles;
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);

        var outcome = await RunAsync(new BacktestRequest(Exchange, "BTCUSDT", Hourly, unseen,
            candles[^1].OpenTime.AddHours(1), new BacktestOptions(FeeRate: 0), WithNetwork(Save(model)),
            ModelsFolder));

        model.Info.RequiredCandles.Should().BeGreaterThan(ReferenceStrategies.CreateStandard().Max(x => x.WarmUp));
        outcome.Problem.Should().BeNull();
        // The network has a prediction after every candle, from the one before the period on.
        outcome.Warning.Should().BeNull();
        outcome.Report.Bots[5].IsAvailable.Should().BeTrue();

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
    public async Task NetworkThatCanNotBeUsedIsReportedAndTheOtherBotsAreStillTested()
    {
        var (trained, _, candles) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        var fileName = Save(model);
        _listed["BTCUSDT"] = candles;
        _listed["ETHUSDT"] = candles;
        var request = new BacktestRequest(Exchange, "ETHUSDT", Hourly, candles[100].OpenTime, candles[250].OpenTime,
            Options, WithNetwork(fileName), ModelsFolder);
        File.WriteAllText(Path.Combine(ModelsFolder, "broken.rnnmodel"), "not a model");
        var invalid = NetworkPreset.CreateDefinition(fileName, 0.5);
        invalid.SetValue(NetworkPreset.Threshold.Key, "1.5");
        var withoutNetwork = new NetworkPreset().CreateDefinition();

        var otherMarket = await RunAsync(request);
        var unreadable = await RunAsync(request with { Symbol = "BTCUSDT", Bots = WithNetwork("broken.rnnmodel") });
        var missing = await RunAsync(request with { Symbol = "BTCUSDT", Bots = WithNetwork("none.rnnmodel") });
        var noFolder = await RunAsync(request with { Symbol = "BTCUSDT", ModelsFolder = null });
        var badValue = await RunAsync(request with { Symbol = "BTCUSDT", Bots = [invalid, withoutNetwork] });

        foreach (var outcome in new[] { otherMarket, unreadable, missing, noFolder })
        {
            outcome.Problem.Should().BeNull();
            outcome.Report.Bots.Should().HaveCount(6);
            outcome.Report.Bots.Take(5).Should().OnlyContain(x => x.IsAvailable);
            outcome.Report.Bots[5].IsAvailable.Should().BeFalse();
            outcome.Report.Bots[5].Name.Should().StartWith("RNN ").And.EndWith(" (P(up) > 0.50)");
            outcome.Report.Bots[5].Rule.Should().NotBeNullOrEmpty();
        }

        // The name says which network could not be used.
        otherMarket.Report.Bots[5].Name.Should().Be(NetworkPreset.GetName(fileName, 0.5));
        unreadable.Report.Bots[5].Name.Should().Be("RNN broken (P(up) > 0.50)");
        missing.Report.Bots[5].Name.Should().Be("RNN none (P(up) > 0.50)");

        otherMarket.Report.Bots[5].Problem.Should().Contain("BTCUSDT").And.Contain("not the market");
        unreadable.Report.Bots[5].Problem.Should().Contain("could not be loaded");
        missing.Report.Bots[5].Problem.Should().Contain("could not be loaded");
        noFolder.Report.Bots[5].Problem.Should().Contain("folder");

        // Nothing is downloaded for bots none of which can be tested.
        _requested.Clear();
        badValue.Report.Should().BeNull();
        badValue.Problem.Should().Contain("None of the bots can be tested").And.Contain("0.5 to 0.99");
        var single = await RunAsync(request with { Bots = [withoutNetwork] });
        single.Problem.Should().Contain("RNN can't be tested").And.Contain("select a network");
        _requested.Should().BeEmpty();
    }

    [TestMethod]
    public async Task ThresholdOfANetworkBotDecidesWhatItHolds()
    {
        var (trained, _, candles) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        var fileName = Save(model);
        _listed["BTCUSDT"] = candles;
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);
        var first = candles.FindIndex(x => x.OpenTime == unseen);
        var probabilities = model.PredictSeries(candles);

        // The lowest threshold that fewer predictions exceed than exceed one half.
        var deciding = probabilities.Skip(first - 1).Take(candles.Count - first).ToArray();
        var threshold = Enumerable.Range(51, 49).Select(x => x / 100.0)
            .First(x => deciding.Count(y => y > x) < deciding.Count(y => y > 0.5));

        // The network is given by a path into another folder: only the name of its file counts.
        var selective = NetworkPreset.CreateDefinition(fileName, threshold);
        selective.SetValue(NetworkPreset.Network.Key, Path.Combine(_folder, "Elsewhere", fileName));

        var outcome = await RunAsync(new BacktestRequest(Exchange, "BTCUSDT", Hourly, unseen,
            candles[^1].OpenTime.AddHours(1), new BacktestOptions(FeeRate: 0),
            [NetworkPreset.CreateDefinition(fileName, 0.5), selective], ModelsFolder));

        outcome.Problem.Should().BeNull();
        outcome.Report.Bots.Should().OnlyContain(x => x.IsAvailable);
        outcome.Report.Bots.Select(x => x.Name).Should().Equal(NetworkPreset.GetName(fileName, 0.5),
            NetworkPreset.GetName(fileName, threshold));

        foreach (var (result, level) in outcome.Report.Bots.Zip([0.5, threshold]))
        {
            var expected = 1.0;
            var held = 0;

            for (var i = first; i < candles.Count; i++)
                if (probabilities[i - 1] > level)
                {
                    expected *= candles[i].ClosePrice / candles[i - 1].ClosePrice;
                    held++;
                }

            result.Total.TotalReturn.Should().BeApproximately(expected - 1, 1e-12);
            result.TimeInMarket.Should().BeApproximately((double)held / (candles.Count - first), 1e-12);
        }

        outcome.Report.Bots[1].TimeInMarket.Should().BeLessThan(outcome.Report.Bots[0].TimeInMarket);
    }

    [TestMethod]
    public async Task NetworkBotCanSellAtALowerProbabilityThanItBuysAt()
    {
        var (trained, _, candles) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        var fileName = Save(model);
        _listed["BTCUSDT"] = candles;
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);
        var first = candles.FindIndex(x => x.OpenTime == unseen);
        var probabilities = model.PredictSeries(candles);

        // The bot buys at every prediction of "up" and sells at a level a quarter of the predictions lie below.
        var deciding = probabilities.Skip(first - 1).Take(candles.Count - first).Where(x => !double.IsNaN(x))
            .Order().ToArray();
        const double buy = 0.5;
        var sell = Math.Round(deciding[deciding.Length / 4], 2);
        sell.Should().BeLessThan(buy).And.BeGreaterThanOrEqualTo(0.01);
        deciding.Should().Contain(x => x > buy);

        // The third bot was stored before a bot could sell at another probability than it buys at.
        var old = NetworkPreset.CreateDefinition(fileName, buy);
        old.Values.Remove(NetworkPreset.SellThreshold.Key);

        var outcome = await RunAsync(new BacktestRequest(Exchange, "BTCUSDT", Hourly, unseen,
            candles[^1].OpenTime.AddHours(1), new BacktestOptions(FeeRate: 0),
            [NetworkPreset.CreateDefinition(fileName, buy, sell), NetworkPreset.CreateDefinition(fileName, buy), old],
            ModelsFolder));

        outcome.Problem.Should().BeNull();
        outcome.Report.Bots.Select(x => x.Name).Should().Equal(NetworkPreset.GetName(fileName, buy, sell),
            NetworkPreset.GetName(fileName, buy), NetworkPreset.GetName(fileName, buy));
        outcome.Report.Bots[0].Rule.Should().Contain("Buys after").And.Contain("or lower");
        outcome.Report.Bots[1].Rule.Should().Contain("Holds the coin after");

        foreach (var (result, level) in outcome.Report.Bots.Zip([sell, buy, buy]))
        {
            var (expected, held, trades, holding) = (1.0, 0, 0, false);

            for (var i = first - 1; i < candles.Count - 1; i++)
            {
                var wasHolding = holding;
                holding = holding ? probabilities[i] > level : probabilities[i] > buy;
                trades += holding != wasHolding ? 1 : 0;

                if (!holding)
                    continue;

                expected *= candles[i + 1].ClosePrice / candles[i].ClosePrice;
                held++;
            }

            result.Total.TotalReturn.Should().BeApproximately(expected - 1, 1e-12);
            result.TimeInMarket.Should().BeApproximately((double)held / (candles.Count - first), 1e-12);
            result.Trades.Should().Be(trades);
        }

        // The bot that waits for the network to change its mind clearly trades less and holds longer.
        outcome.Report.Bots[0].Trades.Should().BeLessThan(outcome.Report.Bots[1].Trades);
        outcome.Report.Bots[0].TimeInMarket.Should().BeGreaterThan(outcome.Report.Bots[1].TimeInMarket);
        outcome.Report.Bots[2].Total.Should().Be(outcome.Report.Bots[1].Total);
    }

    [TestMethod]
    public async Task GeneralBotCanFollowANetwork()
    {
        var (trained, _, candles) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        var fileName = Save(model);
        _listed["BTCUSDT"] = candles;
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);
        var custom = new CustomPreset().CreateDefinition();
        custom.SetValue(CustomPreset.Indicator.Key, "network");
        custom.SetValue(CustomPreset.NetworkFile.Key, fileName);
        custom.SetValue(CustomPreset.FirstLevel.Key, "0.5");
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, unseen, candles[^1].OpenTime.AddHours(1),
            Options, [custom, NetworkPreset.CreateDefinition(fileName, 0.5)], ModelsFolder);

        var outcome = await RunAsync(request);
        var tooEarly = await RunAsync(request with { FromUtc = unseen.AddHours(-1) });
        var noFolder = await RunAsync(request with { ModelsFolder = null, Bots = [custom, new BuyAndHoldPreset()
            .CreateDefinition()] });

        // With the levels of the RNN bot it is the RNN bot.
        outcome.Problem.Should().BeNull();
        outcome.Report.Bots[0].Name.Should().Be($"Custom: RNN {NetworkPreset.GetTag(fileName)}, buy above 0.5");
        outcome.Report.Bots[0].IsAvailable.Should().BeTrue();
        outcome.Report.Bots[0].Total.Should().Be(outcome.Report.Bots[1].Total);
        outcome.Report.Bots[0].Trades.Should().Be(outcome.Report.Bots[1].Trades).And.BeGreaterThan(0);

        // And it is held to the rules of a network.
        tooEarly.Report.Bots.Should().OnlyContain(x => !x.IsAvailable && x.Problem.Contains("fitted"));
        noFolder.Report.Bots[0].Problem.Should().Contain("folder");
        noFolder.Report.Bots[1].IsAvailable.Should().BeTrue();
    }

    [TestMethod]
    public async Task GridIsReplayedOnTheCandlesOfTheHistory()
    {
        var candles = PredictionDatasetTest.RandomCandles(1200, 8);
        _listed["BTCUSDT"] = candles;
        var grid = new GridPreset().CreateDefinition();
        var hold = new BuyAndHoldPreset().CreateDefinition();

        var outcome = await RunAsync(new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[200].OpenTime,
            candles[1100].OpenTime, Options, [hold, grid]));

        outcome.Problem.Should().BeNull();
        outcome.Warning.Should().BeNull();
        // The grid needs no history before the period: one candle, for the price it starts at.
        _requestedFrom.Should().Equal(candles[199].OpenTime);

        var result = outcome.Report.Bots[1];
        result.Name.Should().Be("Grid -20 % … +20 %, 10 grids");
        result.IsAvailable.Should().BeTrue();
        result.MissingHistory.Should().Be(0);
        result.Trades.Should().BeGreaterThan(0);
        result.TimeInMarket.Should().BeGreaterThan(0).And.BeLessThan(1);

        // What it made is what its fills make of its slots.
        var bot = new LadderBot(GridPreset.CreateSetup(-20, 20, 10, true, false));
        var account = new SlotAccount(10, Options.FeeRate);
        var fills = new List<LadderFill>();
        bot.Start(candles[199].ClosePrice, candles[199].ClosePrice, fills);

        for (var i = 200; i < 1100; i++)
            bot.Step(candles[i].ClosePrice, candles[i].OpenPrice, candles[i].LowPrice, candles[i].HighPrice,
                candles[i].ClosePrice, fills);

        fills.ForEach(account.Apply);
        result.Trades.Should().Be(fills.Count);
        result.Total.TotalReturn.Should().BeApproximately(account.GetValue(candles[1099].ClosePrice) - 1, 1e-12);
    }

    [TestMethod]
    public async Task ResultOfABotDoesNotDependOnTheOtherBotsOfTheList()
    {
        var slow = new MovingAveragePreset().CreateDefinition();
        slow.SetValue(MovingAveragePreset.Period.Key, "400");
        var bollinger = new BollingerPreset().CreateDefinition();
        var macd = new MacdPreset().CreateDefinition();
        var differing = 0;

        for (var seed = 1; seed <= 12; seed++)
        {
            var symbol = $"COIN{seed}USDT";
            var candles = PredictionDatasetTest.RandomCandles(2600, seed);
            _listed[symbol] = candles;
            var request = new BacktestRequest(Exchange, symbol, Hourly, candles[1500].OpenTime, candles[2500].OpenTime,
                Options, [bollinger]);

            var alone = await RunAsync(request);
            var withFast = await RunAsync(request with { Bots = [macd, bollinger] });
            var withSlow = await RunAsync(request with { Bots = [bollinger, slow, macd] });

            foreach (var other in new[] { withFast.Report.Bots[1], withSlow.Report.Bots[0] })
            {
                other.Total.Should().Be(alone.Report.Bots[0].Total);
                other.Trades.Should().Be(alone.Report.Bots[0].Trades);
                other.Equity.Should().Equal(alone.Report.Bots[0].Equity);
            }

            withSlow.Report.Bots[2].Total.Should().Be(withFast.Report.Bots[0].Total);

            // With the whole history in front of it the bot would hold something else.
            var closes = candles.Select(x => x.ClosePrice).ToArray();
            var strategy = new BollingerStrategy();

            if (!strategy.Decide(closes).Skip(1499).SequenceEqual(
                    strategy.Decide(closes.Skip(1500 - 1 - strategy.WarmUp).ToArray()).Skip(strategy.WarmUp)))
                differing++;
        }

        differing.Should().BeGreaterThan(0);
    }

    [TestMethod]
    public async Task BotWithLongPeriodsGetsTheHistoryItNeeds()
    {
        var candles = PredictionDatasetTest.RandomCandles(1000);
        _listed["BTCUSDT"] = candles;
        var closes = candles.Select(x => x.ClosePrice).ToArray();
        var slow = new MovingAveragePreset().CreateDefinition();
        slow.SetValue(MovingAveragePreset.Period.Key, "400");

        var outcome = await RunAsync(new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[600].OpenTime,
            candles[900].OpenTime, new BacktestOptions(FeeRate: 0), [.. BotCatalog.CreateDefaultDefinitions(), slow]));

        // The history starts as early as the slowest bot of the list needs, which is not one of the defaults.
        _requestedFrom.Should().Equal(candles[600 - 400 - 1].OpenTime);
        outcome.Warning.Should().BeNull();
        outcome.Report.Bots.Should().OnlyContain(x => x.IsAvailable && x.MissingHistory == 0);

        var decisions = new MovingAverageStrategy(400).Decide(closes);
        var expected = 1.0;

        for (var i = 600; i < 900; i++)
            if (decisions[i - 1])
                expected *= closes[i] / closes[i - 1];

        var result = outcome.Report.Bots[^1];
        result.Name.Should().Be("SMA(400)");
        result.Total.TotalReturn.Should().BeApproximately(expected - 1, 1e-12);
        result.Trades.Should().BeGreaterThan(0);
    }

    [TestMethod]
    public async Task BotWithTooLittleHistoryIsNotReportedAsIfItHadDecided()
    {
        var candles = PredictionDatasetTest.RandomCandles(700);
        _listed["BTCUSDT"] = candles;
        var slow = new MovingAveragePreset().CreateDefinition();
        slow.SetValue(MovingAveragePreset.Period.Key, "500");
        var slowest = new CrossoverPreset().CreateDefinition();
        slowest.SetValue(CrossoverPreset.LongPeriod.Key, "1000");
        var fast = new MovingAveragePreset().CreateDefinition();

        var outcome = await RunAsync(new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[100].OpenTime,
            candles[^1].OpenTime.AddHours(1), Options, [fast, slow, slowest]));

        outcome.Problem.Should().BeNull();
        var results = outcome.Report.Bots;
        results.Select(x => x.Name).Should().Equal("SMA(20)", "SMA(500)", "SMA(20/1000) crossover");
        results.Select(x => x.IsAvailable).Should().Equal(true, true, false);

        // A bot that could never decide was not tested: it did not make 0 % with 0 trades.
        results[2].Problem.Should().Contain("1,000 candles").And.Contain("only 700");
        results[2].Total.Should().BeNull();

        // A bot that could decide for a part of the period only is tested, and the report says so.
        results[0].MissingHistory.Should().Be(0);
        results[1].MissingHistory.Should().Be(401);
        outcome.Warning.Should().Contain("too short for SMA(500) (by 401 candles)").And.NotContain("SMA(20)");
    }

    [TestMethod]
    public async Task BotsAreReportedInTheRequestedOrderWithTheirOwnParameters()
    {
        var candles = PredictionDatasetTest.RandomCandles(600);
        _listed["BTCUSDT"] = candles;
        var closes = candles.Select(x => x.ClosePrice).ToArray();
        var fast = new MovingAveragePreset().CreateDefinition();
        fast.SetValue(MovingAveragePreset.Period.Key, "5");
        var unknown = new BotDefinition { PresetId = "from-the-future" };
        var invalid = new CrossoverPreset().CreateDefinition();
        invalid.SetValue(CrossoverPreset.ShortPeriod.Key, "60");
        var hold = new BuyAndHoldPreset().CreateDefinition();

        var outcome = await RunAsync(new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[300].OpenTime,
            candles[550].OpenTime, new BacktestOptions(FeeRate: 0), [fast, unknown, hold, invalid, fast]));

        outcome.Problem.Should().BeNull();
        var results = outcome.Report.Bots;
        results.Select(x => x.Name).Should().Equal("SMA(5)", "Unknown kind of bot \"from-the-future\"",
            "Buy and hold", "SMA crossover", "SMA(5)");
        results.Select(x => x.IsAvailable).Should().Equal(true, false, true, false, true);
        results[1].Problem.Should().Contain("not known");
        results[3].Problem.Should().Contain("short period must be smaller");

        // The bot with the changed period decides as the strategy with that period does.
        var decisions = new MovingAverageStrategy(5).Decide(closes);
        var expected = 1.0;

        for (var i = 300; i < 550; i++)
            if (decisions[i - 1])
                expected *= closes[i] / closes[i - 1];

        results[0].Total.TotalReturn.Should().BeApproximately(expected - 1, 1e-12);
        results[4].Total.Should().Be(results[0].Total);
        results[2].Total.TotalReturn.Should().BeApproximately(closes[549] / closes[299] - 1, 1e-12);
    }

    [TestMethod]
    public async Task PeriodCanBeSplitIntoATuningAndACheckPart()
    {
        var candles = PredictionDatasetTest.RandomCandles(300);
        _listed["BTCUSDT"] = candles;
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[48].OpenTime, candles[288].OpenTime,
            new BacktestOptions(FeeRate: 0, CheckShare: 0.3));

        var split = await RunAsync(request);
        var whole = await RunAsync(request with { Options = new BacktestOptions(FeeRate: 0) });

        // Ten days, the last three of which are set aside.
        split.Report.Days.Should().HaveCount(10);
        split.Report.CheckBegin.Should().Be(split.Report.Days[7]);
        whole.Report.CheckBegin.Should().BeNull();

        foreach (var (result, i) in split.Report.Bots.Select((x, i) => (x, i)))
        {
            ((1 + result.Tuning.TotalReturn) * (1 + result.Check.TotalReturn))
                .Should().BeApproximately(1 + result.Total.TotalReturn, 1e-12);
            result.Total.Should().Be(whole.Report.Bots[i].Total);
            whole.Report.Bots[i].Tuning.Should().BeNull();
            whole.Report.Bots[i].Check.Should().BeNull();
        }

        var closes = candles.Select(x => x.ClosePrice).ToArray();
        var hold = split.Report.Bots[0];
        hold.Tuning.TotalReturn.Should().BeApproximately(closes[47 + 7 * 24] / closes[47] - 1, 1e-12);
        hold.Check.TotalReturn.Should().BeApproximately(closes[287] / closes[47 + 7 * 24] - 1, 1e-12);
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
