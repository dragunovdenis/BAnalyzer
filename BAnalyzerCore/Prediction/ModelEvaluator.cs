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
/// Predictions of a model on a range of candles together with their evaluation.
/// Sample "i" predicts candle <c>Candles[TargetIndices[i]]</c>.
/// </summary>
public sealed record RangeEvaluation
{
    /// <summary>The candles the evaluation is based on.</summary>
    public IReadOnlyList<KLine> Candles { get; init; }

    /// <summary>Indices (in <see cref="Candles"/>) of the predicted candles.</summary>
    public int[] TargetIndices { get; init; }

    /// <summary>Predicted probabilities of "up".</summary>
    public double[] PUp { get; init; }

    /// <summary>Labels (1 - up, 0 - down, 0.5 - tie).</summary>
    public double[] Labels { get; init; }

    /// <summary>Log-returns of the predicted candles.</summary>
    public double[] NextReturns { get; init; }

    /// <summary>Log-returns of the candles preceding the predicted ones.</summary>
    public double[] LastReturns { get; init; }

    /// <summary>Evaluation of the predictions.</summary>
    public DirectionReport Report { get; init; }

    /// <summary>Number of samples.</summary>
    public int Count => TargetIndices.Length;
}

/// <summary>
/// Evaluates a model on arbitrary (e.g. re-read from the cache) candles.
/// </summary>
public static class ModelEvaluator
{
    /// <summary>
    /// Number of candles preceding a predicted candle that are needed to predict it.
    /// </summary>
    public static int GetLeadCandles(PredictorModelInfo info) => info.Depth + info.VolumeLookback;

    /// <summary>
    /// Predicts and evaluates all the candles of the given chronological series whose open times belong to
    /// [<paramref name="firstTarget"/>, <paramref name="lastTarget"/>] and that can be predicted (the window
    /// is valid and the direction of the candle is defined). On the time range of a dataset segment the result
    /// coincides with the evaluation of the segment by <see cref="RnnTrainer.Evaluate"/>. The candles of the auxiliary
    /// coin are required if and only if the model has one.
    /// </summary>
    public static RangeEvaluation Evaluate(PredictorModel model, IReadOnlyList<KLine> candles,
        DateTime firstTarget, DateTime lastTarget, IReadOnlyList<KLine> auxiliaryCandles = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(candles);

        var predictions = model.PredictSeries(candles, auxiliaryCandles);
        var tieThreshold = model.Info.TieThreshold;
        var targets = new List<int>();
        var pUp = new List<double>();
        var labels = new List<double>();
        var nextReturns = new List<double>();
        var lastReturns = new List<double>();

        for (var t = 1; t + 1 < candles.Count; t++)
        {
            var target = candles[t + 1];

            if (double.IsNaN(predictions[t]) || target.OpenTime < firstTarget || target.OpenTime > lastTarget ||
                !FeatureExtractor.IsUsable(target))
                continue;

            var nextReturn = Math.Log(target.ClosePrice / candles[t].ClosePrice);

            if (!double.IsFinite(nextReturn))
                continue;

            targets.Add(t + 1);
            pUp.Add(predictions[t]);
            labels.Add(DatasetBuilder.ToLabel(nextReturn, tieThreshold));
            nextReturns.Add(nextReturn);
            lastReturns.Add(Math.Log(candles[t].ClosePrice / candles[t - 1].ClosePrice));
        }

        return new RangeEvaluation
        {
            Candles = candles,
            TargetIndices = targets.ToArray(),
            PUp = pUp.ToArray(),
            Labels = labels.ToArray(),
            NextReturns = nextReturns.ToArray(),
            LastReturns = lastReturns.ToArray(),
            Report = DirectionEvaluator.Evaluate(pUp, labels, nextReturns, lastReturns),
        };
    }
}
