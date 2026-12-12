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
/// Sets of features that can be extracted from k-lines.
/// </summary>
[Flags]
public enum FeatureSet
{
    /// <summary>
    /// Log-return, candle body, upper and lower wicks and relative volume.
    /// </summary>
    Core = 1,

    /// <summary>
    /// Taker buy/sell imbalance (requires taker volumes, which Bybit does not report).
    /// </summary>
    TakerImbalance = 2,

    /// <summary>
    /// Sine and cosine of hour-of-day and day-of-week.
    /// </summary>
    Calendar = 4,

    /// <summary>
    /// The core features of an auxiliary coin (requires the candles of the auxiliary coin).
    /// </summary>
    Auxiliary = 8,
}

/// <summary>
/// Extracts per-candle features from a chronological series of k-lines (see the design document, §4.2).
/// </summary>
public sealed class FeatureExtractor
{
    /// <summary>
    /// Version of the feature definitions; must be increased whenever any of the definitions changes,
    /// so that models trained with the previous definitions are not applied to the new features.
    /// </summary>
    public const int Version = 1;

    /// <summary>
    /// Small number guarding the relative volume against zero volumes.
    /// </summary>
    public const double VolumeEpsilon = 1e-9;

    /// <summary>
    /// The feature set.
    /// </summary>
    public FeatureSet Set { get; }

    /// <summary>
    /// Number of previous candles whose mean volume is used to compute the relative volume.
    /// </summary>
    public int VolumeLookback { get; }

    /// <summary>
    /// Number of features per candle.
    /// </summary>
    public int FeatureCount { get; }

    /// <summary>
    /// Number of features of the target coin per candle (the auxiliary features follow them).
    /// </summary>
    public int TargetFeatureCount { get; }

    /// <summary>
    /// Number of the core features (see <see cref="FeatureSet.Core"/>) per candle.
    /// </summary>
    public const int CoreFeatureCount = 5;

    /// <summary>
    /// Number of features of the auxiliary coin per candle (its core features).
    /// </summary>
    public const int AuxiliaryFeatureCount = CoreFeatureCount;

    /// <summary>
    /// "True" if the features include those of an auxiliary coin.
    /// </summary>
    public bool HasAuxiliary => Set.HasFlag(FeatureSet.Auxiliary);

    /// <summary>
    /// Number of (valid) candles needed before a candle to compute its features.
    /// </summary>
    public int WarmUp => VolumeLookback;

    /// <summary>
    /// Constructor.
    /// </summary>
    public FeatureExtractor(FeatureSet set, int volumeLookback = 20)
    {
        if (!set.HasFlag(FeatureSet.Core))
            throw new ArgumentException("The core features are mandatory", nameof(set));

        if ((set & ~(FeatureSet.Core | FeatureSet.TakerImbalance | FeatureSet.Calendar | FeatureSet.Auxiliary)) != 0)
            throw new ArgumentException("Unknown features requested", nameof(set));

        ArgumentOutOfRangeException.ThrowIfLessThan(volumeLookback, 1);

        Set = set;
        VolumeLookback = volumeLookback;
        TargetFeatureCount = CoreFeatureCount + (set.HasFlag(FeatureSet.TakerImbalance) ? 1 : 0) +
                             (set.HasFlag(FeatureSet.Calendar) ? 4 : 0);
        FeatureCount = TargetFeatureCount + (HasAuxiliary ? AuxiliaryFeatureCount : 0);
    }

    /// <summary>
    /// Returns "true" if the given k-line can be used to compute features.
    /// </summary>
    public static bool IsUsable(KLine kLine) =>
        kLine != null && !kLine.IsInvalid() &&
        kLine.OpenPrice > 0 && kLine.ClosePrice > 0 && kLine.HighPrice > 0 && kLine.LowPrice > 0 &&
        double.IsFinite(kLine.OpenPrice) && double.IsFinite(kLine.ClosePrice) &&
        double.IsFinite(kLine.HighPrice) && double.IsFinite(kLine.LowPrice) &&
        double.IsFinite(kLine.Volume) && kLine.Volume >= 0;

    /// <summary>
    /// Returns features of the given chronological series of <paramref name="candles"/> as a row-major
    /// matrix (one row of <see cref="FeatureCount"/> elements per candle). The features of a candle are
    /// valid (see <paramref name="valid"/>) only if the candle itself and <see cref="WarmUp"/> candles
    /// preceding it are usable (see <see cref="IsUsable"/>); rows of invalid candles are filled with zeros.
    /// Throws if the feature set includes the auxiliary features.
    /// </summary>
    public double[] Extract(IReadOnlyList<KLine> candles, out bool[] valid) => Extract(candles, null, out valid);

    /// <summary>
    /// The same as <see cref="Extract(IReadOnlyList{KLine}, out bool[])"/>, but each row also contains the
    /// core features of the candle of <paramref name="auxiliaryCandles"/> having the same open time; a row is
    /// valid only if the features of both coins are valid (an auxiliary candle missing in
    /// <paramref name="auxiliaryCandles"/> counts as invalid). The auxiliary candles are required if and only if
    /// the feature set includes the auxiliary features; they must be chronological but need not cover the
    /// same period as <paramref name="candles"/>.
    /// </summary>
    public double[] Extract(IReadOnlyList<KLine> candles, IReadOnlyList<KLine> auxiliaryCandles, out bool[] valid)
    {
        ArgumentNullException.ThrowIfNull(candles);

        if (HasAuxiliary != (auxiliaryCandles != null))
            throw new ArgumentException(HasAuxiliary ? "The candles of the auxiliary coin are required"
                : "The feature set does not include auxiliary features", nameof(auxiliaryCandles));

        if (!HasAuxiliary)
            return ExtractRows(candles, Set, FeatureCount, out valid);

        var target = ExtractRows(candles, Set & ~FeatureSet.Auxiliary, TargetFeatureCount, out valid);
        var auxiliary = ExtractRows(Align(candles, auxiliaryCandles), FeatureSet.Core, AuxiliaryFeatureCount, out var auxiliaryValid);
        var result = new double[candles.Count * FeatureCount];

        for (var i = 0; i < candles.Count; i++)
        {
            valid[i] &= auxiliaryValid[i];

            if (!valid[i])
                continue;

            target.AsSpan(i * TargetFeatureCount, TargetFeatureCount).CopyTo(result.AsSpan(i * FeatureCount));
            auxiliary.AsSpan(i * AuxiliaryFeatureCount, AuxiliaryFeatureCount)
                .CopyTo(result.AsSpan(i * FeatureCount + TargetFeatureCount));
        }

        return result;
    }

    /// <summary>
    /// Returns the candles of <paramref name="auxiliaryCandles"/> whose open times coincide with those of the
    /// corresponding <paramref name="candles"/>; missing ones are replaced with invalid candles.
    /// </summary>
    public static KLine[] Align(IReadOnlyList<KLine> candles, IReadOnlyList<KLine> auxiliaryCandles)
    {
        ArgumentNullException.ThrowIfNull(candles);
        ArgumentNullException.ThrowIfNull(auxiliaryCandles);

        var byOpenTime = new Dictionary<DateTime, KLine>(auxiliaryCandles.Count);

        foreach (var candle in auxiliaryCandles)
            byOpenTime[candle.OpenTime] = candle;

        var result = new KLine[candles.Count];

        for (var i = 0; i < candles.Count; i++)
            result[i] = byOpenTime.TryGetValue(candles[i].OpenTime, out var candle)
                ? candle : KLine.Invalid(candles[i].OpenTime, candles[i].CloseTime);

        return result;
    }

    /// <summary>
    /// Extracts the given (non-auxiliary) feature set of the given candles.
    /// </summary>
    private double[] ExtractRows(IReadOnlyList<KLine> candles, FeatureSet set, int featureCount, out bool[] valid)
    {
        var result = new double[candles.Count * featureCount];
        valid = new bool[candles.Count];

        // Number of consecutive usable candles ending at the current one.
        var usableRun = 0;

        for (var i = 0; i < candles.Count; i++)
        {
            var candle = candles[i];

            if (!IsUsable(candle))
            {
                usableRun = 0;
                continue;
            }

            usableRun++;

            if (usableRun > WarmUp)
            {
                // The sum is recomputed (rather than updated incrementally), so that the features of a candle
                // do not depend, even in the last bits, on where the series starts: recurrent nets can amplify
                // such tiny differences.
                var volumeSum = 0.0;

                for (var j = i - VolumeLookback; j < i; j++)
                    volumeSum += candles[j].Volume;

                var row = result.AsSpan(i * featureCount, featureCount);
                valid[i] = Fill(row, set, candles[i - 1], candle, volumeSum / VolumeLookback);

                if (!valid[i])
                    row.Clear();
            }
        }

        return result;
    }

    /// <summary>
    /// Fills the given <paramref name="row"/> with the features of the given <paramref name="candle"/>.
    /// Returns "false" if some of the features are not finite.
    /// </summary>
    private static bool Fill(Span<double> row, FeatureSet set, KLine previous, KLine candle, double meanVolume)
    {
        var open = candle.OpenPrice;
        var close = candle.ClosePrice;

        row[0] = Math.Log(close / previous.ClosePrice);
        row[1] = Math.Log(close / open);
        row[2] = Math.Log(candle.HighPrice / Math.Max(open, close));
        row[3] = Math.Log(Math.Min(open, close) / candle.LowPrice);
        row[4] = Math.Log((candle.Volume + VolumeEpsilon) / (meanVolume + VolumeEpsilon));

        var id = CoreFeatureCount;

        if (set.HasFlag(FeatureSet.TakerImbalance))
            row[id++] = candle.Volume > 0 ? 2 * candle.TakerBuyBaseVolume / candle.Volume - 1 : 0;

        if (set.HasFlag(FeatureSet.Calendar))
        {
            var time = candle.OpenTime;
            var hourAngle = 2 * Math.PI * (time.Hour + time.Minute / 60.0) / 24;
            var dayAngle = 2 * Math.PI * (int)time.DayOfWeek / 7;
            row[id++] = Math.Sin(hourAngle);
            row[id++] = Math.Cos(hourAngle);
            row[id++] = Math.Sin(dayAngle);
            row[id] = Math.Cos(dayAngle);
        }

        foreach (var x in row)
            if (!double.IsFinite(x))
                return false;

        return true;
    }
}
