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

using System.Threading.Channels;
using System.Xml.Linq;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;

namespace BAnalyzerCoreTest;

[TestClass]
public class LivePredictorTest
{
    /// <summary>
    /// Candle source backed by <see cref="FakeKLineExchange"/> (whose closed candles always go up by one).
    /// </summary>
    private sealed class FakeCandleSource(FakeKLineExchange exchange) : ICandleSource
    {
        public bool Fail { get; set; }

        /// <summary>Error thrown by every request ("null" if none).</summary>
        public Exception Error { get; set; }

        /// <summary>Requests of older candles fail.</summary>
        public DateTime FailBefore { get; set; }

        /// <summary>Begins of the requested ranges.</summary>
        public List<DateTime> Requests { get; } = [];

        public Task<(IReadOnlyList<KLine> Candles, bool Success)> GetClosedCandlesAsync(DateTime from, DateTime now,
            CancellationToken cancellationToken)
        {
            if (Error != null)
                throw Error;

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

    /// <summary>
    /// Opens the given file like a program that only reads it: others can read it as well but not replace it.
    /// </summary>
    private static FileStream Hold(string path) => File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task JournalThatCouldNotBeSavedIsSavedByTheNextUpdate(bool isDataUpToDate)
    {
        // Arrange
        var (model, _, _) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        var start = Listing.AddHours(100).AddMinutes(30);
        var time = new ManualTimeProvider(start);
        var source = new FakeCandleSource(new FakeKLineExchange(Listing, start));
        var journal = CreateJournal(model);
        await using var predictor = new LivePredictor(model, source, journal, time);
        await predictor.UpdateAsync(CancellationToken.None);

        // Act: the predicted candle has closed while another program holds the journal.
        time.UtcNow = Listing.AddHours(101).AddSeconds(5);
        LiveUpdate held;

        using (Hold(journal.FilePath))
            held = await predictor.UpdateAsync(CancellationToken.None);

        var unsaved = CreateJournal(model);
        source.Fail = !isDataUpToDate;
        var next = await predictor.UpdateAsync(CancellationToken.None);
        var saved = CreateJournal(model);

        // Assert
        Assert.IsTrue(held.IsNew);
        Assert.HasCount(1, held.Resolved);
        Assert.Contains("can't be saved", held.Message);
        Assert.IsEmpty(unsaved.Resolved);
        Assert.IsFalse(next.IsNew);
        Assert.AreEqual(isDataUpToDate, next.Message == null);
        Assert.AreEqual(held.Prediction, saved.Pending.Single());
        Assert.AreEqual(held.Resolved[0], saved.Resolved.Single());
        Assert.IsFalse(journal.HasUnsavedChanges);
    }

    [TestMethod]
    public async Task JournalThatCouldNotBeSavedIsSavedAlsoIfTheCandlesCanNotBeObtained()
    {
        // Arrange
        var (model, _, _) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        var path = SaveJournal(model.Info.Id);
        var start = Listing.AddHours(100).AddMinutes(30);
        var source = new FakeCandleSource(new FakeKLineExchange(Listing, start));
        var time = new ManualTimeProvider(start);
        await using var predictor = new LivePredictor(model, source, CreateJournal(model), time);
        LiveUpdate held;

        using (Hold(path))
            held = await predictor.UpdateAsync(CancellationToken.None);

        // Act
        source.Error = new IOException("The cache is in use");
        await Assert.ThrowsAsync<IOException>(() => predictor.UpdateAsync(CancellationToken.None));

        // Assert
        Assert.AreEqual(held.Prediction, CreateJournal(model).Pending.Single());
    }

    [TestMethod]
    public void JournalChangedWhileItIsSavedIsStillUnsaved()
    {
        // Arrange
        var modelId = Guid.NewGuid();
        var path = SaveJournal(modelId);
        var journal = PredictionJournal.Load(path, modelId);

        for (var i = 1; i <= 200; i++)
        {
            // Act: the prediction is added before, during or after the saving.
            var candle = Listing.AddHours(i);
            var prediction = new LivePrediction { ModelId = modelId, ForCandleOpenUtc = candle, PUp = 0.6 };
            Parallel.Invoke(journal.Save, () => journal.Add(prediction));

            // Assert
            if (!journal.HasUnsavedChanges)
                Assert.HasCount(i + 1, PredictionJournal.Load(path, modelId).Pending);
        }
    }

    [TestMethod]
    public async Task JournalThatCouldNotBeSavedIsSavedOnDisposal()
    {
        // Arrange
        var (model, _, _) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        var path = SaveJournal(model.Info.Id);
        var start = Listing.AddHours(100).AddMinutes(30);

        LivePredictor Create() => new(model, new FakeCandleSource(new FakeKLineExchange(Listing, start)),
            CreateJournal(model), new ManualTimeProvider(start));

        var released = Create();
        var stillHeld = Create();

        // Act
        IOException error;

        using (Hold(path))
        {
            await released.UpdateAsync(CancellationToken.None);
            await stillHeld.UpdateAsync(CancellationToken.None);
            error = await Assert.ThrowsAsync<IOException>(() => stillHeld.DisposeAsync().AsTask());
        }

        await released.DisposeAsync();
        await stillHeld.DisposeAsync();

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => stillHeld.UpdateAsync(CancellationToken.None));
        Assert.Contains(path, error.Message);
        Assert.IsTrue(stillHeld.Journal.HasUnsavedChanges);
        Assert.AreEqual(Listing.AddHours(100), CreateJournal(model).Pending.Single().ForCandleOpenUtc);
    }

    [TestMethod]
    public async Task LiveLoopTriesToSaveTheJournalAgain()
    {
        // Arrange
        var (model, _, _) = PredictorModelStoreTest.TrainModel();
        using var owner = model;
        var path = SaveJournal(model.Info.Id);
        var start = Listing.AddHours(100).AddMinutes(30);
        var time = new ManualTimeProvider(start);
        var source = new FakeCandleSource(new FakeKLineExchange(Listing, start));
        await using var predictor = new LivePredictor(model, source, CreateJournal(model), time);
        var updates = Channel.CreateUnbounded<LiveUpdate>();
        predictor.Updated += (_, update) => updates.Writer.TryWrite(update);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Act: the candle is still the same one when the loop tries again.
        LiveUpdate held;

        using (Hold(path))
        {
            predictor.Start(TimeSpan.FromMilliseconds(20));
            held = await updates.Reader.ReadAsync(timeout.Token);
        }

        time.UtcNow = start + LivePredictor.RetryDelay;
        var next = await updates.Reader.ReadAsync(timeout.Token);
        await predictor.StopAsync();

        // Assert
        Assert.Contains("can't be saved", held.Message);
        Assert.IsNull(next.Message);
        Assert.AreEqual(held.Prediction, CreateJournal(model).Pending.Single());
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

    /// <summary>
    /// Saves a journal with one prediction for the given model and returns the path to its file.
    /// </summary>
    private string SaveJournal(Guid modelId)
    {
        var path = PredictionJournal.GetFilePath(_folder, modelId);
        var journal = PredictionJournal.Load(path, modelId);
        journal.Add(new LivePrediction { ModelId = modelId, ForCandleOpenUtc = Listing, PUp = 0.6 });
        journal.Save();
        return path;
    }

    [TestMethod]
    public void JournalHeldByAnotherProgramIsNeitherReplacedNorRenamed()
    {
        // Arrange
        var modelId = Guid.NewGuid();
        var path = SaveJournal(modelId);
        var content = File.ReadAllText(path);

        // Act: the file can't be read but could be renamed
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete))
            Assert.Throws<IOException>(() => PredictionJournal.LoadOrStartNew(path, modelId));

        // Assert
        Assert.AreEqual(content, File.ReadAllText(path));
        Assert.HasCount(1, Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*"));
        var (journal, message) = PredictionJournal.LoadOrStartNew(path, modelId);
        Assert.HasCount(1, journal.Pending);
        Assert.IsNull(message);
    }

    [TestMethod]
    public void DamagedJournalIsKeptUnderAnotherNameAndANewOneIsStarted()
    {
        // Arrange
        var modelId = Guid.NewGuid();
        var path = SaveJournal(modelId);
        var damaged = File.ReadAllText(path)[..^20];
        File.WriteAllText(path, damaged);

        // Act: while another program reads the file, it can't be renamed
        IOException error;

        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            error = Assert.Throws<IOException>(() => PredictionJournal.LoadOrStartNew(path, modelId));

        var contentAfterFailure = File.ReadAllText(path);
        var (journal, message) = PredictionJournal.LoadOrStartNew(path, modelId);

        // Assert
        Assert.Contains($"\"{path}\" can't be read", error.Message);
        Assert.AreEqual(damaged, contentAfterFailure);
        Assert.IsEmpty(journal.Pending);
        Assert.IsFalse(File.Exists(path));
        Assert.AreEqual(damaged, File.ReadAllText(path + ".corrupted"));
        Assert.Contains(Path.GetFileName(path) + ".corrupted", message);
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
