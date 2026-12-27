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

using BAnalyzerCore.DataStructures;

namespace BAnalyzerCore.Prediction;

/// <summary>
/// Options of a prediction dataset.
/// </summary>
/// <param name="Depth">Number of consecutive candles in a sample (window).</param>
/// <param name="TieThreshold">Next-candle log-returns within [-TieThreshold, TieThreshold] are labeled as ties (0.5).</param>
/// <param name="TrainFraction">Share of the samples used for training.</param>
/// <param name="ValidationFraction">Share of the samples used for validation; the rest is used for testing.</param>
public sealed record DatasetOptions(int Depth, double TieThreshold = 0.0,
    double TrainFraction = 0.7, double ValidationFraction = 0.15)
{
    /// <summary>
    /// Throws an exception if the options are inconsistent.
    /// </summary>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Depth, 1, nameof(Depth));

        if (!double.IsFinite(TieThreshold) || TieThreshold < 0)
            throw new ArgumentOutOfRangeException(nameof(TieThreshold), "Must be a non-negative number");

        if (!(TrainFraction > 0 && ValidationFraction > 0 && TrainFraction + ValidationFraction < 1))
            throw new ArgumentOutOfRangeException(nameof(TrainFraction),
                "Train and validation fractions must be positive and leave room for the test segment");
    }
}

/// <summary>
/// Chronological subset of the samples of a <see cref="PredictionDataset"/>.
/// A sample is identified by the index "t" of the last candle of its window;
/// the sample predicts the direction of candle "t + 1".
/// </summary>
public sealed class SegmentView
{
    private readonly PredictionDataset _owner;
    private readonly int[] _endIndices;

    /// <summary>
    /// Constructor.
    /// </summary>
    internal SegmentView(PredictionDataset owner, int[] endIndices)
    {
        _owner = owner;
        _endIndices = endIndices;
    }

    /// <summary>
    /// Number of samples.
    /// </summary>
    public int Count => _endIndices.Length;

    /// <summary>
    /// Index (in the source candle series) of the last candle of the window of the given sample.
    /// </summary>
    public int EndIndex(int sampleId) => _endIndices[sampleId];

    /// <summary>
    /// Label of the given sample: 1 if the next candle goes up, 0 if it goes down, 0.5 for a tie.
    /// </summary>
    public double Label(int sampleId) => _owner.Labels[_endIndices[sampleId]];

    /// <summary>
    /// Log-return of the predicted (next) candle of the given sample.
    /// </summary>
    public double NextReturn(int sampleId) => _owner.Returns[_endIndices[sampleId] + 1];

    /// <summary>
    /// Log-return of the last candle in the window of the given sample.
    /// </summary>
    public double LastReturn(int sampleId) => _owner.Returns[_endIndices[sampleId]];

    /// <summary>
    /// Open time of the predicted (next) candle of the given sample.
    /// </summary>
    public DateTime TargetOpenTime(int sampleId) => _owner.OpenTimes[_endIndices[sampleId] + 1];

    /// <summary>
    /// Open time of the first predicted candle in the segment (or "MinValue" if the segment is empty).
    /// </summary>
    public DateTime Begin => Count > 0 ? TargetOpenTime(0) : DateTime.MinValue;

    /// <summary>
    /// Open time of the last predicted candle in the segment (or "MinValue" if the segment is empty).
    /// </summary>
    public DateTime End => Count > 0 ? TargetOpenTime(Count - 1) : DateTime.MinValue;

    /// <summary>
    /// Returns labels of all the samples.
    /// </summary>
    public double[] GetLabels() => Enumerable.Range(0, Count).Select(Label).ToArray();

    /// <summary>
    /// Returns next-candle log-returns of all the samples.
    /// </summary>
    public double[] GetNextReturns() => Enumerable.Range(0, Count).Select(NextReturn).ToArray();

    /// <summary>
    /// Returns last-candle log-returns of all the samples.
    /// </summary>
    public double[] GetLastReturns() => Enumerable.Range(0, Count).Select(LastReturn).ToArray();
}

/// <summary>
/// Normalized features, labels and chronologically split samples built from a series of candles.
/// </summary>
public sealed class PredictionDataset
{
    /// <summary>
    /// Row-major matrix of normalized features (one row per candle).
    /// </summary>
    internal double[] Features { get; }

    /// <summary>
    /// Label of each candle "t" describing the direction of candle "t + 1" (NaN if undefined).
    /// </summary>
    internal double[] Labels { get; }

    /// <summary>
    /// Log-return of each candle with respect to the previous one (NaN if undefined).
    /// </summary>
    internal double[] Returns { get; }

    /// <summary>
    /// Open times of the candles.
    /// </summary>
    internal DateTime[] OpenTimes { get; }

    /// <summary>
    /// Number of features per candle.
    /// </summary>
    public int FeatureCount { get; }

    /// <summary>
    /// Number of candles in a sample.
    /// </summary>
    public int Depth { get; }

    /// <summary>
    /// Number of candles in the source series.
    /// </summary>
    public int CandleCount => OpenTimes.Length;

    /// <summary>
    /// Size of a single sample input.
    /// </summary>
    public int InputSize => Depth * FeatureCount;

    /// <summary>
    /// Size of a single sample reference.
    /// </summary>
    public int ReferenceSize => Depth;

    /// <summary>
    /// Options the dataset was built with.
    /// </summary>
    public DatasetOptions Options { get; }

    /// <summary>
    /// Normalizer fitted on the training segment.
    /// </summary>
    public FeatureNormalizer Normalizer { get; }

    /// <summary>
    /// Number of windows skipped because of invalid or missing candles.
    /// </summary>
    public int SkippedWindows { get; }

    /// <summary>
    /// Number of valid samples dropped between the segments to prevent information leakage.
    /// </summary>
    public int EmbargoedSamples { get; }

    /// <summary>
    /// Training segment.
    /// </summary>
    public SegmentView Train { get; }

    /// <summary>
    /// Validation segment.
    /// </summary>
    public SegmentView Validation { get; }

    /// <summary>
    /// Test segment.
    /// </summary>
    public SegmentView Test { get; }

    /// <summary>
    /// Constructor.
    /// </summary>
    internal PredictionDataset(double[] features, double[] labels, double[] returns, DateTime[] openTimes,
        int featureCount, DatasetOptions options, FeatureNormalizer normalizer, int skippedWindows,
        int embargoedSamples, int[] train, int[] validation, int[] test)
    {
        Features = features;
        Labels = labels;
        Returns = returns;
        OpenTimes = openTimes;
        FeatureCount = featureCount;
        Depth = options.Depth;
        Options = options;
        Normalizer = normalizer;
        SkippedWindows = skippedWindows;
        EmbargoedSamples = embargoedSamples;
        Train = new SegmentView(this, train);
        Validation = new SegmentView(this, validation);
        Test = new SegmentView(this, test);
    }

    /// <summary>
    /// Fills <paramref name="input"/> with the (time-major, oldest candle first) inputs and
    /// <paramref name="reference"/> with the per-step labels of the given samples of the given segment.
    /// </summary>
    public void FillBatch(SegmentView segment, ReadOnlySpan<int> sampleIds, Span<double> input, Span<double> reference)
    {
        ArgumentNullException.ThrowIfNull(segment);

        if (input.Length < sampleIds.Length * InputSize || reference.Length < sampleIds.Length * ReferenceSize)
            throw new ArgumentException("Insufficient size of the output buffers");

        for (var i = 0; i < sampleIds.Length; i++)
        {
            var firstCandle = segment.EndIndex(sampleIds[i]) - Depth + 1;
            Features.AsSpan(firstCandle * FeatureCount, InputSize).CopyTo(input.Slice(i * InputSize, InputSize));
            Labels.AsSpan(firstCandle, Depth).CopyTo(reference.Slice(i * ReferenceSize, ReferenceSize));
        }
    }
}

/// <summary>
/// Sample counts of a dataset (actual or would-be).
/// </summary>
/// <param name="Samples">Number of valid samples (windows).</param>
/// <param name="Skipped">Number of windows skipped because of invalid candles.</param>
/// <param name="Train">Number of training samples.</param>
/// <param name="Validation">Number of validation samples.</param>
/// <param name="Test">Number of test samples.</param>
public sealed record DatasetCounts(int Samples, int Skipped, int Train, int Validation, int Test)
{
    /// <summary>Number of samples dropped by the embargo between the segments.</summary>
    public int Embargoed => Samples - Train - Validation - Test;

    /// <summary>"True" if all the three segments are non-empty.</summary>
    public bool IsSplittable => Train > 0 && Validation > 0 && Test > 0;
}

/// <summary>
/// Builds prediction datasets (see the design document, §4.4-4.6).
/// </summary>
public static class DatasetBuilder
{
    /// <summary>
    /// Returns the direction label of the given log-return.
    /// </summary>
    public static double ToLabel(double logReturn, double tieThreshold) =>
        logReturn > tieThreshold ? 1.0 : (logReturn < -tieThreshold ? 0.0 : 0.5);

    /// <summary>
    /// Builds a dataset from the given chronological series of closed candles (and the candles of the auxiliary
    /// coin, required if and only if the extractor has auxiliary features; see <see cref="FeatureExtractor.Extract(IReadOnlyList{KLine}, IReadOnlyList{KLine}, out bool[])"/>).
    /// </summary>
    public static PredictionDataset Build(IReadOnlyList<KLine> candles, FeatureExtractor extractor, DatasetOptions options,
        IReadOnlyList<KLine> auxiliaryCandles = null)
    {
        ValidateArguments(candles, extractor, options);

        var features = extractor.Extract(candles, auxiliaryCandles, out var valid);
        var returns = ComputeReturns(candles);
        var labels = ComputeLabels(returns, options.TieThreshold);
        var samples = FindSamples(valid, labels, options.Depth, out var skipped);
        var (train, validation, test) = Split(samples, options, extractor);
        var embargoed = samples.Count - train.Length - validation.Length - test.Length;

        if (train.Length == 0 || validation.Length == 0 || test.Length == 0)
            throw new InvalidOperationException(
                $"Not enough data: {samples.Count} valid samples of depth {options.Depth} " +
                $"({skipped} windows skipped) cannot be split into non-empty train, validation and test segments.");

        return Create(candles, features, labels, returns, extractor.FeatureCount, options, skipped, embargoed,
            train, validation, test);
    }

    /// <summary>
    /// Builds a dataset with explicitly given segments (the split fractions of <paramref name="options"/> are ignored).
    /// A sample is identified by the index of the last candle of its window; all the samples must be valid
    /// (see <see cref="FindCommonSamples"/>). It is up to the caller to separate the segments with an embargo.
    /// </summary>
    internal static PredictionDataset Build(IReadOnlyList<KLine> candles, FeatureExtractor extractor, DatasetOptions options,
        IReadOnlyList<KLine> auxiliaryCandles, int[] train, int[] validation, int[] test)
    {
        ValidateArguments(candles, extractor, options);

        if (train.Length == 0 || validation.Length == 0 || test.Length == 0)
            throw new ArgumentException("The segments must be non-empty");

        var features = extractor.Extract(candles, auxiliaryCandles, out var valid);
        var returns = ComputeReturns(candles);
        var labels = ComputeLabels(returns, options.TieThreshold);
        var samples = FindSamples(valid, labels, options.Depth, out var skipped).ToHashSet();

        if (!train.Concat(validation).Concat(test).All(samples.Contains))
            throw new ArgumentException("Some of the samples are not valid");

        return Create(candles, features, labels, returns, extractor.FeatureCount, options, skipped, embargoedSamples: 0,
            train, validation, test);
    }

    /// <summary>
    /// Returns the samples (indices of the last candles of the windows) of the given depth that are valid
    /// for each of the given extractors.
    /// </summary>
    internal static int[] FindCommonSamples(IReadOnlyList<KLine> candles, IReadOnlyCollection<FeatureExtractor> extractors,
        int depth, IReadOnlyList<KLine> auxiliaryCandles)
    {
        var valid = Enumerable.Repeat(true, candles.Count).ToArray();

        foreach (var extractor in extractors)
        {
            extractor.Extract(candles, extractor.HasAuxiliary ? auxiliaryCandles : null, out var extractorValid);

            for (var i = 0; i < valid.Length; i++)
                valid[i] &= extractorValid[i];
        }

        return FindSamples(valid, ComputeLabels(ComputeReturns(candles), 0), depth, out _).ToArray();
    }

    /// <summary>
    /// Normalizes the given features (in place) and assembles a dataset.
    /// </summary>
    private static PredictionDataset Create(IReadOnlyList<KLine> candles, double[] features, double[] labels, double[] returns,
        int featureCount, DatasetOptions options, int skippedWindows, int embargoedSamples,
        int[] train, int[] validation, int[] test)
    {
        var isTrainRow = new bool[candles.Count];

        foreach (var t in train)
            isTrainRow.AsSpan(t - options.Depth + 1, options.Depth).Fill(true);

        var normalizer = FeatureNormalizer.Fit(features, featureCount,
            Enumerable.Range(0, isTrainRow.Length).Where(row => isTrainRow[row]).ToArray());
        normalizer.Apply(features);

        return new PredictionDataset(features, labels, returns, candles.Select(x => x.OpenTime).ToArray(),
            featureCount, options, normalizer, skippedWindows, embargoedSamples, train, validation, test);
    }

    /// <summary>
    /// Returns the sample counts of the dataset that <see cref="Build"/> would produce from the given
    /// candles (without building it); unlike <see cref="Build"/>, does not throw if the data is insufficient.
    /// </summary>
    public static DatasetCounts Survey(IReadOnlyList<KLine> candles, FeatureExtractor extractor, DatasetOptions options,
        IReadOnlyList<KLine> auxiliaryCandles = null)
    {
        ValidateArguments(candles, extractor, options);
        extractor.Extract(candles, auxiliaryCandles, out var valid);
        var labels = ComputeLabels(ComputeReturns(candles), options.TieThreshold);
        return Count(valid, labels, options, extractor);
    }

    /// <summary>
    /// Returns the sample counts of a dataset built from <paramref name="candleCount"/> consecutive candles,
    /// assuming that all the candles are valid (an upper estimate for real data).
    /// </summary>
    public static DatasetCounts Estimate(int candleCount, FeatureExtractor extractor, DatasetOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(candleCount);
        ArgumentNullException.ThrowIfNull(extractor);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var valid = new bool[candleCount];
        var labels = new double[candleCount];

        for (var i = 0; i < candleCount; i++)
        {
            valid[i] = i >= extractor.WarmUp;
            labels[i] = i + 1 < candleCount ? 1.0 : double.NaN;
        }

        return Count(valid, labels, options, extractor);
    }

    private static void ValidateArguments(IReadOnlyList<KLine> candles, FeatureExtractor extractor, DatasetOptions options)
    {
        ArgumentNullException.ThrowIfNull(candles);
        ArgumentNullException.ThrowIfNull(extractor);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
    }

    private static DatasetCounts Count(bool[] valid, double[] labels, DatasetOptions options, FeatureExtractor extractor)
    {
        var samples = FindSamples(valid, labels, options.Depth, out var skipped);
        var (train, validation, test) = Split(samples, options, extractor);
        return new DatasetCounts(samples.Count, skipped, train.Length, validation.Length, test.Length);
    }

    /// <summary>
    /// Returns close-to-close log-returns (NaN where undefined).
    /// </summary>
    private static double[] ComputeReturns(IReadOnlyList<KLine> candles)
    {
        var count = candles.Count;
        var returns = new double[count];

        if (count == 0)
            return returns;

        returns[0] = double.NaN;

        for (var i = 1; i < count; i++)
            returns[i] = FeatureExtractor.IsUsable(candles[i]) && FeatureExtractor.IsUsable(candles[i - 1])
                ? Math.Log(candles[i].ClosePrice / candles[i - 1].ClosePrice) : double.NaN;

        return returns;
    }

    /// <summary>
    /// Returns labels: label[t] is the direction of candle "t + 1" (NaN where undefined).
    /// </summary>
    private static double[] ComputeLabels(double[] returns, double tieThreshold)
    {
        var count = returns.Length;
        var labels = new double[count];

        for (var i = 0; i < count; i++)
            labels[i] = i + 1 < count && double.IsFinite(returns[i + 1])
                ? ToLabel(returns[i + 1], tieThreshold) : double.NaN;

        return labels;
    }

    /// <summary>
    /// Returns end indices of the valid windows of the given depth.
    /// </summary>
    private static List<int> FindSamples(bool[] valid, double[] labels, int depth, out int skipped)
    {
        var count = valid.Length;
        var samples = new List<int>();
        skipped = 0;
        // Number of consecutive candles (ending at the current one) having valid features and labels.
        var run = 0;

        for (var t = 0; t < count; t++)
        {
            run = valid[t] && !double.IsNaN(labels[t]) ? run + 1 : 0;

            if (t < depth - 1 || t + 1 >= count)
                continue;

            if (run >= depth)
                samples.Add(t);
            else
                skipped++;
        }

        return samples;
    }

    /// <summary>
    /// Splits the samples chronologically into train, validation and test segments with embargo.
    /// </summary>
    private static (int[] Train, int[] Validation, int[] Test) Split(List<int> samples, DatasetOptions options,
        FeatureExtractor extractor)
    {
        var trainCount = (int)(samples.Count * options.TrainFraction);
        var validationCount = (int)(samples.Count * options.ValidationFraction);

        var embargo = GetEmbargo(options.Depth, extractor);
        var train = samples.GetRange(0, trainCount).ToArray();
        var validation = ApplyEmbargo(samples.GetRange(trainCount, validationCount), train, embargo);
        var test = ApplyEmbargo(samples.GetRange(trainCount + validationCount,
            samples.Count - trainCount - validationCount), validation.Length > 0 ? validation : train, embargo);

        return (train, validation, test);
    }

    /// <summary>
    /// Returns the minimal distance between the samples of different segments:
    /// a sample ending at "t" uses candles "t - depth + 1 - warmUp .. t + 1".
    /// </summary>
    internal static int GetEmbargo(int depth, FeatureExtractor extractor) => depth + extractor.WarmUp + 1;

    /// <summary>
    /// Returns the given samples without those that share candles with the samples of the previous segment.
    /// </summary>
    internal static int[] ApplyEmbargo(IReadOnlyCollection<int> samples, int[] previousSegment, int embargo)
    {
        if (previousSegment.Length == 0)
            return samples.ToArray();

        var minEndIndex = previousSegment[^1] + embargo;
        return samples.Where(t => t >= minEndIndex).ToArray();
    }
}