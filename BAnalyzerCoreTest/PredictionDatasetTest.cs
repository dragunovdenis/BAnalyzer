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
using BAnalyzerCore.Prediction;

namespace BAnalyzerCoreTest;

[TestClass]
public class PredictionDatasetTest
{
    private const double Tolerance = 1e-10;

    private static readonly DateTime Start = new(2026, 3, 4, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Returns a k-line with the given parameters.
    /// </summary>
    private static KLine Candle(int hour, double open, double high, double low, double close,
        double volume = 10, double takerBuy = 5) => new()
    {
        OpenTime = Start.AddHours(hour),
        CloseTime = Start.AddHours(hour + 1).AddMilliseconds(-1),
        OpenPrice = open,
        HighPrice = high,
        LowPrice = low,
        ClosePrice = close,
        Volume = volume,
        TakerBuyBaseVolume = takerBuy,
    };

    /// <summary>
    /// Returns a random walk of hourly candles.
    /// </summary>
    internal static List<KLine> RandomCandles(int count, int seed = 1)
    {
        var random = new Random(seed);
        var result = new List<KLine>();
        var close = 100.0;

        for (var i = 0; i < count; i++)
        {
            var open = close;
            close = open * Math.Exp(0.01 * (random.NextDouble() - 0.5));
            var volume = 10 + 10 * random.NextDouble();
            result.Add(Candle(i, open, Math.Max(open, close) * (1 + 0.002 * random.NextDouble()),
                Math.Min(open, close) * (1 - 0.002 * random.NextDouble()), close, volume, volume * random.NextDouble()));
        }

        return result;
    }

    [TestMethod]
    public void FeaturesAreComputedAccordingToDefinitions()
    {
        // Arrange
        var extractor = new FeatureExtractor(FeatureSet.Core | FeatureSet.TakerImbalance | FeatureSet.Calendar, 2);
        var candles = new List<KLine>
        {
            Candle(0, 100, 101, 99, 100, volume: 4),
            Candle(1, 100, 103, 99, 102, volume: 8),
            Candle(6, 102, 104, 100, 101, volume: 12, takerBuy: 9),
        };

        // Act
        var features = extractor.Extract(candles, out var valid);

        // Assert
        Assert.AreEqual(10, extractor.FeatureCount);
        CollectionAssert.AreEqual(new[] { false, false, true }, valid);

        var row = features.AsSpan(2 * extractor.FeatureCount).ToArray();
        var expected = new[]
        {
            Math.Log(101.0 / 102), Math.Log(101.0 / 102), Math.Log(104.0 / 102), Math.Log(101.0 / 100),
            Math.Log((12 + FeatureExtractor.VolumeEpsilon) / (6 + FeatureExtractor.VolumeEpsilon)),
            2 * 9.0 / 12 - 1,
            1, 0, // 06:00
            Math.Sin(2 * Math.PI * 3 / 7), Math.Cos(2 * Math.PI * 3 / 7), // Wednesday
        };

        for (var i = 0; i < expected.Length; i++)
            Assert.AreEqual(expected[i], row[i], Tolerance, $"Feature {i}");

        Assert.IsTrue(features.AsSpan(0, 2 * extractor.FeatureCount).ToArray().All(x => x == 0));
    }

    [TestMethod]
    public void UnusableCandlesInvalidateFeaturesOfTheirWarmUpRange()
    {
        // Arrange
        const int lookback = 3;
        var extractor = new FeatureExtractor(FeatureSet.Core, lookback);
        var candles = RandomCandles(30);
        candles[10] = KLine.Invalid(candles[10].OpenTime, candles[10].CloseTime);
        candles[20] = Candle(20, 0, 1, 0, 1);

        // Act
        extractor.Extract(candles, out var valid);

        // Assert
        for (var i = 0; i < candles.Count; i++)
        {
            var expected = i >= lookback && (i < 10 || i > 10 + lookback) && (i < 20 || i > 20 + lookback);
            Assert.AreEqual(expected, valid[i], $"Row {i}");
        }
    }

    [TestMethod]
    public void FeaturesDoNotDependOnWhereTheSeriesStarts()
    {
        // Arrange
        var extractor = new FeatureExtractor(FeatureSet.Core, 20);
        var candles = RandomCandles(3000, seed: 11);

        // Act
        var full = extractor.Extract(candles, out _);
        var tail = extractor.Extract(candles.Skip(1000).ToList(), out var tailValid);

        // Assert: bit-identical, not just close.
        for (var i = 0; i < tailValid.Length; i++)
            if (tailValid[i])
                CollectionAssert.AreEqual(full.AsSpan((1000 + i) * 5, 5).ToArray(), tail.AsSpan(i * 5, 5).ToArray(), $"Row {i}");
    }

    [TestMethod]
    public void AuxiliaryFeaturesAreAlignedByOpenTimeAndAppended()
    {
        // Arrange: the auxiliary coin is listed 10 hours later than the target one and misses the candle of hour 40.
        const int lookback = 3;
        var extractor = new FeatureExtractor(FeatureSet.Core | FeatureSet.Calendar | FeatureSet.Auxiliary, lookback);
        var candles = RandomCandles(60, seed: 1);
        var auxiliary = RandomCandles(60, seed: 2).Skip(10).Where(x => x.OpenTime != Start.AddHours(40)).ToList();
        var auxiliaryByHour = auxiliary.ToDictionary(x => (int)(x.OpenTime - Start).TotalHours);

        // Act
        var features = extractor.Extract(candles, auxiliary, out var valid);
        var targetOnly = new FeatureExtractor(FeatureSet.Core | FeatureSet.Calendar, lookback).Extract(candles, out _);

        // Assert
        Assert.AreEqual(9, extractor.TargetFeatureCount);
        Assert.AreEqual(14, extractor.FeatureCount);

        for (var i = 0; i < candles.Count; i++)
        {
            var expectedValid = i >= 10 + lookback && (i < 40 || i > 40 + lookback);
            Assert.AreEqual(expectedValid, valid[i], $"Row {i}");

            if (!expectedValid)
                continue;

            var row = features.AsSpan(i * 14, 14).ToArray();
            CollectionAssert.AreEqual(targetOnly.AsSpan(i * 9, 9).ToArray(), row[..9], $"Target features of row {i}");

            var a = auxiliaryByHour[i];
            Assert.AreEqual(Math.Log(a.ClosePrice / auxiliaryByHour[i - 1].ClosePrice), row[9], Tolerance, $"Auxiliary return of row {i}");
            Assert.AreEqual(Math.Log(a.ClosePrice / a.OpenPrice), row[10], Tolerance, $"Auxiliary body of row {i}");
        }

        Assert.Throws<ArgumentException>(() => extractor.Extract(candles, out _));
        Assert.Throws<ArgumentException>(() => new FeatureExtractor(FeatureSet.Core).Extract(candles, auxiliary, out _));
    }

    [TestMethod]
    public void DatasetWithAuxiliaryCoinUsesOnlyWindowsValidForBothCoins()
    {
        // Arrange
        var options = new DatasetOptions(8);
        var candles = RandomCandles(500, seed: 1);
        var auxiliary = RandomCandles(500, seed: 3).Skip(50).ToList();
        auxiliary[200] = KLine.Invalid(auxiliary[200].OpenTime, auxiliary[200].CloseTime);
        var extractor = new FeatureExtractor(FeatureSet.Core | FeatureSet.Auxiliary, 5);

        // Act
        var dataset = DatasetBuilder.Build(candles, extractor, options, auxiliary);
        var survey = DatasetBuilder.Survey(candles, extractor, options, auxiliary);
        var targetOnly = DatasetBuilder.Survey(candles, new FeatureExtractor(FeatureSet.Core, 5), options);

        // Assert
        Assert.AreEqual(10, dataset.FeatureCount);
        Assert.AreEqual(10, dataset.Normalizer.FeatureCount);
        Assert.AreEqual(survey.Train, dataset.Train.Count);
        Assert.AreEqual(survey.Test, dataset.Test.Count);
        Assert.IsLessThan(targetOnly.Samples, survey.Samples);
        // The first sample needs the auxiliary warm-up after the listing and a full window.
        Assert.IsGreaterThanOrEqualTo(50 + 5 + 8 - 1, dataset.Train.EndIndex(0));

        // No window uses the rows invalidated by the auxiliary gap at hour 250 (rows 250..255).
        foreach (var segment in new[] { dataset.Train, dataset.Validation, dataset.Test })
            for (var s = 0; s < segment.Count; s++)
            {
                var end = segment.EndIndex(s);
                Assert.IsTrue(end < 250 || end - 8 + 1 > 255, $"Sample ending at {end}");
            }
    }

    [TestMethod]
    public void TiesAreLabeledAccordingToThreshold()
    {
        Assert.AreEqual(1.0, DatasetBuilder.ToLabel(1e-3, 0));
        Assert.AreEqual(0.0, DatasetBuilder.ToLabel(-1e-3, 0));
        Assert.AreEqual(0.5, DatasetBuilder.ToLabel(0, 0));
        Assert.AreEqual(0.5, DatasetBuilder.ToLabel(1e-3, 1e-3));
        Assert.AreEqual(0.5, DatasetBuilder.ToLabel(-1e-3, 1e-3));
        Assert.AreEqual(1.0, DatasetBuilder.ToLabel(2e-3, 1e-3));
    }

    [TestMethod]
    public void WindowsAreAlignedWithLabels()
    {
        // Arrange
        const int depth = 4;
        var candles = RandomCandles(400);
        // A flat candle (tie)
        candles[300] = Candle(300, candles[299].ClosePrice, candles[299].ClosePrice * 1.001,
            candles[299].ClosePrice * 0.999, candles[299].ClosePrice);
        var extractor = new FeatureExtractor(FeatureSet.Core, 5);
        var dataset = DatasetBuilder.Build(candles, extractor, new DatasetOptions(depth));

        foreach (var segment in new[] { dataset.Train, dataset.Validation, dataset.Test })
        {
            var ids = Enumerable.Range(0, segment.Count).ToArray();
            var input = new double[ids.Length * dataset.InputSize];
            var reference = new double[ids.Length * dataset.ReferenceSize];

            // Act
            dataset.FillBatch(segment, ids, input, reference);

            // Assert
            for (var s = 0; s < segment.Count; s++)
            {
                var t = segment.EndIndex(s);
                Assert.AreEqual(candles[t + 1].OpenTime, segment.TargetOpenTime(s));
                Assert.AreEqual(Math.Log(candles[t + 1].ClosePrice / candles[t].ClosePrice), segment.NextReturn(s), Tolerance);
                Assert.AreEqual(Math.Log(candles[t].ClosePrice / candles[t - 1].ClosePrice), segment.LastReturn(s), Tolerance);
                Assert.AreEqual(segment.Label(s), reference[s * depth + depth - 1]);

                for (var step = 0; step < depth; step++)
                {
                    var candleId = t - depth + 1 + step;
                    var expectedLabel = DatasetBuilder.ToLabel(
                        Math.Log(candles[candleId + 1].ClosePrice / candles[candleId].ClosePrice), 0);
                    Assert.AreEqual(expectedLabel, reference[s * depth + step]);

                    // The first feature is the log-return of the candle.
                    var normalizedReturn = input[(s * depth + step) * dataset.FeatureCount];
                    var rawReturn = normalizedReturn * dataset.Normalizer.Std[0] + dataset.Normalizer.Mean[0];
                    Assert.AreEqual(Math.Log(candles[candleId].ClosePrice / candles[candleId - 1].ClosePrice), rawReturn, 1e-9);
                }
            }
        }

        var tieLabels = new[] { dataset.Train, dataset.Validation, dataset.Test }
            .SelectMany(seg => Enumerable.Range(0, seg.Count).Where(s => seg.EndIndex(s) == 299).Select(seg.Label))
            .ToArray();
        CollectionAssert.AreEqual(new[] { 0.5 }, tieLabels);
    }

    [TestMethod]
    public void InvalidCandleSkipsAllWindowsUsingIt()
    {
        // Arrange
        const int depth = 3;
        const int lookback = 4;
        const int count = 200;
        var candles = RandomCandles(count);
        candles[100] = KLine.Invalid(candles[100].OpenTime, candles[100].CloseTime);
        var extractor = new FeatureExtractor(FeatureSet.Core, lookback);

        // Act
        var dataset = DatasetBuilder.Build(candles, extractor, new DatasetOptions(depth));

        // Assert
        Assert.AreEqual(lookback + (lookback + depth + 1), dataset.SkippedWindows);

        foreach (var segment in new[] { dataset.Train, dataset.Validation, dataset.Test })
            for (var s = 0; s < segment.Count; s++)
            {
                var t = segment.EndIndex(s);
                Assert.IsTrue(t + 1 < 100 || t - depth + 1 - lookback > 100, $"Sample {t} uses the invalid candle");
            }
    }

    [TestMethod]
    public void SegmentsAreChronologicalAndSeparatedByEmbargo()
    {
        // Arrange
        const int depth = 6;
        const int lookback = 5;
        var candles = RandomCandles(1000);
        var extractor = new FeatureExtractor(FeatureSet.Core, lookback);

        // Act
        var dataset = DatasetBuilder.Build(candles, extractor, new DatasetOptions(depth));

        // Assert
        var embargo = depth + lookback + 1;
        var segments = new[] { dataset.Train, dataset.Validation, dataset.Test };

        foreach (var segment in segments)
            for (var s = 1; s < segment.Count; s++)
                Assert.IsLessThan(segment.EndIndex(s), segment.EndIndex(s - 1));

        for (var i = 1; i < segments.Length; i++)
        {
            var previousLast = segments[i - 1].EndIndex(segments[i - 1].Count - 1);
            Assert.AreEqual(previousLast + embargo, segments[i].EndIndex(0));
            // The earliest candle used by the first sample follows the latest candle used by the previous segment.
            Assert.IsGreaterThan(previousLast + 1, segments[i].EndIndex(0) - depth + 1 - lookback);
            Assert.IsLessThan(segments[i].Begin, segments[i - 1].End);
        }

        Assert.AreEqual(2 * (embargo - 1), dataset.EmbargoedSamples);
        var total = dataset.Train.Count + dataset.Validation.Count + dataset.Test.Count + dataset.EmbargoedSamples;
        Assert.AreEqual(candles.Count - depth - lookback, total);
        Assert.AreEqual(lookback, dataset.SkippedWindows);
        Assert.AreEqual((int)(total * 0.7), dataset.Train.Count);
    }

    [TestMethod]
    public void NormalizerIsFittedOnTrainingRowsOnly()
    {
        // Arrange
        const int depth = 3;
        var candles = RandomCandles(500);

        // Make the later candles much more volatile so the statistics differ.
        for (var i = 400; i < candles.Count; i++)
        {
            var c = candles[i];
            candles[i] = Candle(i, c.OpenPrice, c.HighPrice * 1.05, c.LowPrice * 0.95, c.ClosePrice);
        }

        var extractor = new FeatureExtractor(FeatureSet.Core, 5);
        var raw = extractor.Extract(candles, out _);

        // Act
        var dataset = DatasetBuilder.Build(candles, extractor, new DatasetOptions(depth));

        // Assert
        var rows = new SortedSet<int>();

        for (var s = 0; s < dataset.Train.Count; s++)
            for (var r = dataset.Train.EndIndex(s) - depth + 1; r <= dataset.Train.EndIndex(s); r++)
                rows.Add(r);

        for (var f = 0; f < extractor.FeatureCount; f++)
        {
            var values = rows.Select(r => raw[r * extractor.FeatureCount + f]).ToArray();
            var mean = values.Average();
            var std = Math.Sqrt(values.Select(x => (x - mean) * (x - mean)).Average());
            Assert.AreEqual(mean, dataset.Normalizer.Mean[f], 1e-12, $"Mean of feature {f}");
            Assert.AreEqual(std, dataset.Normalizer.Std[f], 1e-9, $"Std of feature {f}");
        }
    }

    [TestMethod]
    public void NormalizerClipsAndHandlesConstantFeatures()
    {
        // Arrange
        var normalizer = FeatureNormalizer.Fit(new double[] { 1, 0, 1, 2, 1, 4 }, 2, [0, 1, 2], clip: 1.5);
        var data = new double[] { 1, 2, 1, 10, 2, -10 };

        // Act
        normalizer.Apply(data);

        // Assert
        Assert.AreEqual(1.0, normalizer.Std[0]);
        CollectionAssert.AreEqual(new[] { 0.0, 0.0, 0.0, 1.5, 1.0, -1.5 }, data);
    }

    [TestMethod]
    public void InsufficientDataIsReported()
    {
        var candles = RandomCandles(40);
        var extractor = new FeatureExtractor(FeatureSet.Core, 5);
        Assert.Throws<InvalidOperationException>(() => DatasetBuilder.Build(candles, extractor, new DatasetOptions(10)));
        Assert.Throws<ArgumentOutOfRangeException>(() => DatasetBuilder.Build(candles, extractor, new DatasetOptions(2, TrainFraction: 0.9, ValidationFraction: 0.1)));
    }

    [TestMethod]
    public void SurveyMatchesBuiltDatasetAndEstimateMatchesCleanData()
    {
        // Arrange
        var extractor = new FeatureExtractor(FeatureSet.Core, 5);
        var options = new DatasetOptions(8, TrainFraction: 0.6, ValidationFraction: 0.2);
        var clean = RandomCandles(500);
        var gappy = RandomCandles(500);
        gappy[100] = KLine.Invalid(gappy[100].OpenTime, gappy[100].CloseTime);
        gappy[350] = KLine.Invalid(gappy[350].OpenTime, gappy[350].CloseTime);

        foreach (var candles in new[] { clean, gappy })
        {
            // Act
            var dataset = DatasetBuilder.Build(candles, extractor, options);
            var survey = DatasetBuilder.Survey(candles, extractor, options);

            // Assert
            Assert.AreEqual(new DatasetCounts(dataset.Train.Count + dataset.Validation.Count + dataset.Test.Count +
                dataset.EmbargoedSamples, dataset.SkippedWindows, dataset.Train.Count, dataset.Validation.Count,
                dataset.Test.Count), survey);
        }

        Assert.AreEqual(DatasetBuilder.Survey(clean, extractor, options), DatasetBuilder.Estimate(clean.Count, extractor, options));
        Assert.IsGreaterThan(DatasetBuilder.Survey(gappy, extractor, options).Samples, DatasetBuilder.Estimate(gappy.Count, extractor, options).Samples);
    }

    [TestMethod]
    public void SurveyReportsInsufficientDataWithoutThrowing()
    {
        var extractor = new FeatureExtractor(FeatureSet.Core, 5);
        var counts = DatasetBuilder.Survey(RandomCandles(40), extractor, new DatasetOptions(10));
        Assert.IsFalse(counts.IsSplittable);
        Assert.IsFalse(DatasetBuilder.Estimate(0, extractor, new DatasetOptions(10)).IsSplittable);
    }
}