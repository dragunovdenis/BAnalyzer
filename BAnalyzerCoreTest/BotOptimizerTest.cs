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
using BAnalyzerCore.Optimization;
using BAnalyzerCore.Prediction;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="BotOptimizer"/> and of the values the presets are searched with.
/// </summary>
[TestClass]
public class BotOptimizerTest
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
    /// The settings of the test backtests: the last 30 % of the period are set aside for checking.
    /// </summary>
    private static readonly BacktestOptions Options = new(FeeRate: 0.001, CheckShare: 0.3);

    /// <summary>
    /// The settings of the test searches: a small budget, so that the tests are quick.
    /// </summary>
    private static readonly ParameterSearchOptions Search = new()
    {
        Budget = 300, ScanShare = 0.5, Starts = 4, StartShare = 0.1, EdgeLength = 0.1, StartDistance = 0.2, Seed = 1,
        MaxRounds = 2,
    };

    /// <summary>
    /// The current time of the tests: after the last candle of every test history.
    /// </summary>
    private static readonly DateTime Now = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Folder of the test files.
    /// </summary>
    private string _folder;

    /// <summary>
    /// What the fake exchange has, by symbol.
    /// </summary>
    private readonly Dictionary<string, List<KLine>> _listed = new();

    /// <summary>
    /// The moments the history was requested from.
    /// </summary>
    private readonly List<DateTime> _requestedFrom = new();

    [TestInitialize]
    public void Initialize() =>
        _folder = Path.Combine(Path.GetTempPath(), "BAnalyzerOptimizerTest-" + Guid.NewGuid().ToString("N"));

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
            _requestedFrom.Add(from);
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
    /// Returns the storage of the test histories.
    /// </summary>
    private HistoryStore CreateStore() => new(Path.Combine(_folder, "Cache"));

    /// <summary>
    /// Lists the given number of random hourly candles of BTCUSDT and returns a request to test the given bots
    /// on those from index 600 up to the last hundred. Trading can be halted for some of the candles.
    /// </summary>
    private BacktestRequest CreateRequest(IReadOnlyList<BotDefinition> bots, int count = 1500, int seed = 1,
        int haltFrom = 0, int haltTo = -1)
    {
        var candles = PredictionDatasetTest.RandomCandles(count, seed);

        // Trading is halted from one index to another: the candles are there, without prices.
        for (var i = haltFrom; i <= haltTo; i++)
            candles[i] = KLine.Invalid(candles[i].OpenTime, candles[i].CloseTime);

        _listed["BTCUSDT"] = candles;
        return new BacktestRequest(Exchange, "BTCUSDT", Hourly, candles[600].OpenTime, candles[count - 100].OpenTime,
            Options, bots, ModelsFolder);
    }

    /// <summary>
    /// Optimizes the bots of the given request.
    /// </summary>
    private Task<OptimizationOutcome> OptimizeAsync(BacktestRequest request, HistoryStore store = null,
        ParameterSearchOptions options = null, IProgress<OptimizationProgress> progress = null,
        CancellationToken cancellationToken = default) => BotOptimizer.RunAsync(store ?? CreateStore(),
        CreateClient(), request, Now, options ?? Search, progress, cancellationToken);

    /// <summary>
    /// Makes the backtest of the given request.
    /// </summary>
    private async Task<BacktestReport> BacktestAsync(BacktestRequest request, HistoryStore store = null) =>
        (await BacktestWithWarningAsync(request, store)).Report;

    /// <summary>
    /// Makes the backtest of the given request and returns it with what it warns of.
    /// </summary>
    private async Task<BacktestOutcome> BacktestWithWarningAsync(BacktestRequest request, HistoryStore store = null)
    {
        var outcome = await BacktestRunner.RunAsync(store ?? CreateStore(), CreateClient(), request, Now, null,
            CancellationToken.None);
        Assert.IsNull(outcome.Problem);
        return outcome;
    }

    /// <summary>
    /// Makes the backtest of the optimized bots of the given outcome.
    /// </summary>
    private Task<BacktestReport> BacktestOptimizedAsync(BacktestRequest request, OptimizationOutcome outcome,
        HistoryStore store) =>
        BacktestAsync(request with { Bots = outcome.Bots.Select(x => x.Optimized).ToArray() }, store);

    /// <summary>
    /// Returns the longest period a search tries for the given request: a fifth of the number of candles of
    /// the tuning part, which ends where the check part of the given report begins.
    /// </summary>
    private int GetLongestPeriod(BacktestRequest request, BacktestReport report) => _listed["BTCUSDT"].Count(x =>
        x.OpenTime >= request.FromUtc && x.OpenTime < (report.CheckBegin ?? request.ToUtc)) / 5;

    /// <summary>
    /// Returns a bot of the kind with the given identifier, with the given values in the place of the
    /// default ones.
    /// </summary>
    private static BotDefinition Bot(string presetId, params (string Key, string Value)[] values)
    {
        var result = BotCatalog.Find(presetId).CreateDefinition();

        foreach (var (key, value) in values)
            result.SetValue(key, value);

        return result;
    }

    /// <summary>
    /// Asserts that the given reports are the same in every figure.
    /// </summary>
    private static void AssertSame(BacktestReport expected, BacktestReport actual)
    {
        Assert.AreEqual(expected with { Bots = null, Days = null, Months = null },
            actual with { Bots = null, Days = null, Months = null });
        CollectionAssert.AreEqual(expected.Days.ToArray(), actual.Days.ToArray());
        CollectionAssert.AreEquivalent(expected.Months.ToArray(), actual.Months.ToArray());
        Assert.HasCount(expected.Bots.Count, actual.Bots);

        for (var i = 0; i < expected.Bots.Count; i++)
        {
            var (one, other) = (expected.Bots[i], actual.Bots[i]);
            Assert.AreEqual(one with { Equity = null, Regimes = null }, other with { Equity = null, Regimes = null });
            CollectionAssert.AreEqual(one.Equity.ToArray(), other.Equity.ToArray());
            CollectionAssert.AreEquivalent(one.Regimes.ToArray(), other.Regimes.ToArray());
        }
    }

    /// <summary>
    /// Is told the progress at once, on the thread that makes it.
    /// </summary>
    private sealed class Collector(Action<OptimizationProgress> onReport = null) : IProgress<OptimizationProgress>
    {
        /// <summary>
        /// What was reported.
        /// </summary>
        public List<OptimizationProgress> Reports { get; } = new();

        /// <inheritdoc/>
        public void Report(OptimizationProgress value)
        {
            lock (Reports)
                Reports.Add(value);

            onReport?.Invoke(value);
        }
    }

    [TestMethod]
    public async Task FindsTheBestPeriodOfAnAverage()
    {
        // Arrange: of 800 candles about 70 % are for tuning, and periods up to a fifth of these are tried.
        var request = CreateRequest([Bot("sma")]);
        var store = CreateStore();
        var longest = GetLongestPeriod(request, await BacktestAsync(request, store));
        var returns = new Dictionary<int, double>();

        for (var period = 2; period <= longest; period++)
            returns[period] = (await BacktestAsync(
                request with { Bots = [Bot("sma", ("period", $"{period}"))] }, store)).Bots[0].Tuning.TotalReturn;

        // Act
        var outcome = await OptimizeAsync(request, store);

        // Assert: all the periods were tried, so the result is the best there is.
        var best = returns.MaxBy(x => x.Value);
        var bot = outcome.Bots.Single();
        Assert.IsNull(outcome.Problem);
        Assert.IsNull(bot.SkippedBecause);
        Assert.AreEqual($"{best.Key}", bot.Optimized.GetValue("period"));
        Assert.AreEqual(best.Value, bot.TuningReturn);
        Assert.IsTrue(longest is > 100 and < 120);
        Assert.AreEqual(longest - 1, bot.Tries);
        Assert.IsTrue(bot.IsComplete);
        Assert.IsTrue(bot.IsLocalBest);
        Assert.IsTrue(bot.IsChanged);
        Assert.AreEqual("20", bot.Original.GetValue("period"));
        Assert.AreEqual(returns[20], outcome.Before.Bots[0].Tuning.TotalReturn);
        Assert.AreEqual(best.Value, outcome.After.Bots[0].Tuning.TotalReturn);
        Assert.IsGreaterThan(returns[20], best.Value);
    }

    [TestMethod]
    public async Task OptimizedBotsAreWhatABacktestShows()
    {
        // Arrange: a bot of every kind that needs nothing but the prices; the general bot in several forms.
        var price = PredictionDatasetTest.RandomCandles(1500)[599].ClosePrice;
        string Write(double value) => BotParameter.Format((decimal)value, 2);
        BotDefinition[] bots =
        [
            Bot("hold"), Bot("sma"), Bot("crossover"), Bot("macd"), Bot("bollinger"), Bot("rsi"), Bot("grid"),
            Bot("grid", ("units", PriceUnits.Price), ("lower", Write(0.8 * price)), ("upper", Write(1.2 * price)),
                ("spacing", LevelSpacing.Geometric)),
            Bot("custom"),
            Bot("custom", ("indicator", "price"), ("direction", "reversion"), ("steps", "3"), ("first", "-2"),
                ("last", "-10"), ("distance", "3")),
            Bot("custom", ("indicator", "rsi"), ("direction", "reversion"), ("first", "30"), ("distance", "40")),
            Bot("custom", ("indicator", "macd"), ("distance", "0")),
        ];
        var request = CreateRequest(bots);
        var store = CreateStore();

        // Act
        var outcome = await OptimizeAsync(request, store);

        // Assert: the reports are those of backtests of the bots before and after, in every figure.
        var before = await BacktestAsync(request, store);
        var after = await BacktestWithWarningAsync(
            request with { Bots = outcome.Bots.Select(x => x.Optimized).ToArray() }, store);
        Assert.IsNull(outcome.Problem);
        Assert.AreEqual(after.Warning, outcome.Warning);
        Assert.HasCount(bots.Length, outcome.Bots);
        Assert.IsNotNull(before.CheckBegin);
        AssertSame(before, outcome.Before);
        AssertSame(after.Report, outcome.After);

        for (var i = 0; i < bots.Length; i++)
        {
            var (bot, preset) = (outcome.Bots[i], BotCatalog.Find(bots[i]));
            Assert.IsTrue(bot.Original.IsSameAs(bots[i]));
            Assert.IsNull(after.Report.Bots[i].Problem);

            if (i == 0)
            {
                Assert.AreEqual("It has no parameter that can be optimized.", bot.SkippedBecause);
                Assert.IsFalse(bot.IsChanged);
                continue;
            }

            // What the search has seen is what the backtest shows, and it is not worse than it was.
            Assert.IsNull(bot.SkippedBecause, preset.Describe(bots[i]));
            Assert.AreEqual(after.Report.Bots[i].Tuning.TotalReturn, bot.TuningReturn, preset.Describe(bot.Optimized));
            Assert.IsGreaterThanOrEqualTo(before.Bots[i].Tuning.TotalReturn, bot.TuningReturn.Value);
            Assert.IsTrue(bot.Tries is > 1 and <= 300);
            Assert.IsNull(preset.GetProblem(bot.Optimized));

            // 300 tries are not all there are, and they are spent before the search has come to an end.
            // Only the periods of the average are few enough to be tried completely with 300 tries. A search
            // that has tries left has come to an end.
            Assert.AreEqual(bots[i].PresetId == "sma", bot.IsComplete);
            Assert.IsTrue(bot.IsLocalBest || bot.Tries == 300, preset.Describe(bots[i]));

            // Only the numbers a search may change are changed.
            foreach (var parameter in preset.Parameters.Where(x => !x.IsSearched))
                Assert.AreEqual(bots[i].GetValue(parameter.Key), bot.Optimized.GetValue(parameter.Key), parameter.Key);
        }

        // On random prices some set of parameters is better than the default one for most of the bots.
        Assert.IsGreaterThanOrEqualTo(8, outcome.Bots.Count(x => x.IsChanged));
    }

    [TestMethod]
    [DataRow(0, -1, new[] { "crossover", "rsi", "grid", "macd" })]
    [DataRow(560, 679, new[] { "sma", "bollinger", "custom" })]
    public async Task CheckPartIsNeverLookedAt(int haltFrom, int haltTo, string[] presets)
    {
        // Arrange: a second history that is the same up to the end of the tuning part and another one after it.
        // With a halt across the beginning of the period the backtest of the bots as they are begins later
        // and splits its period at another day than the tries do.
        var bots = presets.Select(x => Bot(x)).ToArray();
        var request = CreateRequest(bots, haltFrom: haltFrom, haltTo: haltTo);
        var first = await OptimizeAsync(request);
        var checkBegin = first.After.CheckBegin.Value;
        var candles = _listed["BTCUSDT"];
        var random = new Random(5);
        var factor = 1.0;
        _listed["BTCUSDT"] = candles.Select(x =>
        {
            if (x.OpenTime < checkBegin)
                return x;

            factor *= 1 + 0.02 * (random.NextDouble() - 0.4);
            return x with
            {
                OpenPrice = x.OpenPrice * factor, ClosePrice = x.ClosePrice * factor, LowPrice = x.LowPrice * factor,
                HighPrice = x.HighPrice * factor,
            };
        }).ToList();
        _folder += "-other";

        // Act
        var second = await OptimizeAsync(request);

        // Assert: the same tries with the same results, though the check part went another way.
        Assert.AreEqual(checkBegin, second.After.CheckBegin);

        for (var i = 0; i < bots.Length; i++)
        {
            Assert.IsTrue(first.Bots[i].Optimized.IsSameAs(second.Bots[i].Optimized), BotCatalog.Describe(bots[i]));
            Assert.AreEqual(first.Bots[i].TuningReturn, second.Bots[i].TuningReturn);
            Assert.AreEqual(first.Bots[i].Tries, second.Bots[i].Tries);
            Assert.AreEqual(first.After.Bots[i].Tuning, second.After.Bots[i].Tuning);
            Assert.AreNotEqual(first.After.Bots[i].Check.TotalReturn, second.After.Bots[i].Check.TotalReturn);
        }
    }

    [TestMethod]
    public async Task WithoutACheckPartTheWholePeriodIsTunedOn()
    {
        // Arrange
        var request = CreateRequest([Bot("sma"), Bot("rsi")]) with { Options = Options with { CheckShare = 0 } };
        var store = CreateStore();

        // Act
        var outcome = await OptimizeAsync(request, store);

        // Assert: periods up to a fifth of all the 800 candles are tried.
        var after = await BacktestOptimizedAsync(request, outcome, store);
        Assert.IsNull(outcome.After.CheckBegin);
        Assert.AreEqual(160, GetLongestPeriod(request, outcome.After));
        Assert.AreEqual(159, outcome.Bots[0].Tries);

        for (var i = 0; i < 2; i++)
        {
            Assert.IsNull(after.Bots[i].Tuning);
            Assert.AreEqual(after.Bots[i].Total.TotalReturn, outcome.Bots[i].TuningReturn);
            Assert.IsGreaterThanOrEqualTo(outcome.Before.Bots[i].Total.TotalReturn, outcome.Bots[i].TuningReturn.Value);
        }
    }

    [TestMethod]
    public async Task BotsThatCanNotBeOptimizedAreSkippedWithTheReason()
    {
        // Arrange
        BotDefinition[] bots =
        [
            Bot("hold"), new BotDefinition { PresetId = "gone" }, Bot("sma", ("period", "many")),
            Bot("rnn", ("network", "missing.rnn")), Bot("sma", ("period", "5000")), Bot("sma"),
        ];
        var request = CreateRequest(bots);

        // Act
        var outcome = await OptimizeAsync(request);
        var none = await OptimizeAsync(request with { Bots = bots[1..4] });
        var noCandles = await OptimizeAsync(request with { FromUtc = Now, ToUtc = Now.AddDays(30) });

        // Assert: the others are optimized all the same.
        Assert.IsNull(outcome.Problem);

        for (var i = 0; i < 5; i++)
        {
            Assert.IsNotNull(outcome.Bots[i].SkippedBecause, $"bot {i}");
            Assert.IsTrue(outcome.Bots[i].Optimized.IsSameAs(bots[i]));
            Assert.IsFalse(outcome.Bots[i].IsChanged);
            Assert.IsNull(outcome.Bots[i].TuningReturn);
            Assert.AreEqual(0, outcome.Bots[i].Tries);
            Assert.AreEqual(outcome.Before.Bots[i].Problem, outcome.After.Bots[i].Problem);
        }

        Assert.AreEqual("It has no parameter that can be optimized.", outcome.Bots[0].SkippedBecause);
        Assert.Contains("not known", outcome.Bots[1].SkippedBecause);
        Assert.Contains("Period", outcome.Bots[2].SkippedBecause);
        Assert.Contains("network", outcome.Bots[3].SkippedBecause);
        Assert.Contains("Period", outcome.Bots[4].SkippedBecause);
        Assert.IsNull(outcome.Bots[5].SkippedBecause);
        Assert.AreEqual(GetLongestPeriod(request, outcome.After) - 1, outcome.Bots[5].Tries);
        Assert.IsNull(none.Bots);
        Assert.Contains("None of the bots can be tested", none.Problem);
        Assert.IsNull(noCandles.Bots);
        Assert.Contains("no candles", noCandles.Problem);
    }

    [TestMethod]
    public async Task BotThatABacktestRefusesIsSkippedWithItsReason()
    {
        // Arrange: a network may not be tested on the candles it was fitted to, which a backtest says.
        var (trained, _, candles) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        _listed["BTCUSDT"] = candles;
        var fileName = Path.GetFileName(new PredictorModelStore(ModelsFolder).Save(model));
        var unseen = BacktestRunner.GetFirstUnseenTime(model.Info);
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, unseen.AddHours(-10),
            candles[^1].OpenTime.AddHours(1), Options, [NetworkPreset.CreateDefinition(fileName, 0.55), Bot("rsi")],
            ModelsFolder);

        // Act
        var outcome = await OptimizeAsync(request);

        // Assert
        Assert.Contains("fitted", outcome.Before.Bots[0].Problem);
        Assert.AreEqual(outcome.Before.Bots[0].Problem, outcome.Bots[0].SkippedBecause);
        Assert.AreEqual(0, outcome.Bots[0].Tries);
        Assert.IsFalse(outcome.Bots[0].IsChanged);
        Assert.IsNull(outcome.Bots[1].SkippedBecause);
    }

    [TestMethod]
    public async Task BotWhoseSearchedValuesAreAllFixedIsSkipped()
    {
        // Arrange: twelve candles to tune on allow no other period than the shortest one.
        var request = CreateRequest([Bot("sma"), Bot("rsi")]);
        request = request with { ToUtc = request.FromUtc.AddHours(12), Options = Options with { CheckShare = 0 } };

        // Act
        var outcome = await OptimizeAsync(request);

        // Assert: the levels of the other bot can still be searched.
        Assert.AreEqual(12, outcome.Before.CandleCount);
        Assert.AreEqual("It has no parameter that can be optimized.", outcome.Bots[0].SkippedBecause);
        Assert.AreEqual(0, outcome.Bots[0].Tries);
        Assert.IsNull(outcome.Bots[1].SkippedBecause);
        Assert.AreEqual(1, outcome.Bots[1].Optimized.GetValue("period") is "14" or "2" ? 1 : 0);
    }

    [TestMethod]
    public async Task SearchThatFailsDoesNotStopTheOptimization()
    {
        // Arrange: a search without any budget is refused.
        var request = CreateRequest([Bot("hold"), Bot("sma"), Bot("rsi")]);
        var store = CreateStore();

        // Act
        var outcome = await OptimizeAsync(request, store, Search with { Budget = 0 });

        // Assert: the bots are left as they are, each with the reason.
        Assert.IsNull(outcome.Problem);
        Assert.AreEqual("It has no parameter that can be optimized.", outcome.Bots[0].SkippedBecause);
        Assert.StartsWith("The search has failed: ", outcome.Bots[1].SkippedBecause);
        Assert.StartsWith("The search has failed: ", outcome.Bots[2].SkippedBecause);
        Assert.IsFalse(outcome.Bots.Any(x => x.IsChanged));
        AssertSame(outcome.Before, outcome.After);
        AssertSame(await BacktestAsync(request, store), outcome.After);
    }

    [TestMethod]
    public async Task WarningsOfBothBacktestsAreKept()
    {
        // Arrange: trading was halted for the 30 candles before the period, so no bot has the history it needs.
        var request = CreateRequest([Bot("sma"), Bot("bollinger")], haltFrom: 570, haltTo: 599);
        var store = CreateStore();

        // Act
        var outcome = await OptimizeAsync(request, store);

        // Assert
        var before = await BacktestWithWarningAsync(request, store);
        var after = await BacktestWithWarningAsync(
            request with { Bots = outcome.Bots.Select(x => x.Optimized).ToArray() }, store);
        Assert.Contains("too short for SMA(20)", before.Warning);
        Assert.Contains(before.Warning, outcome.Warning);
        Assert.Contains(after.Warning ?? string.Empty, outcome.Warning);
        Assert.AreNotEqual(before.Warning, after.Warning);
        AssertSame(before.Report, outcome.Before);
        AssertSame(after.Report, outcome.After);
    }

    [TestMethod]
    [DataRow(1, 450, 594, new[] { "sma", "bollinger", "crossover", "custom" }, 4)]
    [DataRow(5, 470, 596, new[] { "bollinger" }, 0)]
    public async Task HaltRightBeforeThePeriodIsReportedAsTheBacktestShowsIt(int seed, int haltFrom, int haltTo,
        string[] presets, int changed)
    {
        // Arrange: the history a backtest of these bots loads begins within the halt, so it leaves the
        // candles of the halt out; a backtest of slower bots would fill them with the last price before.
        var request = CreateRequest(presets.Select(x => Bot(x)).ToArray(), seed: seed, haltFrom: haltFrom,
            haltTo: haltTo);
        var store = CreateStore();

        // Act
        var outcome = await OptimizeAsync(request, store);

        // Assert: the reports are those of backtests, the returns are those the reports show, no bot is worse
        // than it was, and the outcome says what is going on.
        var after = await BacktestOptimizedAsync(request, outcome, store);
        AssertSame(await BacktestAsync(request, store), outcome.Before);
        AssertSame(after, outcome.After);
        Assert.Contains("without trading shortly before the period", outcome.Warning);

        for (var i = 0; i < presets.Length; i++)
        {
            Assert.IsNull(outcome.Bots[i].SkippedBecause);
            Assert.AreEqual(after.Bots[i].Tuning.TotalReturn, outcome.Bots[i].TuningReturn);
            Assert.IsGreaterThanOrEqualTo(outcome.Before.Bots[i].Tuning.TotalReturn,
                outcome.Bots[i].TuningReturn.Value, presets[i]);
        }

        // A bot the backtest shows worse than it was is left as it was.
        Assert.AreEqual(changed, outcome.Bots.Count(x => x.IsChanged));
    }

    [TestMethod]
    public async Task HaltWithinThePeriodChangesNothing()
    {
        // Arrange: halts in the tuning part and in the check part, where every backtest fills them the same way.
        var request = CreateRequest([Bot("sma"), Bot("crossover"), Bot("rsi")], haltFrom: 700, haltTo: 760);
        var candles = _listed["BTCUSDT"];

        for (var i = 1250; i < 1300; i++)
            candles[i] = KLine.Invalid(candles[i].OpenTime, candles[i].CloseTime);

        var store = CreateStore();

        // Act
        var outcome = await OptimizeAsync(request, store);

        // Assert
        var after = await BacktestOptimizedAsync(request, outcome, store);
        Assert.IsNull(outcome.Warning);
        AssertSame(after, outcome.After);
        Assert.IsGreaterThan(0, after.GapCount);
        Assert.IsTrue(outcome.Bots.All(x => x.IsChanged));
    }

    [TestMethod]
    public void MarketOfASearchIsTheTuningPart()
    {
        // Arrange: ten candles; the period begins at the fourth and its tuning part ends before the eighth.
        // The closing prices are 10, 20, 30 and so on, and trading is halted at the sixth candle.
        var start = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var candles = Enumerable.Range(0, 10).Select(x => new KLine
        {
            OpenTime = start.AddHours(x), CloseTime = start.AddHours(x + 1).AddMilliseconds(-1),
            OpenPrice = 10 * x + 5, ClosePrice = 10 * (x + 1), LowPrice = 10 * x + 1, HighPrice = 10 * x + 12,
            Volume = 1,
        }).ToArray();
        candles[5] = KLine.Invalid(candles[5].OpenTime, candles[5].CloseTime);
        using var context = new BotContext(Exchange, "BTCUSDT", Hourly, null);
        using var onPrice = BotCatalog.Find("custom").Prepare(Bot("custom", ("indicator", "price")), context);
        using var onAverage = BotCatalog.Find("custom").Prepare(Bot("custom", ("period", "2")), context);

        // Act
        var market = BotOptimizer.GetMarket(onPrice, candles, null, 3, 7);
        var average = BotOptimizer.GetMarket(onAverage, candles, null, 3, 7);

        // Assert: the bot starts at the close of the candle before the period. The prices are those of the
        // candles of the tuning part with trading; what the bot watches counts from the candle before the
        // period to the last but one of the part, since it decides after a candle what it does in the next.
        Assert.AreEqual(new BotSearchMarket(4, 30, 31, 72, 30, 50), market);
        // The price against its average of two candles: 20 % above it after the third candle (30 against 25),
        // and equal to it after the candle of the halt, which repeats the price before it.
        Assert.AreEqual(market with { LowestValue = 0, HighestValue = 20 }, average);
        Assert.AreEqual(market with { CandleCount = 1, HighestPrice = 42, LowestValue = 20, HighestValue = 20 },
            BotOptimizer.GetMarket(onAverage, candles, null, 3, 4));
    }

    [TestMethod]
    public void TriedBotHasEverySearchedValueWrittenOut()
    {
        // Arrange: a network bot that was stored before it had a level to sell at sells at the level it buys at.
        var old = NetworkPreset.CreateDefinition("network.rnn", 0.55);
        old.Values.Remove(NetworkPreset.SellThreshold.Key);
        BotParameter[] parameters = [NetworkPreset.Threshold, NetworkPreset.SellThreshold];
        decimal[] start = [0.55m, 0.55m];
        var preset = BotCatalog.Find(old);

        // Act
        var same = BotOptimizer.With(old, parameters, start, [0.55m, 0.550m]);
        var higher = BotOptimizer.With(old, parameters, start, [0.6m, 0.55m]);

        // Assert: with a higher level to buy at, the level to sell at stays where it was.
        Assert.AreSame(old, same);
        Assert.AreEqual("0.55", preset.GetValue(old, NetworkPreset.SellThreshold));
        Assert.AreEqual("0.6", higher.GetValue(NetworkPreset.Threshold.Key));
        Assert.AreEqual("0.55", higher.GetValue(NetworkPreset.SellThreshold.Key));
        Assert.AreEqual("network.rnn", higher.GetValue(NetworkPreset.Network.Key));
        Assert.IsNull(old.GetValue(NetworkPreset.SellThreshold.Key));
        Assert.IsNull(preset.GetProblem(higher));
    }

    [TestMethod]
    public async Task BotThatTheBacktestCanNotTestAnyMoreIsLeftAsItWas()
    {
        // Arrange: a halt right before a period of a hundred candles. The search, which sees the candles
        // before the halt, finds a slower MACD bot; the backtest of the optimized bots begins within the halt
        // and has not enough candles left for it.
        BotDefinition[] bots =
        [
            Bot("rsi", ("period", "5")), Bot("macd", ("fast", "2"), ("slow", "3"), ("signal", "2")),
            Bot("sma", ("period", "3")),
        ];
        var request = CreateRequest(bots, haltFrom: 470, haltTo: 596);
        request = request with { ToUtc = request.FromUtc.AddHours(100) };
        var store = CreateStore();

        // Act
        var outcome = await OptimizeAsync(request, store);

        // Assert
        AssertSame(await BacktestOptimizedAsync(request, outcome, store), outcome.After);
        Assert.Contains("without trading shortly before the period", outcome.Warning);

        for (var i = 0; i < bots.Length; i++)
        {
            Assert.IsNull(outcome.Before.Bots[i].Problem);
            Assert.IsNull(outcome.After.Bots[i].Problem, outcome.After.Bots[i].Name);
            Assert.AreEqual(outcome.After.Bots[i].Tuning.TotalReturn, outcome.Bots[i].TuningReturn);
            Assert.IsGreaterThanOrEqualTo(outcome.Before.Bots[i].Tuning.TotalReturn,
                outcome.Bots[i].TuningReturn.Value);
        }

        // The bot that was put back says nothing of what the search had found for it.
        Assert.IsFalse(outcome.Bots[1].IsChanged);
        Assert.IsFalse(outcome.Bots[1].IsComplete || outcome.Bots[1].IsLocalBest);
        Assert.IsGreaterThan(1, outcome.Bots[1].Tries);
    }

    [TestMethod]
    public async Task HistoryReachesBackFarEnoughForTheSlowestTry()
    {
        // Arrange
        var request = CreateRequest([Bot("sma")]);

        // Act
        await OptimizeAsync(request);
        var forTheSearch = _requestedFrom.Single();
        _requestedFrom.Clear();
        await BacktestAsync(request);

        // Assert: a backtest of the bot as it is needs 21 candles before the period; the longest period that
        // is allowed needs 501, though the search stops at a shorter one here.
        Assert.AreEqual(request.FromUtc.AddHours(-21), _requestedFrom.Single());
        Assert.AreEqual(request.FromUtc.AddHours(-501), forTheSearch);
    }

    [TestMethod]
    [DataRow("400")]
    [DataRow("300")]
    public async Task PeriodBeyondWhatIsSearchedIsKeptOnlyIfNothingIsBetter(string period)
    {
        // Arrange: the search goes up to about 110 candles.
        var request = CreateRequest([Bot("sma", ("period", period)), Bot("sma")]);
        var store = CreateStore();

        // Act
        var outcome = await OptimizeAsync(request, store);

        // Assert: the period the bot has is one of the tries, and the best of them all is the result.
        var (present, searched) = (outcome.Before.Bots[0].Tuning.TotalReturn, outcome.Bots[1].TuningReturn.Value);
        Assert.AreEqual(GetLongestPeriod(request, outcome.After), outcome.Bots[0].Tries);
        Assert.AreEqual(Math.Max(present, searched), outcome.Bots[0].TuningReturn);
        Assert.AreEqual(present >= searched ? period : outcome.Bots[1].Optimized.GetValue("period"),
            outcome.Bots[0].Optimized.GetValue("period"));
        Assert.AreEqual(present < searched, outcome.Bots[0].IsChanged);
    }

    [TestMethod]
    public async Task TheSameOptimizationGivesTheSameResult()
    {
        // Arrange
        BotDefinition[] bots = [Bot("macd"), Bot("bollinger"), Bot("rsi"), Bot("grid"), Bot("custom"), Bot("macd")];
        var request = CreateRequest(bots);
        var store = CreateStore();

        // Act: the bots are optimized at the same time, each on its own.
        var first = await OptimizeAsync(request, store);
        var second = await OptimizeAsync(request with { Bots = bots.Reverse().ToArray() }, store);

        // Assert
        for (var i = 0; i < bots.Length; i++)
        {
            Assert.AreEqual(first.Bots[i] with { Original = null, Optimized = null },
                second.Bots[^(i + 1)] with { Original = null, Optimized = null });
            Assert.IsTrue(first.Bots[i].Optimized.IsSameAs(second.Bots[^(i + 1)].Optimized));
        }

        Assert.IsTrue(first.Bots[0].Optimized.IsSameAs(first.Bots[5].Optimized));
    }

    [TestMethod]
    public async Task ProgressIsReported()
    {
        // Arrange
        var progress = new Collector();
        var request = CreateRequest([Bot("hold"), Bot("crossover"), Bot("macd")]);

        // Act
        var outcome = await OptimizeAsync(request, progress: progress);

        // Assert
        var reports = progress.Reports;
        Assert.AreEqual(new OptimizationProgress("Updating the history of BTCUSDT…", 0, 3, 0), reports[0]);
        Assert.AreEqual("Optimizing: 0 of 3 bots done, 0 tries", reports[1].Message);
        Assert.IsTrue(reports.All(x => x.BotCount == 3));
        Assert.AreEqual(3, reports.Max(x => x.BotsDone));
        Assert.AreEqual(outcome.Bots.Sum(x => x.Tries), reports.Max(x => x.Tries));
        Assert.IsTrue(reports.Any(x => x.Message == string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"Optimizing: 3 of 3 bots done, {outcome.Bots.Sum(x => x.Tries):N0} tries")));
    }

    [TestMethod]
    public async Task CancelledOptimizationThrows()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var progress = new Collector(x =>
        {
            if (x.Tries >= 100)
                cancellation.Cancel();
        });
        var request = CreateRequest([Bot("crossover"), Bot("macd"), Bot("rsi")]);

        // Act, Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            OptimizeAsync(request, progress: progress, cancellationToken: cancellation.Token));
        Assert.IsLessThan(900, progress.Reports.Max(x => x.Tries));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            OptimizeAsync(request, cancellationToken: cancellation.Token));
    }

    [TestMethod]
    public async Task ProblemOfTheRequestIsToldBeforeAnythingIsLoaded()
    {
        // Act
        var outcome = await OptimizeAsync(CreateRequest([]));
        var wrongFee = await OptimizeAsync(CreateRequest([Bot("sma")]) with { Options = new BacktestOptions(2) });

        // Assert
        Assert.AreEqual("Add at least one bot to test.", outcome.Problem);
        Assert.Contains("fee", wrongFee.Problem);
        Assert.IsEmpty(_requestedFrom);
    }

    [TestMethod]
    public async Task BotsThatFollowANetworkAreOptimizedTogether()
    {
        // Arrange: two bots on the same network and a general bot on it, optimized at the same time.
        var (trained, _, candles) = PredictorModelStoreTest.TrainModel();
        using var model = trained;
        _listed["BTCUSDT"] = candles;
        var fileName = Path.GetFileName(new PredictorModelStore(ModelsFolder).Save(model));
        BotDefinition[] bots =
        [
            NetworkPreset.CreateDefinition(fileName, 0.55), NetworkPreset.CreateDefinition(fileName, 0.6, 0.5),
            Bot("custom", ("indicator", "network"), ("network", fileName), ("first", "0.5")), Bot("sma"),
        ];
        var request = new BacktestRequest(Exchange, "BTCUSDT", Hourly, BacktestRunner.GetFirstUnseenTime(model.Info),
            candles[^1].OpenTime.AddHours(1), Options, bots, ModelsFolder);
        var store = CreateStore();

        // Act
        var outcome = await OptimizeAsync(request, store);

        // Assert
        var after = await BacktestOptimizedAsync(request, outcome, store);
        Assert.IsNull(outcome.Problem);
        AssertSame(await BacktestAsync(request, store), outcome.Before);
        AssertSame(after, outcome.After);

        for (var i = 0; i < bots.Length; i++)
        {
            Assert.IsNull(outcome.Bots[i].SkippedBecause, $"bot {i}");
            Assert.AreEqual(after.Bots[i].Tuning.TotalReturn, outcome.Bots[i].TuningReturn);
            Assert.AreEqual(bots[i].GetValue("network"), outcome.Bots[i].Optimized.GetValue("network"));
            Assert.IsNull(BotCatalog.Find(bots[i]).GetProblem(outcome.Bots[i].Optimized));
        }

        // The two bots on the network have the same parameters to search, so they end with the same result
        // if their own values are not the best.
        Assert.IsGreaterThanOrEqualTo(outcome.Before.Bots[0].Tuning.TotalReturn, outcome.Bots[0].TuningReturn.Value);
        Assert.IsGreaterThanOrEqualTo(outcome.Before.Bots[1].Tuning.TotalReturn, outcome.Bots[1].TuningReturn.Value);
    }

    [TestMethod]
    public void PeriodsAreSearchedUpToAFifthOfTheCandles()
    {
        // Arrange
        var (sma, crossover, macd) = (BotCatalog.Find("sma"), BotCatalog.Find("crossover"), BotCatalog.Find("macd"));
        var market = new BotSearchMarket(300, 100, 80, 150, double.NaN, double.NaN);

        // Act
        var period = sma.GetSearchSpace(sma.CreateDefinition(), market).Single();
        var pair = crossover.GetSearchSpace(crossover.CreateDefinition(), market);
        var all = crossover.GetSearchSpace(crossover.CreateDefinition(), market with { CandleCount = 50000 });
        var none = sma.GetSearchSpace(sma.CreateDefinition(), market with { CandleCount = 7 }).Single();
        var three = macd.GetSearchSpace(macd.CreateDefinition(), market);

        // Assert: on a logarithmic scale, and never beyond what is allowed.
        Assert.AreEqual(new SearchDimension("period", 2, 60, 0, true), period);
        CollectionAssert.AreEqual(
            new[] { new SearchDimension("short", 1, 60, 0, true), new SearchDimension("long", 2, 60, 0, true) },
            pair.ToArray());
        CollectionAssert.AreEqual(
            new[] { new SearchDimension("short", 1, 499, 0, true), new SearchDimension("long", 2, 1000, 0, true) },
            all.ToArray());
        Assert.AreEqual(new SearchDimension("period", 2, 2, 0, true), none);
        CollectionAssert.AreEqual(new[] { "fast", "slow", "signal" }, three.Select(x => x.Key).ToArray());
        Assert.IsTrue(three.All(x => x is { Max: 60, IsLogarithmic: true }));
    }

    [TestMethod]
    public void OtherNumbersAreSearchedOverTheirAllowedValues()
    {
        // Arrange
        var market = new BotSearchMarket(1000, 100, 80, 150, double.NaN, double.NaN);
        var (bollinger, rsi, network) = (BotCatalog.Find("bollinger"), BotCatalog.Find("rsi"), BotCatalog.Find("rnn"));

        // Act, Assert: what is not a number is never searched.
        CollectionAssert.AreEqual(
            new[] { new SearchDimension("period", 2, 200, 0, true), new SearchDimension("width", 0.1m, 10, 1) },
            bollinger.GetSearchSpace(bollinger.CreateDefinition(), market).ToArray());
        CollectionAssert.AreEqual(new[]
        {
            new SearchDimension("period", 2, 200, 0, true), new SearchDimension("buy", 1, 99, 1),
            new SearchDimension("sell", 1, 99, 1),
        }, rsi.GetSearchSpace(rsi.CreateDefinition(), market).ToArray());
        CollectionAssert.AreEqual(
            new[] { new SearchDimension("threshold", 0.5m, 0.99m, 2), new SearchDimension("sell", 0.01m, 0.99m, 2) },
            network.GetSearchSpace(network.CreateDefinition(), market).ToArray());
        Assert.IsEmpty(BotCatalog.Find("hold").GetSearchSpace(Bot("hold"), market));

        foreach (var preset in BotCatalog.Presets)
            foreach (var parameter in preset.Parameters)
            {
                Assert.AreEqual(parameter.IsNumeric && parameter.Key != "steps", parameter.IsSearched, parameter.Key);
                Assert.AreEqual(parameter.Label.EndsWith("eriod", StringComparison.Ordinal), parameter.IsPeriod);
            }
    }

    [TestMethod]
    public void BoundsOfAGridAreSearchedWithinThePrices()
    {
        // Arrange: the bot starts at 100, and the prices went from 80 to 150.
        var grid = BotCatalog.Find("grid");
        var market = new BotSearchMarket(1000, 100, 80, 150, double.NaN, double.NaN);
        var cheap = new BotSearchMarket(1000, 0.002, 0.001, 0.003, double.NaN, double.NaN);

        // Act
        var percent = grid.GetSearchSpace(Bot("grid"), market);
        var prices = grid.GetSearchSpace(Bot("grid", ("units", PriceUnits.Price)), market);
        var small = grid.GetSearchSpace(Bot("grid", ("units", PriceUnits.Price)), cheap);
        var fallen = grid.GetSearchSpace(Bot("grid"), market with { LowestPrice = 1, HighestPrice = 100 });

        // Assert: a tenth of the range is added at each end, in percent of the price at the start or as
        // prices, with as many decimals as it takes to tell a thousand values apart.
        CollectionAssert.AreEqual(new[]
        {
            new SearchDimension("lower", -27, 57, 2), new SearchDimension("upper", -27, 57, 2),
            new SearchDimension("grids", 1, 100, 0),
        }, percent.ToArray());
        CollectionAssert.AreEqual(
            new[] { new SearchDimension("lower", 73, 157, 2), new SearchDimension("upper", 73, 157, 2) },
            prices.Take(2).ToArray());
        Assert.AreEqual(new SearchDimension("lower", 0.0008m, 0.0032m, 6), small[0]);

        // The lower end stays a price: not below half of the lowest one.
        Assert.AreEqual(new SearchDimension("lower", -99.5m, 9.9m, 1), fallen[0]);
    }

    [TestMethod]
    public void LevelsOfTheGeneralBotAreSearchedWithinWhatItWatches()
    {
        // Arrange: the indicator of the bot went from 20 to 80.
        var custom = BotCatalog.Find("custom");
        var market = new BotSearchMarket(1000, 100, 80, 150, 20, 80);

        // Act
        var trend = custom.GetSearchSpace(Bot("custom"), market);
        var reversion = custom.GetSearchSpace(
            Bot("custom", ("indicator", "rsi"), ("direction", "reversion"), ("steps", "4")), market);
        var onPrice = custom.GetSearchSpace(Bot("custom", ("indicator", "price"), ("units", PriceUnits.Price)), market);
        var inPercent = custom.GetSearchSpace(Bot("custom", ("indicator", "price")), market);
        var unknown = custom.GetSearchSpace(Bot("custom"), market with { LowestValue = double.NaN });
        var flat = custom.GetSearchSpace(Bot("custom"), market with { LowestValue = 80 });

        // Assert: the parameters of the indicator, then the levels; the number of steps is never searched.
        CollectionAssert.AreEqual(new[]
        {
            new SearchDimension("period", 2, 200, 0, true), new SearchDimension("first", 14, 86, 2),
            new SearchDimension("distance", 0, 72, 2),
        }, trend.ToArray());
        CollectionAssert.AreEqual(new[]
        {
            new SearchDimension("period", 2, 200, 0, true), new SearchDimension("first", 14, 86, 2),
            new SearchDimension("last", 14, 86, 2), new SearchDimension("distance", 0.01m, 72, 2),
        }, reversion.ToArray());
        CollectionAssert.AreEqual(
            new[] { new SearchDimension("first", 73, 157, 2), new SearchDimension("distance", 0, 84, 2) },
            onPrice.ToArray());
        CollectionAssert.AreEqual(
            new[] { new SearchDimension("first", -27, 57, 2), new SearchDimension("distance", 0, 84, 2) },
            inPercent.ToArray());

        // Levels on an indicator without values are left as they are.
        CollectionAssert.AreEqual(new[] { "period" }, unknown.Select(x => x.Key).ToArray());
        CollectionAssert.AreEqual(new[] { "period" }, flat.Select(x => x.Key).ToArray());
    }
}
