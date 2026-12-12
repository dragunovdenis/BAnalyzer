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
using BAnalyzerCore.DataStructures;

namespace BAnalyzerCore.Prediction;

/// <summary>
/// Boundaries and size of a dataset segment.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record SegmentInfo
{
    /// <summary>Open time of the first predicted candle.</summary>
    [DataMember] public DateTime Begin { get; init; }

    /// <summary>Open time of the last predicted candle.</summary>
    [DataMember] public DateTime End { get; init; }

    /// <summary>Number of samples.</summary>
    [DataMember] public int Count { get; init; }

    /// <summary>
    /// Returns the description of the given segment.
    /// </summary>
    public static SegmentInfo From(SegmentView segment) =>
        new() { Begin = segment.Begin, End = segment.End, Count = segment.Count };
}

/// <summary>
/// Everything needed to apply a trained net plus the description of how it was trained and how good it is.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record PredictorModelInfo
{
    /// <summary>Current version of the format.</summary>
    public const int CurrentVersion = 1;

    /// <summary>Version of the format.</summary>
    [DataMember] public int Version { get; init; } = CurrentVersion;

    /// <summary>Unique identifier of the model.</summary>
    [DataMember] public Guid Id { get; init; }

    /// <summary>Creation time (UTC).</summary>
    [DataMember] public DateTime CreatedUtc { get; init; }

    /// <summary>Name of the exchange whose data the model is trained on.</summary>
    [DataMember] public string Exchange { get; init; }

    /// <summary>Symbol of the predicted (target) coin.</summary>
    [DataMember] public string Symbol { get; init; }

    /// <summary>Encoded (see <see cref="TimeGranularity.Encode"/>) granularity.</summary>
    [DataMember] public string GranularityCode { get; init; }

    /// <summary>Number of candles in a sample (window).</summary>
    [DataMember] public int Depth { get; init; }

    /// <summary>Sizes of the hidden layers of the net.</summary>
    [DataMember] public int[] HiddenLayers { get; init; }

    /// <summary>Features fed to the net.</summary>
    [DataMember] public FeatureSet FeatureSet { get; init; }

    /// <summary>Version of the feature definitions (see <see cref="FeatureExtractor.Version"/>).</summary>
    [DataMember] public int FeatureVersion { get; init; }

    /// <summary>Look-back (in candles) of the relative-volume feature.</summary>
    [DataMember] public int VolumeLookback { get; init; }

    /// <summary>Tie threshold of the labels (see <see cref="DatasetOptions.TieThreshold"/>).</summary>
    [DataMember] public double TieThreshold { get; init; }

    /// <summary>Normalizer of the features fitted on the training segment.</summary>
    [DataMember] public FeatureNormalizer Normalizer { get; init; }

    /// <summary>Training segment.</summary>
    [DataMember] public SegmentInfo Train { get; init; }

    /// <summary>Validation segment.</summary>
    [DataMember] public SegmentInfo Validation { get; init; }

    /// <summary>Test segment.</summary>
    [DataMember] public SegmentInfo Test { get; init; }

    /// <summary>Number of windows skipped because of invalid or missing candles.</summary>
    [DataMember] public int SkippedWindows { get; init; }

    /// <summary>Hyper-parameters of the training.</summary>
    [DataMember] public TrainingOptions TrainingOptions { get; init; }

    /// <summary>Number of completed training epochs.</summary>
    [DataMember] public int EpochsRun { get; init; }

    /// <summary>1-based number of the epoch the net is taken from.</summary>
    [DataMember] public int BestEpoch { get; init; }

    /// <summary>Why the training stopped.</summary>
    [DataMember] public TrainingStopReason StopReason { get; init; }

    /// <summary>"True" if the net was trained with the "single" precision native library.</summary>
    [DataMember] public bool NativeSinglePrecision { get; init; }

    /// <summary>Evaluation of the net on the validation segment.</summary>
    [DataMember] public DirectionReport ValidationReport { get; init; }

    /// <summary>Evaluation of the net on the test segment.</summary>
    [DataMember] public DirectionReport TestReport { get; init; }

    /// <summary>User's note.</summary>
    [DataMember] public string Note { get; init; }

    /// <summary>Symbol of the auxiliary coin whose features are fed to the net ("null" if none).</summary>
    [DataMember] public string AuxiliarySymbol { get; init; }

    /// <summary>"True" if the model uses the data of an auxiliary coin.</summary>
    public bool HasAuxiliary => !string.IsNullOrEmpty(AuxiliarySymbol);

    /// <summary>The granularity.</summary>
    public TimeGranularity Granularity => TimeGranularity.Decode(GranularityCode);

    /// <summary>
    /// Number of the most recent candles needed to make a prediction.
    /// </summary>
    public int RequiredCandles => Depth + VolumeLookback;
}

/// <summary>
/// A trained net together with its description.
/// </summary>
public sealed class PredictorModel : IDisposable
{
    /// <summary>Description of the model.</summary>
    public PredictorModelInfo Info { get; private set; }

    /// <summary>
    /// Sets the user's note in the description of the model.
    /// </summary>
    public void SetNote(string note) => Info = Info with { Note = note };

    /// <summary>The net.</summary>
    public Rnn Net { get; }

    /// <summary>
    /// Constructor; takes ownership of the given <paramref name="net"/>.
    /// </summary>
    public PredictorModel(PredictorModelInfo info, Rnn net)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(net);

        var featureCount = new FeatureExtractor(info.FeatureSet, info.VolumeLookback).FeatureCount;

        if (net.Depth != info.Depth || net.InputItemSize != featureCount || net.OutputItemSize != 1 ||
            info.Normalizer == null || info.Normalizer.FeatureCount != featureCount)
            throw new InvalidDataException("The net is inconsistent with the model description");

        if (info.FeatureSet.HasFlag(FeatureSet.Auxiliary) != info.HasAuxiliary)
            throw new InvalidDataException("The auxiliary coin is inconsistent with the feature set of the model");

        Info = info;
        Net = net;
    }

    /// <summary>
    /// Creates a model from the given training result; throws if the result has no net.
    /// <paramref name="auxiliarySymbol"/> is required if and only if the extractor has auxiliary features.
    /// </summary>
    public static PredictorModel Create(TrainingResult result, PredictionDataset data, FeatureExtractor extractor,
        TrainingOptions options, string exchange, string symbol, TimeGranularity granularity, DateTime createdUtc,
        string auxiliarySymbol = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(extractor);
        ArgumentNullException.ThrowIfNull(options);

        if (!result.HasNet)
            throw new InvalidOperationException("The training result contains no net");

        if (extractor.HasAuxiliary == string.IsNullOrEmpty(auxiliarySymbol))
            throw new ArgumentException("The auxiliary symbol must be given if and only if the features include auxiliary ones",
                nameof(auxiliarySymbol));

        var info = new PredictorModelInfo
        {
            Id = Guid.NewGuid(),
            CreatedUtc = createdUtc,
            Exchange = exchange,
            Symbol = symbol?.ToUpperInvariant(),
            GranularityCode = granularity.Encode(),
            Depth = data.Depth,
            HiddenLayers = options.HiddenLayers.ToArray(),
            FeatureSet = extractor.Set,
            FeatureVersion = FeatureExtractor.Version,
            VolumeLookback = extractor.VolumeLookback,
            TieThreshold = data.Options.TieThreshold,
            Normalizer = data.Normalizer,
            Train = SegmentInfo.From(data.Train),
            Validation = SegmentInfo.From(data.Validation),
            Test = SegmentInfo.From(data.Test),
            SkippedWindows = data.SkippedWindows,
            TrainingOptions = options,
            EpochsRun = result.Epochs.Count,
            BestEpoch = result.BestEpoch,
            StopReason = result.StopReason,
            NativeSinglePrecision = Rnn.IsNativeSinglePrecision,
            ValidationReport = result.ValidationReport,
            TestReport = result.TestReport,
            AuxiliarySymbol = string.IsNullOrEmpty(auxiliarySymbol) ? null : auxiliarySymbol.ToUpperInvariant(),
        };

        return new PredictorModel(info, Rnn.Deserialize(result.BestNet));
    }

    /// <summary>
    /// Returns the feature extractor the model was trained with.
    /// </summary>
    public FeatureExtractor CreateExtractor() => new(Info.FeatureSet, Info.VolumeLookback);

    /// <summary>
    /// Returns the probability that the candle following the last of the given chronological
    /// <paramref name="candles"/> closes higher than the last one, or "null" if the last
    /// <see cref="PredictorModelInfo.RequiredCandles"/> candles (and the auxiliary candles with the same open times) are
    /// not sufficient (missing or invalid) to make a prediction. The candles of the auxiliary coin are required if and only
    /// if the model has one (see <see cref="FeatureExtractor.Extract(IReadOnlyList{KLine}, IReadOnlyList{KLine}, out bool[])"/>).
    /// </summary>
    public double? PredictNext(IReadOnlyList<KLine> candles, IReadOnlyList<KLine> auxiliaryCandles = null)
    {
        ArgumentNullException.ThrowIfNull(candles);
        CheckAuxiliary(auxiliaryCandles);
        var requiredCandles = Info.RequiredCandles;

        if (candles.Count < requiredCandles)
            return null;

        var result = PredictSeries(candles.Skip(candles.Count - requiredCandles).ToArray(), auxiliaryCandles)[^1];
        return double.IsNaN(result) ? null : result;
    }

    /// <summary>
    /// Returns, for each candle "t" of the given chronological series, the probability that candle "t + 1"
    /// closes higher than candle "t" (NaN if the window ending at "t" is not valid). Each element equals the
    /// result of <see cref="PredictNext"/> applied to the candles "0..t", but the whole series is processed in batches.
    /// </summary>
    public double[] PredictSeries(IReadOnlyList<KLine> candles, IReadOnlyList<KLine> auxiliaryCandles = null)
    {
        ArgumentNullException.ThrowIfNull(candles);
        CheckAuxiliary(auxiliaryCandles);

        var result = new double[candles.Count];
        Array.Fill(result, double.NaN);

        var depth = Info.Depth;
        var featureCount = Info.Normalizer.FeatureCount;
        var sampleSize = depth * featureCount;
        var features = CreateExtractor().Extract(candles, auxiliaryCandles, out var valid);
        Info.Normalizer.Apply(features);

        var ends = new List<int>();
        var run = 0;

        for (var t = 0; t < candles.Count; t++)
        {
            run = valid[t] ? run + 1 : 0;

            if (run >= depth)
                ends.Add(t);
        }

        var predictions = RnnTrainer.PredictLastStep(Net, ends.Count, (start, count, input) =>
        {
            for (var i = 0; i < count; i++)
                features.AsSpan((ends[start + i] - depth + 1) * featureCount, sampleSize)
                    .CopyTo(input.Slice(i * sampleSize, sampleSize));
        });

        for (var i = 0; i < ends.Count; i++)
            result[ends[i]] = predictions[i];

        return result;
    }

    /// <summary>
    /// Throws if the presence of the auxiliary candles does not match the model.
    /// </summary>
    private void CheckAuxiliary(IReadOnlyList<KLine> auxiliaryCandles)
    {
        if (Info.HasAuxiliary && auxiliaryCandles == null)
            throw new ArgumentException($"The model needs the candles of {Info.AuxiliarySymbol}", nameof(auxiliaryCandles));

        if (!Info.HasAuxiliary && auxiliaryCandles != null)
            throw new ArgumentException("The model has no auxiliary coin", nameof(auxiliaryCandles));
    }

    /// <inheritdoc/>
    public void Dispose() => Net.Dispose();
}
