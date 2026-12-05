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

        if ((set & ~(FeatureSet.Core | FeatureSet.TakerImbalance | FeatureSet.Calendar)) != 0)
            throw new ArgumentException("Unknown features requested", nameof(set));

        ArgumentOutOfRangeException.ThrowIfLessThan(volumeLookback, 1);

        Set = set;
        VolumeLookback = volumeLookback;
        FeatureCount = 5 + (set.HasFlag(FeatureSet.TakerImbalance) ? 1 : 0) +
                       (set.HasFlag(FeatureSet.Calendar) ? 4 : 0);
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
    /// </summary>
    public double[] Extract(IReadOnlyList<KLine> candles, out bool[] valid)
    {
        ArgumentNullException.ThrowIfNull(candles);

        var result = new double[candles.Count * FeatureCount];
        valid = new bool[candles.Count];

        // Number of consecutive usable candles ending at the current one.
        var usableRun = 0;
        // Sum of the volumes of the previous "VolumeLookback" candles.
        var volumeSum = 0.0;

        for (var i = 0; i < candles.Count; i++)
        {
            var candle = candles[i];

            if (!IsUsable(candle))
            {
                usableRun = 0;
                volumeSum = 0;
                continue;
            }

            if (usableRun > WarmUp)
                volumeSum -= candles[i - WarmUp - 1].Volume;

            usableRun++;

            if (usableRun > WarmUp)
            {
                var row = result.AsSpan(i * FeatureCount, FeatureCount);
                valid[i] = Fill(row, candles[i - 1], candle, volumeSum / VolumeLookback);

                if (!valid[i])
                    row.Clear();
            }

            volumeSum += candle.Volume;
        }

        return result;
    }

    /// <summary>
    /// Fills the given <paramref name="row"/> with the features of the given <paramref name="candle"/>.
    /// Returns "false" if some of the features are not finite.
    /// </summary>
    private bool Fill(Span<double> row, KLine previous, KLine candle, double meanVolume)
    {
        var open = candle.OpenPrice;
        var close = candle.ClosePrice;

        row[0] = Math.Log(close / previous.ClosePrice);
        row[1] = Math.Log(close / open);
        row[2] = Math.Log(candle.HighPrice / Math.Max(open, close));
        row[3] = Math.Log(Math.Min(open, close) / candle.LowPrice);
        row[4] = Math.Log((candle.Volume + VolumeEpsilon) / (meanVolume + VolumeEpsilon));

        var id = 5;

        if (Set.HasFlag(FeatureSet.TakerImbalance))
            row[id++] = candle.Volume > 0 ? 2 * candle.TakerBuyBaseVolume / candle.Volume - 1 : 0;

        if (Set.HasFlag(FeatureSet.Calendar))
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
