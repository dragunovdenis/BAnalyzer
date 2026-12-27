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
/// Correction of the confidence of a model by the recent outcomes of its predictions: the log-odds of "up" are multiplied
/// by <paramref name="Slope"/>. The predicted direction never changes. Models tend to be too confident on data
/// that is newer than their training (see "docs/rnn-hyperparameter-search-design.md", §2.5).
/// </summary>
/// <param name="Slope">Factor of the log-odds: below 1 the model is too confident, above 1 too cautious.</param>
/// <param name="SampleCount">Number of outcomes the slope is fitted to.</param>
public sealed record ConfidenceCorrection(double Slope, int SampleCount)
{
    /// <summary>Only the outcomes of this period before the correction count.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(365);

    /// <summary>Period after which the correction has to be fitted again.</summary>
    public static readonly TimeSpan RefitInterval = TimeSpan.FromDays(30);

    /// <summary>Minimal number of outcomes: with fewer of them the slope is mostly noise.</summary>
    public const int MinSampleCount = 2_000;

    /// <summary>Maximal number of (the most recent) outcomes, which limits the work for short candles.</summary>
    public const int MaxSampleCount = 50_000;

    /// <summary>Minimal slope; it is positive, so that the direction is kept even if the model has been worse than a guess.</summary>
    public const double MinSlope = 0.01;

    /// <summary>Maximal slope.</summary>
    public const double MaxSlope = 2;

    /// <summary>
    /// "True" if <see cref="Window"/> contains enough candles of the given granularity.
    /// </summary>
    public static bool IsAvailable(TimeGranularity granularity) => Window / granularity.Span >= MinSampleCount;

    /// <summary>
    /// Returns the corrected probability of "up".
    /// </summary>
    public double Apply(double pUp) => Sigmoid(Slope * Logit(pUp));

    /// <summary>
    /// Returns the correction with the minimal log-loss on the given predictions and labels
    /// ("null" if there are fewer than <see cref="MinSampleCount"/> of them).
    /// </summary>
    public static ConfidenceCorrection Fit(IReadOnlyList<double> pUp, IReadOnlyList<double> labels)
    {
        ArgumentNullException.ThrowIfNull(pUp);
        ArgumentNullException.ThrowIfNull(labels);

        if (pUp.Count != labels.Count)
            throw new ArgumentException("Inconsistent sizes of the input collections");

        if (pUp.Count < MinSampleCount)
            return null;

        var logits = pUp.Select(Logit).ToArray();
        var (min, max) = (MinSlope, MaxSlope);

        // The log-loss is a convex function of the slope, so its derivative changes the sign at most once.
        for (var i = 0; i < 40; i++)
        {
            var slope = 0.5 * (min + max);
            var derivative = 0.0;

            for (var j = 0; j < logits.Length; j++)
                derivative += (Sigmoid(slope * logits[j]) - labels[j]) * logits[j];

            if (derivative > 0)
                max = slope;
            else
                min = slope;
        }

        return new ConfidenceCorrection(0.5 * (min + max), pUp.Count);
    }

    /// <summary>
    /// Fits the correction to the outcomes known at the given <paramref name="time"/> and not older than <see cref="Window"/>
    /// ("null" if there are too few of them). The periods must be chronological and must not include the
    /// training period, on which every model looks well calibrated.
    /// </summary>
    public static ConfidenceCorrection FitBefore(DateTime time, params IReadOnlyList<RangeEvaluation> periods)
    {
        ArgumentNullException.ThrowIfNull(periods);
        var pUp = new List<double>();
        var labels = new List<double>();

        foreach (var period in periods)
        {
            for (var i = 0; i < period.Count; i++)
            {
                var candle = period.Candles[period.TargetIndices[i]];

                if (candle.CloseTime >= time || candle.OpenTime < time - Window)
                    continue;

                pUp.Add(period.PUp[i]);
                labels.Add(period.Labels[i]);
            }
        }

        var excess = Math.Max(0, pUp.Count - MaxSampleCount);
        return Fit(pUp.Skip(excess).ToArray(), labels.Skip(excess).ToArray());
    }

    private static double Sigmoid(double x) => 1 / (1 + Math.Exp(-x));

    private static double Logit(double p)
    {
        p = Math.Clamp(p, DirectionEvaluator.Epsilon, 1 - DirectionEvaluator.Epsilon);
        return Math.Log(p / (1 - p));
    }
}

/// <summary>
/// Predictions of the test period corrected the way it would have been done live: the correction is fitted again
/// every <see cref="ConfidenceCorrection.RefitInterval"/> and only to the outcomes known by then.
/// </summary>
/// <param name="PUp">Corrected probabilities of "up" (raw ones where no correction was possible yet).</param>
/// <param name="Corrections">The fitted corrections (chronologically).</param>
/// <param name="Report">Evaluation of the corrected predictions.</param>
public sealed record CorrectedEvaluation(double[] PUp, IReadOnlyList<ConfidenceCorrection> Corrections, DirectionReport Report)
{
    /// <summary>
    /// Corrects the predictions of the <paramref name="test"/> period using its own past and the preceding
    /// <paramref name="validation"/> period. Returns "null" if there are too few outcomes for any correction.
    /// </summary>
    public static CorrectedEvaluation Create(RangeEvaluation validation, RangeEvaluation test)
    {
        ArgumentNullException.ThrowIfNull(validation);
        ArgumentNullException.ThrowIfNull(test);

        var pUp = new double[test.Count];
        var corrections = new List<ConfidenceCorrection>();
        ConfidenceCorrection correction = null;
        var nextFit = DateTime.MinValue;

        for (var i = 0; i < test.Count; i++)
        {
            var time = test.Candles[test.TargetIndices[i]].OpenTime;

            if (time >= nextFit)
            {
                correction = ConfidenceCorrection.FitBefore(time, validation, test);
                nextFit = time + ConfidenceCorrection.RefitInterval;

                if (correction != null)
                    corrections.Add(correction);
            }

            pUp[i] = correction?.Apply(test.PUp[i]) ?? test.PUp[i];
        }

        return corrections.Count == 0 ? null : new CorrectedEvaluation(pUp, corrections,
            DirectionEvaluator.Evaluate(pUp, test.Labels, test.NextReturns, test.LastReturns));
    }
}
