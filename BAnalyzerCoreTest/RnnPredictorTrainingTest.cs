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

using BAnalyzerCore;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;

namespace BAnalyzerCoreTest;

[TestClass]
public class DirectionEvaluatorTest
{
    [TestMethod]
    public void ClassificationMetricsAreComputedCorrectly()
    {
        // Arrange
        double[] pUp = [0.9, 0.2, 0.6, 0.4, 0.7];
        double[] labels = [1, 0, 0, 1, 0.5];
        double[] next = [0.03, -0.02, 0.01, 0.02, 0.0];
        double[] last = [0.01, 0.01, -0.01, -0.02, 0.01];

        // Act
        var report = DirectionEvaluator.Evaluate(pUp, labels, next, last);

        // Assert
        Assert.AreEqual(5, report.SampleCount);
        Assert.AreEqual(1, report.TieCount);
        Assert.AreEqual(0.5, report.BaseRate);
        Assert.AreEqual(2, report.Accuracy.Successes);
        Assert.AreEqual(4, report.Accuracy.Trials);
        Assert.AreEqual(0.1500, report.Accuracy.Lower, 1e-4);
        Assert.AreEqual(0.8500, report.Accuracy.Upper, 1e-4);
        Assert.AreEqual(0.5, report.BalancedAccuracy);
        Assert.AreEqual(0.5, report.MajorityAccuracy);
        // Persistence: up, up, down, down vs. actual up, down, down, up.
        Assert.AreEqual(0.5, report.PersistenceAccuracy);
        Assert.AreEqual(11.0 / 16, report.PValue, 1e-12);
        Assert.AreEqual(0.75, report.Auc, 1e-12);

        var expectedLogLoss = -(Math.Log(0.9) + Math.Log(0.8) + Math.Log(0.4) + Math.Log(0.4) +
                                0.5 * Math.Log(0.7) + 0.5 * Math.Log(0.3)) / 5;
        Assert.AreEqual(expectedLogLoss, report.LogLoss, 1e-12);
        Assert.AreEqual(Math.Log(2), report.BaselineLogLoss, 1e-12);
        Assert.AreEqual((0.01 + 0.04 + 0.36 + 0.36 + 0.04) / 5, report.Brier, 1e-12);
        Assert.AreEqual(0.2, report.BaselineBrier, 1e-12);

        var bin = report.Calibration[9];
        Assert.AreEqual(1, bin.Count);
        Assert.AreEqual(0.9, bin.MeanPredicted, 1e-12);
        Assert.AreEqual(1.0, bin.Observed);
        Assert.AreEqual(5, report.Calibration.Sum(x => x.Count));
    }

    [TestMethod]
    public void ConfidenceBucketsAreBuiltCorrectly()
    {
        // Arrange
        double[] pUp = [0.9, 0.2, 0.6, 0.4, 0.7];
        double[] labels = [1, 0, 0, 1, 0.5];
        double[] next = [0.03, -0.02, 0.01, 0.02, 0.0];

        // Act
        var report = DirectionEvaluator.Evaluate(pUp, labels, next, new double[5]);

        // Assert
        var all = report.ConfidenceBuckets[0];
        Assert.AreEqual(5, all.Count);
        Assert.AreEqual(1.0, all.Coverage);

        var tenPercent = report.ConfidenceBuckets[2];
        Assert.AreEqual(0.10, tenPercent.MinConfidence);
        Assert.AreEqual(5, tenPercent.Count, "p = 0.6 and p = 0.4 must be included");

        var fifteenPercent = report.ConfidenceBuckets[3];
        Assert.AreEqual(3, fifteenPercent.Count);
        Assert.AreEqual(0.6, fifteenPercent.Coverage, 1e-12);
        Assert.AreEqual(2, fifteenPercent.Accuracy.Successes);
        Assert.AreEqual(2, fifteenPercent.Accuracy.Trials);
        Assert.AreEqual(2, fifteenPercent.UpCount);
        Assert.AreEqual(0.015, fifteenPercent.UpMeanReturn, 1e-12);
        Assert.AreEqual(0.015, fifteenPercent.UpMedianReturn, 1e-12);
        Assert.AreEqual(1, fifteenPercent.DownCount);
        Assert.AreEqual(-0.02, fifteenPercent.DownMeanReturn, 1e-12);
    }

    [TestMethod]
    public void BacktestAccountsForPositionsAndFees()
    {
        // Act
        var backtest = DirectionEvaluator.Evaluate([0.6, 0.6, 0.4], [1, 1, 0], [0.01, 0.02, -0.01], new double[3],
            backtestThreshold: 0.55, fee: 0.001).Backtest;

        // Assert
        var c = -Math.Log(1 - 0.001);
        Assert.AreEqual(0.03 - 2 * c, backtest.LongOnlyReturn, 1e-12);
        Assert.AreEqual(2, backtest.LongOnlyTrades);
        Assert.AreEqual(0.04 - 4 * c, backtest.LongShortReturn, 1e-12);
        Assert.AreEqual(4, backtest.LongShortTrades);
        Assert.AreEqual(0.02 - 2 * c, backtest.BuyAndHoldReturn, 1e-12);
        Assert.AreEqual(backtest.LongOnlyReturn, backtest.LongOnlyCurve[^1]);
        Assert.AreEqual(0.01 - c, backtest.LongShortCurve[0], 1e-12);
    }

    [TestMethod]
    public void BinomialTailIsAccurate()
    {
        Assert.AreEqual(5.0 / 16, DirectionEvaluator.BinomialUpperTail(3, 4, 0.5), 1e-12);
        Assert.AreEqual(1.0, DirectionEvaluator.BinomialUpperTail(0, 4, 0.5));
        Assert.AreEqual(0.0284439668, DirectionEvaluator.BinomialUpperTail(60, 100, 0.5), 1e-9);
        Assert.IsLessThan(1e-100, DirectionEvaluator.BinomialUpperTail(9000, 10000, 0.5));
    }

    [TestMethod]
    public void AucIsCorrectForManySamples()
    {
        // Arrange: the square of the number of positives does not fit into an integer.
        const int count = 200_000;
        var scores = Enumerable.Range(0, count).Select(i => (double)i).ToArray();

        // Act / Assert
        Assert.AreEqual(1.0, DirectionEvaluator.Auc(scores, scores.Select(x => x >= count / 2).ToArray()), 1e-9);
        Assert.AreEqual(0.5, DirectionEvaluator.Auc(scores, scores.Select(x => x % 2 == 0).ToArray()), 1e-4);
    }

    [TestMethod]
    public void RocCurveIsConsistentWithAuc()
    {
        // Arrange (rounded scores produce ties)
        var random = new Random(3);
        var scores = Enumerable.Range(0, 200).Select(_ => Math.Round(random.NextDouble(), 1)).ToArray();
        var positives = scores.Select(s => random.NextDouble() < s).ToArray();

        // Act
        var (fpr, tpr) = DirectionEvaluator.RocCurve(scores, positives);

        // Assert
        Assert.AreEqual(0.0, fpr[0]);
        Assert.AreEqual(0.0, tpr[0]);
        Assert.AreEqual(1.0, fpr[^1]);
        Assert.AreEqual(1.0, tpr[^1]);
        var area = Enumerable.Range(1, fpr.Length - 1).Sum(i => (fpr[i] - fpr[i - 1]) * (tpr[i] + tpr[i - 1]) / 2);
        Assert.AreEqual(DirectionEvaluator.Auc(scores, positives), area, 1e-12);
        Assert.HasCount(0, DirectionEvaluator.RocCurve([0.3, 0.6], [true, true]).FalsePositiveRates);
    }
}

[TestClass]
public class ModelEvaluatorTest
{
    [TestMethod]
    public void SeriesPredictionsMatchSingleStepPredictions()
    {
        // Arrange
        var (model, _, candles) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        candles[150] = KLine.Invalid(candles[150].OpenTime, candles[150].CloseTime);

        // Act
        var series = model.PredictSeries(candles);

        // Assert
        for (var t = 0; t < candles.Count; t++)
        {
            var single = model.PredictNext(candles.Take(t + 1).ToList());

            if (single.HasValue)
                Assert.AreEqual(single.Value, series[t], 1e-12, $"t = {t}");
            else
                Assert.IsTrue(double.IsNaN(series[t]), $"t = {t}");
        }

        Assert.IsTrue(double.IsNaN(series[150 + model.Info.RequiredCandles - 1]));
        Assert.IsFalse(double.IsNaN(series[150 + model.Info.RequiredCandles]));
    }

    [TestMethod]
    public void AuxiliaryPredictionsAreConsistentAcrossPaths()
    {
        // Arrange
        var (model, data, candles, auxiliary) = PredictorModelStoreTest.TrainAuxiliaryModel();
        using var owner = model;

        // Act
        var series = model.PredictSeries(candles, auxiliary);

        // Assert: batched, single-step and dataset predictions agree.
        for (var t = 0; t < candles.Count; t++)
        {
            var single = model.PredictNext(candles.Take(t + 1).ToList(), auxiliary);

            if (single.HasValue)
                Assert.AreEqual(single.Value, series[t], 1e-12, $"t = {t}");
            else
                Assert.IsTrue(double.IsNaN(series[t]), $"t = {t}");
        }

        foreach (var segment in new[] { data.Train, data.Validation, data.Test })
        {
            var expected = RnnTrainer.Evaluate(model.Net, data, segment);
            var actual = ModelEvaluator.Evaluate(model, candles, segment.Begin, segment.End, auxiliary);
            Assert.AreEqual(segment.Count, actual.Count);
            Assert.AreEqual(expected.LogLoss, actual.Report.LogLoss, 1e-12);
        }

        // Before the listing of the auxiliary coin and around its gap nothing can be predicted.
        Assert.IsTrue(double.IsNaN(series[20]));
        Assert.IsTrue(double.IsNaN(series[170 + 4]));
    }

    [TestMethod]
    public void RangeEvaluationReproducesSegmentEvaluation()
    {
        // Arrange
        var (model, data, candles) = PredictorModelStoreTest.TrainModel();
        using var owner = model;

        foreach (var segment in new[] { data.Train, data.Validation, data.Test })
        {
            // Act
            var expected = RnnTrainer.Evaluate(model.Net, data, segment);
            var actual = ModelEvaluator.Evaluate(model, candles, segment.Begin, segment.End);

            // Assert
            Assert.AreEqual(segment.Count, actual.Count);
            Assert.AreEqual(expected.Accuracy, actual.Report.Accuracy);
            Assert.AreEqual(expected.LogLoss, actual.Report.LogLoss, 1e-12);
            Assert.AreEqual(expected.PValue, actual.Report.PValue, 1e-12);
            Assert.AreEqual(expected.Auc, actual.Report.Auc, 1e-12);
            CollectionAssert.AreEqual(segment.GetLabels(), actual.Labels);
            CollectionAssert.AreEqual(segment.GetLastReturns(), actual.LastReturns);
            Assert.AreEqual(segment.TargetOpenTime(0), candles[actual.TargetIndices[0]].OpenTime);
        }
    }
}

[TestClass]
public class RnnTrainerTest
{
    /// <summary>
    /// Synchronous progress receiver.
    /// </summary>
    private sealed class SyncProgress(Action<TrainingProgress> action) : IProgress<TrainingProgress>
    {
        public void Report(TrainingProgress value) => action(value);
    }

    /// <summary>
    /// Returns hourly candles going alternately up and down.
    /// </summary>
    private static List<KLine> AlternatingCandles(int count)
    {
        var random = new Random(7);
        var result = new List<KLine>();
        var close = 100.0;
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        for (var i = 0; i < count; i++)
        {
            var open = close;
            close = open * (i % 2 == 0 ? 1 + 0.01 * (0.5 + random.NextDouble()) : 1 - 0.01 * (0.5 + random.NextDouble()));
            result.Add(new KLine
            {
                OpenTime = start.AddHours(i),
                CloseTime = start.AddHours(i + 1).AddMilliseconds(-1),
                OpenPrice = open,
                ClosePrice = close,
                HighPrice = Math.Max(open, close) * 1.001,
                LowPrice = Math.Min(open, close) * 0.999,
                Volume = 10 + random.NextDouble(),
            });
        }

        return result;
    }

    private static readonly FeatureExtractor Extractor = new(FeatureSet.Core, 3);

    private static PredictionDataset AlternatingDataset(int count = 600) =>
        DatasetBuilder.Build(AlternatingCandles(count), Extractor, new DatasetOptions(4));

    private static readonly TrainingOptions FastOptions = new()
    {
        HiddenLayers = [8], LearningRate = 0.1, BatchSize = 16, MaxEpochs = 15, EarlyStopPatience = 15,
    };

    [TestMethod]
    public async Task LearnsAlternatingSeries()
    {
        // Arrange
        var data = AlternatingDataset();

        // Act
        var result = await RnnTrainer.TrainAsync(data, FastOptions, null, CancellationToken.None);

        // Assert
        Assert.IsTrue(result.HasNet);
        Assert.IsGreaterThan(0.95, result.TestReport.Accuracy.Value);
        Assert.IsGreaterThan(0.5, result.TestReport.LogLossSkill);
        Assert.IsLessThan(1e-6, result.TestReport.PValue);
        Assert.IsTrue(result.Epochs.Any(x => x.IsBest));
        Assert.AreEqual(result.Epochs.Where(x => x.IsBest).Max(x => x.Epoch), result.BestEpoch);
        Assert.AreEqual(result.Epochs.Min(x => x.ValidationLoss), result.ValidationReport.LogLoss, 1e-9);
    }

    [TestMethod]
    public void TrainingIsDeterministic()
    {
        // Arrange
        var data = AlternatingDataset(300);
        var options = FastOptions with { MaxEpochs = 3 };

        // Act
        var first = RnnTrainer.Train(data, options, null, CancellationToken.None);
        var second = RnnTrainer.Train(data, options, null, CancellationToken.None);

        // Assert
        CollectionAssert.AreEqual(first.Epochs.Select(x => x.ValidationLoss).ToArray(),
            second.Epochs.Select(x => x.ValidationLoss).ToArray());
        CollectionAssert.AreEqual(first.BestNet, second.BestNet);
    }

    [TestMethod]
    public async Task CancellationKeepsBestNet()
    {
        // Arrange
        var data = AlternatingDataset(300);
        using var cts = new CancellationTokenSource();
        EpochReport firstEpoch = null;
        var progress = new SyncProgress(p =>
        {
            if (p.EpochReport == null) return;
            firstEpoch ??= p.EpochReport;
            cts.Cancel();
        });

        // Act
        var result = await RnnTrainer.TrainAsync(data, FastOptions, progress, cts.Token);

        // Assert
        Assert.AreEqual(TrainingStopReason.Cancelled, result.StopReason);
        Assert.HasCount(1, result.Epochs);
        Assert.AreEqual(1, result.BestEpoch);
        Assert.IsTrue(result.HasNet);
        Assert.AreEqual(firstEpoch.ValidationLoss, result.ValidationReport.LogLoss, 1e-9);
    }

    [TestMethod]
    public void CancellationBeforeFirstEpochGivesNoNet()
    {
        var result = RnnTrainer.Train(AlternatingDataset(300), FastOptions, null, new CancellationToken(true));
        Assert.AreEqual(TrainingStopReason.Cancelled, result.StopReason);
        Assert.IsFalse(result.HasNet);
        Assert.IsNull(result.TestReport);
    }
}

[TestClass]
public class PredictorModelStoreTest
{
    private string _folder;

    [TestInitialize]
    public void Initialize() => _folder = Path.Combine(Path.GetTempPath(), "RnnModelTest_" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    internal static (PredictorModel Model, PredictionDataset Data, List<KLine> Candles) TrainModel()
    {
        var candles = PredictionDatasetTest.RandomCandles(300);
        var extractor = new FeatureExtractor(FeatureSet.Core | FeatureSet.Calendar, 4);
        var data = DatasetBuilder.Build(candles, extractor, new DatasetOptions(5));
        var options = new TrainingOptions { HiddenLayers = [6], MaxEpochs = 1 };
        var result = RnnTrainer.Train(data, options, null, CancellationToken.None);
        var model = PredictorModel.Create(result, data, extractor, options, "Binance", "btcusdt",
            new TimeGranularity("1h", 3600), new DateTime(2026, 5, 6, 7, 8, 9, DateTimeKind.Utc));
        return (model, data, candles);
    }

    internal static (PredictorModel Model, PredictionDataset Data, List<KLine> Candles, List<KLine> Auxiliary) TrainAuxiliaryModel()
    {
        var candles = PredictionDatasetTest.RandomCandles(300);
        var auxiliary = PredictionDatasetTest.RandomCandles(300, seed: 5).Skip(20).ToList();
        auxiliary[150] = KLine.Invalid(auxiliary[150].OpenTime, auxiliary[150].CloseTime);
        var extractor = new FeatureExtractor(FeatureSet.Core | FeatureSet.Auxiliary, 4);
        var data = DatasetBuilder.Build(candles, extractor, new DatasetOptions(5), auxiliary);
        var options = new TrainingOptions { HiddenLayers = [6], MaxEpochs = 1 };
        var result = RnnTrainer.Train(data, options, null, CancellationToken.None);
        var model = PredictorModel.Create(result, data, extractor, options, "Binance", "solusdt",
            new TimeGranularity("1h", 3600), new DateTime(2026, 5, 6, 7, 8, 9, DateTimeKind.Utc), "btcusdt");
        return (model, data, candles, auxiliary);
    }

    [TestMethod]
    public void AuxiliaryModelRoundTripsAndRequiresAuxiliaryCandles()
    {
        // Arrange
        var (model, _, candles, auxiliary) = TrainAuxiliaryModel();
        using var owner = model;
        var store = new PredictorModelStore(_folder);

        // Act
        var path = store.Save(model);
        using var loaded = PredictorModelStore.Load(path);

        // Assert
        Assert.AreEqual("SOLUSDT+BTCUSDT_1h_Binance_20260506-070809.rnnmodel", Path.GetFileName(path));
        Assert.AreEqual("BTCUSDT", loaded.Info.AuxiliarySymbol);
        Assert.IsTrue(loaded.Info.HasAuxiliary);
        Assert.AreEqual(model.PredictNext(candles, auxiliary), loaded.PredictNext(candles, auxiliary));
        Assert.Throws<ArgumentException>(() => loaded.PredictNext(candles));
        Assert.Throws<ArgumentException>(() => loaded.PredictSeries(candles));

        // The description must not lose the auxiliary symbol while the features need it.
        store.UpdateInfo(path, loaded.Info with { AuxiliarySymbol = null });
        Assert.Throws<InvalidDataException>(() => PredictorModelStore.Load(path));
    }

    [TestMethod]
    public void ModelRoundTripsAndPredictsConsistentlyWithDataset()
    {
        // Arrange
        var (model, data, candles) = TrainModel();
        using var owner = model;
        var store = new PredictorModelStore(_folder);

        // Act
        var path = store.Save(model);
        var entries = store.List();
        using var loaded = PredictorModelStore.Load(path);

        // Assert
        Assert.AreEqual("BTCUSDT_1h_Binance_20260506-070809.rnnmodel", Path.GetFileName(path));
        Assert.HasCount(1, entries);
        Assert.AreEqual(model.Info.Id, entries[0].Info.Id);
        Assert.AreEqual(model.Info.Id, loaded.Info.Id);
        Assert.AreEqual(3600, loaded.Info.Granularity.Seconds);
        Assert.AreEqual(FeatureSet.Core | FeatureSet.Calendar, loaded.Info.FeatureSet);
        CollectionAssert.AreEqual(model.Info.Normalizer.Mean, loaded.Info.Normalizer.Mean);
        Assert.AreEqual(model.Info.TestReport.LogLoss, loaded.Info.TestReport.LogLoss);
        Assert.AreEqual(model.Info.TestReport.Accuracy, loaded.Info.TestReport.Accuracy);
        Assert.AreEqual(data.Test.Count, loaded.Info.Test.Count);

        // The "live" path must give exactly the same predictions as the dataset path.
        var expected = RnnTrainer.Predict(loaded.Net, data, data.Test);

        for (var s = 0; s < data.Test.Count; s += 7)
        {
            var t = data.Test.EndIndex(s);
            var actual = loaded.PredictNext(candles.Take(t + 1).ToList());
            Assert.AreEqual(expected[s], actual.Value, 1e-12, $"Sample {s}");
            Assert.AreEqual(model.PredictNext(candles.Take(t + 1).ToList()), actual);
        }

        // Not enough valid candles
        Assert.IsNull(loaded.PredictNext(candles.Take(loaded.Info.RequiredCandles - 1).ToList()));
        var broken = candles.Take(200).ToList();
        broken[^3] = KLine.Invalid(broken[^3].OpenTime, broken[^3].CloseTime);
        Assert.IsNull(loaded.PredictNext(broken));

        // A second save of the same model gets a different name.
        Assert.AreNotEqual(path, store.Save(model));
    }

    [TestMethod]
    public void ModelOfDifferentPrecisionIsRefused()
    {
        // Arrange
        var (model, _, _) = TrainModel();
        using var owner = model;
        var store = new PredictorModelStore(_folder);
        var path = store.Save(model);

        // Act
        store.UpdateInfo(path, model.Info with { NativeSinglePrecision = !Rnn.IsNativeSinglePrecision, Note = "x" });

        // Assert
        Assert.AreEqual("x", store.List()[0].Info.Note);
        Assert.Throws<InvalidOperationException>(() => PredictorModelStore.Load(path));
    }

    [TestMethod]
    public void CorruptedFilesAreSkippedAndReported()
    {
        // Arrange
        Directory.CreateDirectory(_folder);
        var garbage = Path.Combine(_folder, "garbage" + PredictorModelStore.Extension);
        File.WriteAllText(garbage, "not a zip");

        var (model, _, _) = TrainModel();
        using var owner = model;
        var store = new PredictorModelStore(_folder);
        var path = store.Save(model);
        var truncated = Path.Combine(_folder, "truncated" + PredictorModelStore.Extension);
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(truncated, bytes.AsSpan(0, bytes.Length / 2).ToArray());

        // Act
        var entries = store.List();

        // Assert
        Assert.HasCount(1, entries);
        Assert.AreEqual(path, entries[0].FilePath);
        Assert.Throws<InvalidDataException>(() => PredictorModelStore.Load(garbage));
        Assert.Throws<InvalidDataException>(() => PredictorModelStore.Load(truncated));
    }
}
