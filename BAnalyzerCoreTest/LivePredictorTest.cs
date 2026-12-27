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

using System.Xml.Linq;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;

namespace BAnalyzerCoreTest;

[TestClass]
public class LivePredictorTest
{
    private sealed class ManualTimeProvider(DateTime utcNow) : TimeProvider
    {
        public DateTime UtcNow { get; set; } = utcNow;

        public override DateTimeOffset GetUtcNow() => new(UtcNow, TimeSpan.Zero);
    }

    /// <summary>
    /// Candle source backed by <see cref="FakeKLineExchange"/> (whose closed candles always go up by one).
    /// </summary>
    private sealed class FakeCandleSource(FakeKLineExchange exchange) : ICandleSource
    {
        public bool Fail { get; set; }

        /// <summary>Requests of older candles fail.</summary>
        public DateTime FailBefore { get; set; }

        /// <summary>Begins of the requested ranges.</summary>
        public List<DateTime> Requests { get; } = [];

        public Task<(IReadOnlyList<KLine> Candles, bool Success)> GetClosedCandlesAsync(DateTime from, DateTime now,
            CancellationToken cancellationToken)
        {
            exchange.Now = now;
            Requests.Add(from);
            IReadOnlyList<KLine> candles = exchange.Expected(from).Where(x => x.CloseTime < now).ToArray();
            return Task.FromResult((candles, !Fail && from >= FailBefore));
        }
    }

    private static readonly DateTime Listing = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private string _folder;

    [TestInitialize]
    public void Initialize() => _folder = Path.Combine(Path.GetTempPath(), "LivePredictorTest_" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private PredictionJournal CreateJournal(PredictorModel model) =>
        PredictionJournal.Load(PredictionJournal.GetFilePath(_folder, model.Info.Id), model.Info.Id);

    [TestMethod]
    public async Task EachCandleIsPredictedOnceFromClosedCandlesAndResolvedWhenItCloses()
    {
        // Arrange
        var (model, _, _) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        var start = Listing.AddHours(100).AddMinutes(30);
        var exchange = new FakeKLineExchange(Listing, start);
        var time = new ManualTimeProvider(start);
        var journal = CreateJournal(model);
        await using var predictor = new LivePredictor(model, new FakeCandleSource(exchange), journal, time);

        // Act: the candle opened at 100 h is forming, the one opened at 99 h is the last closed one.
        var first = await predictor.UpdateAsync(CancellationToken.None);

        // Assert
        var closed = exchange.Expected(Listing).Where(x => x.CloseTime < start).ToList();
        Assert.IsTrue(first.IsNew);
        Assert.IsNull(first.Message);
        Assert.AreEqual(Listing.AddHours(100), first.Prediction.ForCandleOpenUtc);
        Assert.AreEqual(Listing.AddHours(99), first.Candles[^1].OpenTime);
        Assert.AreEqual(closed[^1].ClosePrice, first.Prediction.CloseAtPrediction);
        Assert.AreEqual(model.PredictNext(closed).Value, first.Prediction.PUp, 1e-12);
        Assert.AreEqual(model.Info.Id, first.Prediction.ModelId);

        // Act: the same candle is still forming.
        time.UtcNow = start.AddMinutes(20);
        var second = await predictor.UpdateAsync(CancellationToken.None);

        // Assert
        Assert.IsFalse(second.IsNew);
        Assert.AreEqual(first.Prediction, second.Prediction);
        Assert.HasCount(0, second.Resolved);
        Assert.HasCount(1, journal.Pending);

        // Act: the predicted candle has closed.
        time.UtcNow = Listing.AddHours(101).AddSeconds(5);
        var third = await predictor.UpdateAsync(CancellationToken.None);

        // Assert
        Assert.IsTrue(third.IsNew);
        Assert.AreEqual(Listing.AddHours(101), third.Prediction.ForCandleOpenUtc);
        Assert.HasCount(1, third.Resolved);
        var resolved = third.Resolved[0];
        Assert.AreEqual(first.Prediction, resolved.Prediction);
        Assert.AreEqual(Math.Log(201.0 / 200.0), resolved.ActualReturn, 1e-12);
        Assert.AreEqual(1.0, resolved.Label);
        Assert.AreEqual(first.Prediction.PredictsUp, resolved.Correct);

        var reloaded = CreateJournal(model);
        Assert.HasCount(1, reloaded.Pending);
        Assert.AreEqual(third.Prediction, reloaded.Pending[0]);
        Assert.HasCount(1, reloaded.Resolved);
        Assert.AreEqual(resolved, reloaded.Resolved[0]);
    }

    [TestMethod]
    public async Task GapsPreventPredictionsAndMissingCandlesGetUndefinedLabels()
    {
        // Arrange
        var (model, _, _) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        var start = Listing.AddHours(100).AddMinutes(30);
        var exchange = new FakeKLineExchange(Listing, start);
        var time = new ManualTimeProvider(start);
        var source = new FakeCandleSource(exchange);
        var journal = CreateJournal(model);
        await using var predictor = new LivePredictor(model, source, journal, time);
        var first = await predictor.UpdateAsync(CancellationToken.None);

        // Act: the predicted candle turns out to be missing on the exchange.
        exchange.Downtime.Add(Listing.AddHours(100));
        time.UtcNow = Listing.AddHours(101).AddSeconds(5);
        var second = await predictor.UpdateAsync(CancellationToken.None);

        // Assert
        Assert.IsTrue(first.IsNew);
        Assert.HasCount(1, second.Resolved);
        Assert.IsTrue(double.IsNaN(second.Resolved[0].Label));
        Assert.IsNull(second.Resolved[0].Correct);
        Assert.IsNull(second.Prediction);
        Assert.IsNotNull(second.Message);
        Assert.HasCount(0, journal.Pending);
        Assert.IsNull(journal.GetLiveReport());

        // Act: the exchange can't be reached.
        source.Fail = true;
        var third = await predictor.UpdateAsync(CancellationToken.None);

        // Assert
        Assert.IsTrue(third.Message.StartsWith("Failed to bring the data up to date"), third.Message);
    }

    [TestMethod]
    public async Task ExpiredPredictionsAreResolvedWithUndefinedLabels()
    {
        // Arrange
        var (model, _, _) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        var start = Listing.AddHours(100).AddMinutes(30);
        var time = new ManualTimeProvider(start);
        var source = new FakeCandleSource(new FakeKLineExchange(Listing, start));
        var journal = CreateJournal(model);
        await using var predictor = new LivePredictor(model, source, journal, time, historyCandles: 200);
        var first = await predictor.UpdateAsync(CancellationToken.None);

        // Act: the application was not running for a long time.
        time.UtcNow = start.AddHours(LivePredictor.MaxResolveLookbackCandles + 1);
        var second = await predictor.UpdateAsync(CancellationToken.None);

        // Assert
        Assert.HasCount(1, second.Resolved);
        Assert.AreEqual(first.Prediction, second.Resolved[0].Prediction);
        Assert.IsTrue(double.IsNaN(second.Resolved[0].Label));
        Assert.IsNull(second.Resolved[0].Correct);
        Assert.AreEqual(time.UtcNow.AddHours(-200), source.Requests[1], "Expired predictions must not extend the history");
        Assert.IsNull(journal.GetLiveReport());
        Assert.HasCount(1, CreateJournal(model).Pending);
    }

    [TestMethod]
    public async Task FailedRefreshNeitherResolvesNorPredicts()
    {
        // Arrange
        var (model, _, _) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        var start = Listing.AddHours(100).AddMinutes(30);
        var time = new ManualTimeProvider(start);
        var source = new FakeCandleSource(new FakeKLineExchange(Listing, start));
        var journal = CreateJournal(model);
        await using var predictor = new LivePredictor(model, source, journal, time);
        var first = await predictor.UpdateAsync(CancellationToken.None);

        // Act: the predicted candle has closed, but the data can't be refreshed.
        source.Fail = true;
        time.UtcNow = Listing.AddHours(101).AddSeconds(5);
        var failed = await predictor.UpdateAsync(CancellationToken.None);

        // Assert
        Assert.IsNotNull(failed.Message);
        Assert.IsFalse(failed.IsNew);
        Assert.HasCount(0, failed.Resolved);
        Assert.AreEqual(first.Prediction, failed.Prediction);
        Assert.HasCount(1, journal.Pending);

        // Act: the data can be refreshed again.
        source.Fail = false;
        var recovered = await predictor.UpdateAsync(CancellationToken.None);

        // Assert
        Assert.HasCount(1, recovered.Resolved);
        Assert.IsTrue(recovered.IsNew);
        Assert.AreEqual(Listing.AddHours(101), recovered.Prediction.ForCandleOpenUtc);
    }

    [TestMethod]
    public async Task AuxiliaryCandleMustBeAvailableBeforePredicting()
    {
        // Arrange: the auxiliary exchange has not published the candle of hour 99 yet.
        var (model, _, _, _) = PredictorModelStoreTest.TrainAuxiliaryModel();
        using var owner = model;
        var start = Listing.AddHours(100).AddMinutes(30);
        var time = new ManualTimeProvider(start);
        var targetExchange = new FakeKLineExchange(Listing, start);
        var auxiliaryExchange = new FakeKLineExchange(Listing.AddHours(-500), start);
        auxiliaryExchange.Downtime.Add(Listing.AddHours(99));
        var journal = CreateJournal(model);
        await using var predictor = new LivePredictor(model, new FakeCandleSource(targetExchange), journal, time,
            auxiliarySource: new FakeCandleSource(auxiliaryExchange));

        // Act
        var first = await predictor.UpdateAsync(CancellationToken.None);
        auxiliaryExchange.Downtime.Clear();
        time.UtcNow = start.AddSeconds(20);
        var second = await predictor.UpdateAsync(CancellationToken.None);

        // Assert
        Assert.IsNull(first.Prediction);
        Assert.IsTrue(first.Message.Contains("BTCUSDT"), first.Message);
        Assert.IsTrue(second.IsNew);
        Assert.AreEqual(Listing.AddHours(100), second.Prediction.ForCandleOpenUtc);
        var closed = targetExchange.Expected(Listing).Where(x => x.CloseTime < start).ToList();
        var auxiliaryClosed = auxiliaryExchange.Expected(Listing.AddHours(-500)).Where(x => x.CloseTime < start).ToList();
        Assert.AreEqual(model.PredictNext(closed, auxiliaryClosed).Value, second.Prediction.PUp, 1e-12);
        Assert.Throws<ArgumentException>(() => new LivePredictor(model, new FakeCandleSource(targetExchange), journal, time));
    }

    [TestMethod]
    public async Task ConfidenceIsCorrectedByTheOutcomesAfterTheTrainingPeriod()
    {
        // Arrange: more than enough outcomes since the beginning of the validation period.
        var (model, _, _) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        var start = new DateTime(2026, 7, 1, 0, 30, 0, DateTimeKind.Utc);
        var exchange = new FakeKLineExchange(Listing, start);
        var time = new ManualTimeProvider(start);
        var source = new FakeCandleSource(exchange);
        var journal = CreateJournal(model);
        await using var predictor = new LivePredictor(model, source, journal, time);

        // Act
        var first = (await predictor.UpdateAsync(CancellationToken.None)).Prediction;

        // Assert
        var closed = exchange.Expected(Listing).Where(x => x.CloseTime < start).ToArray();
        var outcomes = ModelEvaluator.Evaluate(model, closed, model.Info.Validation.Begin, start);
        var expected = ConfidenceCorrection.FitBefore(start, outcomes);
        Assert.IsGreaterThan(ConfidenceCorrection.MinSampleCount, expected.SampleCount);
        Assert.AreEqual(model.PredictNext(closed).Value, first.PUp, 1e-12);
        Assert.AreEqual(expected.Slope, first.CorrectionSlope.Value, 1e-9);
        Assert.AreEqual(expected.Apply(first.PUp), first.CorrectedPUp.Value, 1e-9);
        Assert.HasCount(2, source.Requests);
        Assert.AreEqual(model.Info.Validation.Begin - TimeSpan.FromHours(model.Info.RequiredCandles + 1), source.Requests[1]);

        // Act: the same correction is used until the next refit.
        time.UtcNow = start.AddHours(1);
        var second = (await predictor.UpdateAsync(CancellationToken.None)).Prediction;
        var requestCount = source.Requests.Count;
        time.UtcNow = start + ConfidenceCorrection.RefitInterval;
        var third = (await predictor.UpdateAsync(CancellationToken.None)).Prediction;

        // Assert
        Assert.AreEqual(3, requestCount);
        Assert.AreEqual(first.CorrectionSlope, second.CorrectionSlope);
        Assert.HasCount(5, source.Requests);
        Assert.IsNotNull(third.CorrectedPUp);

        var (raw, corrected) = journal.GetCorrectionReports();
        Assert.AreEqual(2, raw.SampleCount);
        Assert.AreEqual(raw.Accuracy, corrected.Accuracy);
        Assert.AreEqual((DirectionEvaluator.CrossEntropy(first.CorrectedPUp.Value, 1) + DirectionEvaluator.CrossEntropy(second.CorrectedPUp.Value, 1)) / 2,
            corrected.LogLoss, 1e-12);
        Assert.AreEqual(journal.Resolved[0], CreateJournal(model).Resolved[0]);
    }

    [TestMethod]
    public async Task PredictionsAreMadeWithoutCorrectionIfItsHistoryIsNotAvailable()
    {
        // Arrange
        var (model, _, _) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        var start = new DateTime(2026, 7, 1, 0, 30, 0, DateTimeKind.Utc);
        var time = new ManualTimeProvider(start);
        var source = new FakeCandleSource(new FakeKLineExchange(Listing, start)) { FailBefore = start.AddHours(-1_000) };
        await using var predictor = new LivePredictor(model, source, CreateJournal(model), time);

        // Act
        var first = await predictor.UpdateAsync(CancellationToken.None);
        source.FailBefore = DateTime.MinValue;
        time.UtcNow = start.AddHours(1);
        var second = await predictor.UpdateAsync(CancellationToken.None);

        // Assert
        Assert.IsTrue(first.IsNew);
        Assert.IsNull(first.Prediction.CorrectedPUp);
        Assert.IsNull(first.Prediction.CorrectionSlope);
        Assert.IsNotNull(second.Prediction.CorrectedPUp, "The correction has to be tried again");
    }

    [TestMethod]
    public void JournalWithoutCorrectedProbabilitiesCanBeRead()
    {
        // Arrange: a journal in the format used before the correction was introduced.
        var modelId = Guid.NewGuid();
        var path = PredictionJournal.GetFilePath(_folder, modelId);
        var journal = PredictionJournal.Load(path, modelId);

        for (var i = 0; i < 2; i++)
            journal.Add(new LivePrediction { ModelId = modelId, ForCandleOpenUtc = Listing.AddHours(i), PUp = 0.6, CorrectedPUp = 0.55, CorrectionSlope = 0.5 });

        journal.Resolve(journal.Pending[0], 0.01, 1, Listing);
        journal.Save();
        var document = XDocument.Load(path);
        var added = document.Descendants().Where(x => x.Name.LocalName is "CorrectedPUp" or "CorrectionSlope").ToArray();
        added.Remove();
        document.Save(path);

        // Act
        var reloaded = PredictionJournal.Load(path, modelId);

        // Assert
        Assert.HasCount(4, added);
        Assert.AreEqual(0.6, reloaded.Pending[0].PUp);
        Assert.IsNull(reloaded.Pending[0].CorrectedPUp);
        Assert.AreEqual(1, reloaded.GetLiveReport().SampleCount);
        Assert.AreEqual((null, null), reloaded.GetCorrectionReports());
    }

    [TestMethod]
    public void DriftIsFlaggedWhenLiveAccuracyIsSignificantlyBelowTestAccuracy()
    {
        // Arrange
        var modelId = Guid.NewGuid();
        var journal = PredictionJournal.Load(PredictionJournal.GetFilePath(_folder, modelId), modelId);
        var test = DirectionEvaluator.Evaluate([0.7, 0.7, 0.3, 0.3, 0.7], [1, 1, 0, 0, 0], [0.1, 0.1, -0.1, -0.1, -0.1], [0, 0, 0, 0, 0]);

        void AddWrongPredictions(int count)
        {
            for (var i = 0; i < count; i++)
            {
                var prediction = new LivePrediction { ModelId = modelId, ForCandleOpenUtc = Listing.AddHours(journal.Resolved.Count), PUp = 0.7, CloseAtPrediction = 100 };
                journal.Add(prediction);
                journal.Resolve(prediction, -0.01, 0, Listing);
            }
        }

        // Act & Assert
        AddWrongPredictions(PredictionJournal.MinDriftTrials - 1);
        Assert.IsFalse(PredictionJournal.IsDrifting(journal.GetLiveReport(), test));
        AddWrongPredictions(1);
        Assert.IsTrue(PredictionJournal.IsDrifting(journal.GetLiveReport(), test));
        Assert.AreEqual(0.0, journal.GetLiveReport().Accuracy.Value);
        Assert.Throws<InvalidOperationException>(() => journal.Add(journal.Resolved[0].Prediction));

        journal.Save();
        Assert.HasCount(PredictionJournal.MinDriftTrials, PredictionJournal.Load(journal.FilePath, modelId).Resolved);
        Assert.Throws<InvalidDataException>(() => PredictionJournal.Load(journal.FilePath, Guid.NewGuid()));
    }

    [TestMethod]
    public void ImpliedMoveUsesTheMostSpecificBucketWithEnoughSamples()
    {
        // Arrange
        ConfidenceBucket[] buckets =
        [
            new() { MinConfidence = 0, UpCount = 100, UpMeanReturn = 0.001, UpMedianReturn = 0.0005, DownCount = 80, DownMeanReturn = -0.002 },
            new() { MinConfidence = 0.05, UpCount = 40, UpMeanReturn = 0.003, UpMedianReturn = 0.002, DownCount = 10, DownMeanReturn = -0.004 },
            new() { MinConfidence = 0.1, UpCount = 5, UpMeanReturn = 0.01, DownCount = 1, DownMeanReturn = -0.01 },
        ];

        // Act
        var up = ImpliedMove.FromBuckets(buckets, 0.62);
        var down = ImpliedMove.FromBuckets(buckets, 0.38);
        var weak = ImpliedMove.FromBuckets(buckets, 0.52);

        // Assert
        Assert.AreEqual(0.05, up.MinConfidence);
        Assert.AreEqual(40, up.SampleCount);
        Assert.AreEqual(0.003, up.MeanReturn);
        Assert.AreEqual(0.0, down.MinConfidence);
        Assert.AreEqual(-0.002, down.MeanReturn);
        Assert.AreEqual(0.0, weak.MinConfidence);
        Assert.IsNull(ImpliedMove.FromBuckets(buckets, 0.62, minSamples: 1_000));
    }

    [TestMethod]
    public async Task LiveLoopUpdatesUntilStopped()
    {
        // Arrange
        var (model, _, _) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        var start = Listing.AddHours(100).AddMinutes(30);
        var time = new ManualTimeProvider(start);
        await using var predictor = new LivePredictor(model, new FakeCandleSource(new FakeKLineExchange(Listing, start)),
            CreateJournal(model), time);
        var updated = new TaskCompletionSource<LiveUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);
        predictor.Updated += (_, update) => updated.TrySetResult(update);

        // Act
        predictor.Start(TimeSpan.FromMilliseconds(20));
        var update = await updated.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await predictor.StopAsync();

        // Assert
        Assert.IsTrue(update.IsNew);
        Assert.IsFalse(predictor.IsRunning);
    }
}
