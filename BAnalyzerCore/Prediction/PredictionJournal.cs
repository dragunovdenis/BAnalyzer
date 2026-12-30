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

using System.Runtime.Serialization;
using System.Xml;
using BAnalyzerCore.Utils;

namespace BAnalyzerCore.Prediction;

/// <summary>
/// Empirical move of the next candle derived from the confidence buckets of the test segment (§5.6.3):
/// statistics of the test samples on which the model was at least as confident as now and predicted the same side.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record ImpliedMove
{
    /// <summary>Minimal confidence |P(up) - 0.5| of the bucket.</summary>
    [DataMember] public double MinConfidence { get; init; }

    /// <summary>Number of test samples of the bucket predicted to go to the same side.</summary>
    [DataMember] public int SampleCount { get; init; }

    /// <summary>Mean next-candle log-return of those samples.</summary>
    [DataMember] public double MeanReturn { get; init; }

    /// <summary>Median next-candle log-return of those samples.</summary>
    [DataMember] public double MedianReturn { get; init; }

    /// <summary>Accuracy of the bucket (both sides).</summary>
    [DataMember] public Proportion Accuracy { get; init; }

    /// <summary>
    /// Returns the move implied by the most specific bucket that the given prediction falls into and that
    /// has at least <paramref name="minSamples"/> samples of the predicted side ("null" if there is no such bucket).
    /// </summary>
    public static ImpliedMove FromBuckets(IReadOnlyList<ConfidenceBucket> buckets, double pUp, int minSamples = 30)
    {
        if (buckets == null || !double.IsFinite(pUp))
            return null;

        var up = DirectionEvaluator.PredictsUp(pUp);
        var confidence = Math.Abs(pUp - 0.5);

        var bucket = buckets
            .Where(x => x.MinConfidence <= confidence + 1e-12 && (up ? x.UpCount : x.DownCount) >= minSamples)
            .MaxBy(x => x.MinConfidence);

        return bucket == null ? null : new ImpliedMove
        {
            MinConfidence = bucket.MinConfidence,
            SampleCount = up ? bucket.UpCount : bucket.DownCount,
            MeanReturn = up ? bucket.UpMeanReturn : bucket.DownMeanReturn,
            MedianReturn = up ? bucket.UpMedianReturn : bucket.DownMedianReturn,
            Accuracy = bucket.Accuracy,
        };
    }
}

/// <summary>
/// A prediction of the direction of a candle made from the closed candles preceding it.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record LivePrediction
{
    /// <summary>Identifier of the model that made the prediction.</summary>
    [DataMember] public Guid ModelId { get; init; }

    /// <summary>Open time of the predicted candle (UTC).</summary>
    [DataMember] public DateTime ForCandleOpenUtc { get; init; }

    /// <summary>Time the prediction was made (UTC).</summary>
    [DataMember] public DateTime MadeUtc { get; init; }

    /// <summary>Predicted probability that the candle closes higher than the previous one.</summary>
    [DataMember] public double PUp { get; init; }

    /// <summary>
    /// <see cref="PUp"/> with the confidence corrected by the recent outcomes ("null" if no correction was available).
    /// </summary>
    [DataMember] public double? CorrectedPUp { get; init; }

    /// <summary>Slope of the correction (see <see cref="ConfidenceCorrection"/>) or "null".</summary>
    [DataMember] public double? CorrectionSlope { get; init; }

    /// <summary>Close price of the last candle known at the time of the prediction.</summary>
    [DataMember] public double CloseAtPrediction { get; init; }

    /// <summary>Log-return of the last candle known at the time of the prediction.</summary>
    [DataMember] public double LastReturn { get; init; }

    /// <summary>Empirical move implied by the prediction (or "null").</summary>
    [DataMember] public ImpliedMove Implied { get; init; }

    /// <summary>"True" if the prediction is "up".</summary>
    public bool PredictsUp => DirectionEvaluator.PredictsUp(PUp);
}

/// <summary>
/// A prediction whose candle has closed.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record ResolvedPrediction
{
    /// <summary>The prediction.</summary>
    [DataMember] public LivePrediction Prediction { get; init; }

    /// <summary>Actual log-return of the predicted candle (NaN if the candle is missing on the exchange or the prediction has expired).</summary>
    [DataMember] public double ActualReturn { get; init; }

    /// <summary>Label of the candle: 1 - up, 0 - down, 0.5 - tie, NaN - undefined.</summary>
    [DataMember] public double Label { get; init; }

    /// <summary>Time the prediction was resolved (UTC).</summary>
    [DataMember] public DateTime ResolvedUtc { get; init; }

    /// <summary>"True" if the direction was predicted correctly, "null" for ties and undefined labels.</summary>
    public bool? Correct => double.IsNaN(Label) || DirectionEvaluator.IsTie(Label)
        ? null : Prediction.PredictsUp == (Label == 1.0);
}

/// <summary>
/// Persistent journal of the live predictions of a model with running live metrics (§5.7). Thread-safe.
/// </summary>
public sealed class PredictionJournal
{
    [DataContract(Namespace = PredictionConstants.DataContractNamespace, Name = "PredictionJournal")]
    private sealed class JournalData
    {
        [DataMember] public Guid ModelId { get; set; }
        [DataMember] public List<LivePrediction> Pending { get; set; }
        [DataMember] public List<ResolvedPrediction> Resolved { get; set; }
    }

    /// <summary>Minimal number of resolved non-tie predictions needed to judge the drift.</summary>
    public const int MinDriftTrials = 30;

    private readonly object _lock = new();
    private readonly List<LivePrediction> _pending;
    private readonly List<ResolvedPrediction> _resolved;
    private int _version;
    private int _savedVersion;

    /// <summary>Identifier of the model the journal belongs to.</summary>
    public Guid ModelId { get; }

    /// <summary>Path to the journal file.</summary>
    public string FilePath { get; }

    private PredictionJournal(string filePath, Guid modelId, List<LivePrediction> pending, List<ResolvedPrediction> resolved)
    {
        FilePath = filePath;
        ModelId = modelId;
        _pending = pending;
        _resolved = resolved;
    }

    /// <summary>
    /// Returns path to the journal file of the given model in the given folder.
    /// </summary>
    public static string GetFilePath(string folder, Guid modelId) => Path.Combine(folder, modelId.ToString("N") + ".xml");

    /// <summary>
    /// Loads the journal from the given file; returns an empty journal if the file does not exist.
    /// Throws <see cref="InvalidDataException"/> if the file is corrupted or belongs to another model.
    /// </summary>
    public static PredictionJournal Load(string filePath, Guid modelId)
    {
        if (!File.Exists(filePath))
            return new PredictionJournal(filePath, modelId, [], []);

        JournalData data;

        try
        {
            data = DataContractSerializationUtils.LoadFromFile<JournalData>(filePath);
        }
        catch (Exception e) when (e is SerializationException or XmlException)
        {
            throw new InvalidDataException($"The prediction journal \"{filePath}\" can't be read: {e.Message}", e);
        }

        if (data == null || data.ModelId != modelId)
            throw new InvalidDataException($"The prediction journal \"{filePath}\" belongs to another model");

        return new PredictionJournal(filePath, modelId, data.Pending ?? [], data.Resolved ?? []);
    }

    /// <summary>
    /// Loads the journal from the given file or, if the file is damaged, renames it and starts a new journal. A file
    /// that can't be accessed stays as it is and leads to an exception, because it may be all right.
    /// </summary>
    /// <returns>The journal and a message about the damaged file ("null" if there was none).</returns>
    public static (PredictionJournal Journal, string Message) LoadOrStartNew(string filePath, Guid modelId)
    {
        try
        {
            return (Load(filePath, modelId), null);
        }
        catch (InvalidDataException e)
        {
            var backup = filePath + ".corrupted";

            try
            {
                File.Move(filePath, backup, overwrite: true);
            }
            catch (Exception moveError) when (moveError is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"{e.Message} It can't be renamed: {moveError.Message}", moveError);
            }

            return (Load(filePath, modelId),
                $"{e.Message} It has been renamed to \"{Path.GetFileName(backup)}\"; a new journal is started.");
        }
    }

    /// <summary>
    /// "True" if the journal has been changed since it was loaded or saved successfully.
    /// </summary>
    public bool HasUnsavedChanges
    {
        get
        {
            lock (_lock)
                return _version != _savedVersion;
        }
    }

    /// <summary>
    /// Atomically saves the journal.
    /// </summary>
    public void Save()
    {
        JournalData data;
        int version;

        // The predictions are immutable, so copies of the lists are all that has to be taken under the lock.
        lock (_lock)
        {
            data = new JournalData
            {
                ModelId = ModelId,
                Pending = [.. _pending],
                Resolved = [.. _resolved],
            };
            version = _version;
        }

        DataContractSerializationUtils.SaveToFile(FilePath, data);

        lock (_lock)
            _savedVersion = version;
    }

    /// <summary>Predictions whose candles have not closed yet (chronologically).</summary>
    public IReadOnlyList<LivePrediction> Pending
    {
        get
        {
            lock (_lock)
                return _pending.OrderBy(x => x.ForCandleOpenUtc).ToArray();
        }
    }

    /// <summary>Resolved predictions (chronologically).</summary>
    public IReadOnlyList<ResolvedPrediction> Resolved
    {
        get
        {
            lock (_lock)
                return _resolved.OrderBy(x => x.Prediction.ForCandleOpenUtc).ToArray();
        }
    }

    /// <summary>
    /// Returns the prediction (pending or resolved) of the candle with the given open time or "null".
    /// </summary>
    public LivePrediction Find(DateTime candleOpenUtc)
    {
        lock (_lock)
            return _pending.FirstOrDefault(x => x.ForCandleOpenUtc == candleOpenUtc) ??
                   _resolved.FirstOrDefault(x => x.Prediction.ForCandleOpenUtc == candleOpenUtc)?.Prediction;
    }

    /// <summary>
    /// Adds a new prediction; throws if the candle is already predicted or the prediction belongs to another model.
    /// </summary>
    public void Add(LivePrediction prediction)
    {
        ArgumentNullException.ThrowIfNull(prediction);

        if (prediction.ModelId != ModelId)
            throw new ArgumentException("The prediction belongs to another model", nameof(prediction));

        lock (_lock)
        {
            if (Find(prediction.ForCandleOpenUtc) != null)
                throw new InvalidOperationException($"The candle opening at {prediction.ForCandleOpenUtc:u} is already predicted");

            _pending.Add(prediction);
            _version++;
        }
    }

    /// <summary>
    /// Moves the given pending prediction to the resolved ones.
    /// </summary>
    public ResolvedPrediction Resolve(LivePrediction prediction, double actualReturn, double label, DateTime resolvedUtc)
    {
        ArgumentNullException.ThrowIfNull(prediction);

        lock (_lock)
        {
            if (!_pending.Remove(prediction))
                throw new InvalidOperationException("The prediction is not pending");

            var result = new ResolvedPrediction
            {
                Prediction = prediction,
                ActualReturn = actualReturn,
                Label = label,
                ResolvedUtc = resolvedUtc,
            };

            _resolved.Add(result);
            _version++;
            return result;
        }
    }

    /// <summary>
    /// Evaluation of the resolved predictions with defined labels ("null" if there are none).
    /// </summary>
    public DirectionReport GetLiveReport() => Evaluate(Resolved, x => x.PUp);

    /// <summary>
    /// Evaluations of the raw and of the corrected probabilities of the same resolved predictions, namely of those having
    /// a corrected probability and a defined label ("null" if there are none).
    /// </summary>
    public (DirectionReport Raw, DirectionReport Corrected) GetCorrectionReports()
    {
        var resolved = Resolved.Where(x => x.Prediction.CorrectedPUp.HasValue).ToArray();
        return (Evaluate(resolved, x => x.PUp), Evaluate(resolved, x => x.CorrectedPUp.GetValueOrDefault()));
    }

    /// <summary>
    /// Evaluates the given probabilities of the given predictions ("null" if none of them has a defined label).
    /// </summary>
    private static DirectionReport Evaluate(IEnumerable<ResolvedPrediction> predictions, Func<LivePrediction, double> getPUp)
    {
        var resolved = predictions.Where(x => !double.IsNaN(x.Label)).ToArray();

        if (resolved.Length == 0)
            return null;

        return DirectionEvaluator.Evaluate(resolved.Select(x => getPUp(x.Prediction)).ToArray(), resolved.Select(x => x.Label).ToArray(),
            resolved.Select(x => x.ActualReturn).ToArray(), resolved.Select(x => x.Prediction.LastReturn).ToArray());
    }

    /// <summary>
    /// "True" if the live accuracy is significantly below the accuracy on the test segment: the 95 % confidence
    /// interval of the live accuracy (of at least <see cref="MinDriftTrials"/> predictions) lies entirely below it.
    /// </summary>
    public static bool IsDrifting(DirectionReport live, DirectionReport test) =>
        live?.Accuracy != null && test?.Accuracy != null && live.Accuracy.Trials >= MinDriftTrials &&
        test.Accuracy.Trials > 0 && live.Accuracy.Upper < test.Accuracy.Value;
}
