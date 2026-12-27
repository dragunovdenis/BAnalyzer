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

namespace BAnalyzerCore.Prediction;

/// <summary>
/// A share of successes together with its 95% Wilson confidence interval.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record Proportion
{
    /// <summary>Number of successes.</summary>
    [DataMember] public int Successes { get; init; }

    /// <summary>Number of trials.</summary>
    [DataMember] public int Trials { get; init; }

    /// <summary>Share of successes (NaN if there are no trials).</summary>
    public double Value => Trials > 0 ? (double)Successes / Trials : double.NaN;

    /// <summary>Lower bound of the 95% Wilson interval.</summary>
    [DataMember] public double Lower { get; init; }

    /// <summary>Upper bound of the 95% Wilson interval.</summary>
    [DataMember] public double Upper { get; init; }

    /// <summary>
    /// Returns a proportion with the given number of successes and trials.
    /// </summary>
    public static Proportion Create(int successes, int trials)
    {
        var (lower, upper) = DirectionEvaluator.WilsonInterval(successes, trials);
        return new Proportion { Successes = successes, Trials = trials, Lower = lower, Upper = upper };
    }
}

/// <summary>
/// A bin of the reliability (calibration) table.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record CalibrationBin
{
    /// <summary>Lower bound of the predicted probabilities in the bin.</summary>
    [DataMember] public double From { get; init; }

    /// <summary>Upper bound of the predicted probabilities in the bin.</summary>
    [DataMember] public double To { get; init; }

    /// <summary>Number of samples in the bin.</summary>
    [DataMember] public int Count { get; init; }

    /// <summary>Mean predicted probability of "up" (NaN if the bin is empty).</summary>
    [DataMember] public double MeanPredicted { get; init; }

    /// <summary>Observed frequency of "up", ties counting as halves (NaN if the bin is empty).</summary>
    [DataMember] public double Observed { get; init; }
}

/// <summary>
/// Statistics of the samples on which the model is at least as confident as the given threshold.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record ConfidenceBucket
{
    /// <summary>Minimal value of |p - 0.5| of the samples in the bucket.</summary>
    [DataMember] public double MinConfidence { get; init; }

    /// <summary>Number of samples in the bucket.</summary>
    [DataMember] public int Count { get; init; }

    /// <summary>Share of all the samples that fall into the bucket.</summary>
    [DataMember] public double Coverage { get; init; }

    /// <summary>Accuracy on the non-tie samples of the bucket.</summary>
    [DataMember] public Proportion Accuracy { get; init; }

    /// <summary>Number of samples predicted to go up.</summary>
    [DataMember] public int UpCount { get; init; }

    /// <summary>Mean next-candle log-return of the samples predicted to go up (NaN if none).</summary>
    [DataMember] public double UpMeanReturn { get; init; }

    /// <summary>Median next-candle log-return of the samples predicted to go up (NaN if none).</summary>
    [DataMember] public double UpMedianReturn { get; init; }

    /// <summary>Number of samples predicted to go down.</summary>
    [DataMember] public int DownCount { get; init; }

    /// <summary>Mean next-candle log-return of the samples predicted to go down (NaN if none).</summary>
    [DataMember] public double DownMeanReturn { get; init; }

    /// <summary>Median next-candle log-return of the samples predicted to go down (NaN if none).</summary>
    [DataMember] public double DownMedianReturn { get; init; }
}

/// <summary>
/// Result of an informational (not advice) backtest; all the returns are summed log-returns net of fees.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record BacktestSummary
{
    /// <summary>Probability threshold of entering a long position (a short one is entered below 1 - threshold).</summary>
    [DataMember] public double Threshold { get; init; }

    /// <summary>Fee per side (as a fraction of the traded amount).</summary>
    [DataMember] public double Fee { get; init; }

    /// <summary>Total log-return of the long-only strategy.</summary>
    [DataMember] public double LongOnlyReturn { get; init; }

    /// <summary>Number of position changes of the long-only strategy.</summary>
    [DataMember] public int LongOnlyTrades { get; init; }

    /// <summary>Total log-return of the long/short strategy.</summary>
    [DataMember] public double LongShortReturn { get; init; }

    /// <summary>Number of position changes (sides traded) of the long/short strategy.</summary>
    [DataMember] public int LongShortTrades { get; init; }

    /// <summary>Total log-return of buying at the beginning and selling at the end.</summary>
    [DataMember] public double BuyAndHoldReturn { get; init; }

    /// <summary>Cumulative log-return of the long-only strategy after each sample (not persisted).</summary>
    public double[] LongOnlyCurve { get; init; }

    /// <summary>Cumulative log-return of the long/short strategy after each sample (not persisted).</summary>
    public double[] LongShortCurve { get; init; }

    /// <summary>Cumulative log-return of the buy-and-hold strategy after each sample (not persisted).</summary>
    public double[] BuyAndHoldCurve { get; init; }
}

/// <summary>
/// Quality of direction predictions on a set of samples (see the design document, §5.6).
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record DirectionReport
{
    /// <summary>Number of samples.</summary>
    [DataMember] public int SampleCount { get; init; }

    /// <summary>Number of samples labeled as ties.</summary>
    [DataMember] public int TieCount { get; init; }

    /// <summary>Share of "up" among non-tie samples.</summary>
    [DataMember] public double BaseRate { get; init; }

    /// <summary>Accuracy (threshold 0.5) on non-tie samples.</summary>
    [DataMember] public Proportion Accuracy { get; init; }

    /// <summary>Mean of the true positive and true negative rates.</summary>
    [DataMember] public double BalancedAccuracy { get; init; }

    /// <summary>Accuracy of always predicting the majority class (of the evaluated samples).</summary>
    [DataMember] public double MajorityAccuracy { get; init; }

    /// <summary>Accuracy of repeating the direction of the last candle.</summary>
    [DataMember] public double PersistenceAccuracy { get; init; }

    /// <summary>One-sided binomial p-value of the accuracy against the best baseline accuracy.</summary>
    [DataMember] public double PValue { get; init; }

    /// <summary>Mean cross-entropy.</summary>
    [DataMember] public double LogLoss { get; init; }

    /// <summary>Mean cross-entropy of constantly predicting the base rate.</summary>
    [DataMember] public double BaselineLogLoss { get; init; }

    /// <summary>1 - LogLoss / BaselineLogLoss.</summary>
    public double LogLossSkill => 1 - LogLoss / BaselineLogLoss;

    /// <summary>Mean squared difference between the predicted probability and the label.</summary>
    [DataMember] public double Brier { get; init; }

    /// <summary>Brier score of constantly predicting the base rate.</summary>
    [DataMember] public double BaselineBrier { get; init; }

    /// <summary>1 - Brier / BaselineBrier.</summary>
    public double BrierSkill => 1 - Brier / BaselineBrier;

    /// <summary>Area under the ROC curve on non-tie samples (NaN if only one class is present).</summary>
    [DataMember] public double Auc { get; init; }

    /// <summary>Reliability table.</summary>
    [DataMember] public CalibrationBin[] Calibration { get; init; }

    /// <summary>Statistics per confidence threshold.</summary>
    [DataMember] public ConfidenceBucket[] ConfidenceBuckets { get; init; }

    /// <summary>Informational backtest.</summary>
    [DataMember] public BacktestSummary Backtest { get; init; }
}

/// <summary>
/// Evaluates quality of direction predictions.
/// </summary>
public static class DirectionEvaluator
{
    /// <summary>
    /// Probabilities are clipped to [Epsilon, 1 - Epsilon] when computing cross-entropy.
    /// </summary>
    public const double Epsilon = 1e-7;

    /// <summary>
    /// Default confidence thresholds of the buckets.
    /// </summary>
    public static readonly double[] DefaultConfidenceThresholds = [0, 0.05, 0.10, 0.15, 0.20];

    /// <summary>
    /// Default probability threshold of the backtest.
    /// </summary>
    public const double DefaultBacktestThreshold = 0.55;

    /// <summary>
    /// Default fee per side of the backtest.
    /// </summary>
    public const double DefaultFee = 0.001;

    private const double Z95 = 1.959963984540054;

    /// <summary>
    /// Cross-entropy of the predicted probability <paramref name="p"/> with respect to the (soft) label <paramref name="y"/>.
    /// </summary>
    public static double CrossEntropy(double p, double y)
    {
        p = Math.Clamp(p, Epsilon, 1 - Epsilon);
        return -(y * Math.Log(p) + (1 - y) * Math.Log(1 - p));
    }

    /// <summary>
    /// Returns "true" if the given label is a tie.
    /// </summary>
    public static bool IsTie(double label) => label != 0.0 && label != 1.0;

    /// <summary>
    /// Returns "true" if the given probability means "up".
    /// </summary>
    public static bool PredictsUp(double p) => p > 0.5;

    /// <summary>
    /// Mean cross-entropy and accuracy (on non-ties) of the given predictions.
    /// </summary>
    public static (double LogLoss, double Accuracy) LossAndAccuracy(ReadOnlySpan<double> pUp, ReadOnlySpan<double> labels)
    {
        if (pUp.Length != labels.Length)
            throw new ArgumentException("Inconsistent sizes");

        var loss = 0.0;
        var correct = 0;
        var nonTies = 0;

        for (var i = 0; i < pUp.Length; i++)
        {
            loss += CrossEntropy(pUp[i], labels[i]);

            if (IsTie(labels[i]))
                continue;

            nonTies++;

            if (PredictsUp(pUp[i]) == (labels[i] == 1.0))
                correct++;
        }

        return (pUp.Length > 0 ? loss / pUp.Length : double.NaN, nonTies > 0 ? (double)correct / nonTies : double.NaN);
    }

    /// <summary>
    /// 95% Wilson confidence interval of a binomial proportion.
    /// </summary>
    public static (double Lower, double Upper) WilsonInterval(int successes, int trials)
    {
        if (trials <= 0)
            return (double.NaN, double.NaN);

        var p = (double)successes / trials;
        var z2 = Z95 * Z95;
        var denominator = 1 + z2 / trials;
        var center = (p + z2 / (2 * trials)) / denominator;
        var halfWidth = Z95 * Math.Sqrt(p * (1 - p) / trials + z2 / (4.0 * trials * trials)) / denominator;
        return (Math.Max(0, center - halfWidth), Math.Min(1, center + halfWidth));
    }

    /// <summary>
    /// Probability of at least <paramref name="successes"/> successes in <paramref name="trials"/>
    /// Bernoulli trials with success probability <paramref name="p"/>.
    /// </summary>
    public static double BinomialUpperTail(int successes, int trials, double p)
    {
        if (successes <= 0)
            return 1.0;

        if (successes > trials)
            return 0.0;

        if (p <= 0)
            return 0.0;

        if (p >= 1)
            return 1.0;

        var logP = Math.Log(p);
        var logQ = Math.Log(1 - p);
        // log C(n, k) computed incrementally.
        var logBinomial = 0.0;

        for (var i = 1; i <= successes; i++)
            logBinomial += Math.Log(trials - successes + i) - Math.Log(i);

        var maxLogTerm = double.NegativeInfinity;
        var logTerms = new double[trials - successes + 1];

        for (var k = successes; k <= trials; k++)
        {
            if (k > successes)
                logBinomial += Math.Log(trials - k + 1) - Math.Log(k);

            var logTerm = logBinomial + k * logP + (trials - k) * logQ;
            logTerms[k - successes] = logTerm;
            maxLogTerm = Math.Max(maxLogTerm, logTerm);
        }

        var sum = logTerms.Sum(x => Math.Exp(x - maxLogTerm));
        return Math.Min(1.0, Math.Exp(maxLogTerm + Math.Log(sum)));
    }

    /// <summary>
    /// Area under the ROC curve (ties of scores get averaged ranks); NaN if only one class is present.
    /// </summary>
    public static double Auc(IReadOnlyList<double> scores, IReadOnlyList<bool> positives)
    {
        var order = Enumerable.Range(0, scores.Count).OrderBy(i => scores[i]).ToArray();
        var positiveRankSum = 0.0;
        var positiveCount = 0;

        for (var i = 0; i < order.Length;)
        {
            var j = i;

            while (j + 1 < order.Length && scores[order[j + 1]] == scores[order[i]])
                j++;

            var averageRank = (i + j) / 2.0 + 1;

            for (var k = i; k <= j; k++)
                if (positives[order[k]])
                {
                    positiveRankSum += averageRank;
                    positiveCount++;
                }

            i = j + 1;
        }

        var negativeCount = order.Length - positiveCount;

        if (positiveCount == 0 || negativeCount == 0)
            return double.NaN;

        return (positiveRankSum - positiveCount * (positiveCount + 1.0) / 2) / ((double)positiveCount * negativeCount);
    }

    /// <summary>
    /// Returns the ROC curve: false and true positive rates for all the thresholds (from the highest score
    /// to the lowest one; samples with equal scores form one step). Both rates start at 0 and end at 1.
    /// Returns empty arrays if only one class is present.
    /// </summary>
    public static (double[] FalsePositiveRates, double[] TruePositiveRates) RocCurve(IReadOnlyList<double> scores,
        IReadOnlyList<bool> positives)
    {
        ArgumentNullException.ThrowIfNull(scores);
        ArgumentNullException.ThrowIfNull(positives);

        var positiveCount = positives.Count(x => x);
        var negativeCount = positives.Count - positiveCount;

        if (positiveCount == 0 || negativeCount == 0)
            return ([], []);

        var order = Enumerable.Range(0, scores.Count).OrderByDescending(i => scores[i]).ToArray();
        var fpr = new List<double> { 0 };
        var tpr = new List<double> { 0 };
        var truePositives = 0;
        var falsePositives = 0;

        for (var i = 0; i < order.Length;)
        {
            var j = i;

            while (j < order.Length && scores[order[j]] == scores[order[i]])
            {
                if (positives[order[j]])
                    truePositives++;
                else
                    falsePositives++;

                j++;
            }

            fpr.Add((double)falsePositives / negativeCount);
            tpr.Add((double)truePositives / positiveCount);
            i = j;
        }

        return (fpr.ToArray(), tpr.ToArray());
    }

    /// <summary>
    /// Returns the median of the given values (NaN if there are none).
    /// </summary>
    private static double Median(List<double> values)
    {
        if (values.Count == 0)
            return double.NaN;

        values.Sort();
        var mid = values.Count / 2;
        return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }

    /// <summary>
    /// Evaluates the given predictions.
    /// </summary>
    /// <param name="pUp">Predicted probabilities of the next candle going up.</param>
    /// <param name="labels">Actual labels (1 - up, 0 - down, 0.5 - tie).</param>
    /// <param name="nextReturns">Log-returns of the predicted candles.</param>
    /// <param name="lastReturns">Log-returns of the last candles preceding the predicted ones.</param>
    /// <param name="confidenceThresholds">Confidence thresholds of the buckets (defaults to <see cref="DefaultConfidenceThresholds"/>).</param>
    /// <param name="backtestThreshold">Probability threshold of the backtest.</param>
    /// <param name="fee">Fee per side of the backtest.</param>
    public static DirectionReport Evaluate(IReadOnlyList<double> pUp, IReadOnlyList<double> labels,
        IReadOnlyList<double> nextReturns, IReadOnlyList<double> lastReturns,
        IReadOnlyList<double> confidenceThresholds = null,
        double backtestThreshold = DefaultBacktestThreshold, double fee = DefaultFee)
    {
        ArgumentNullException.ThrowIfNull(pUp);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(nextReturns);
        ArgumentNullException.ThrowIfNull(lastReturns);

        var n = pUp.Count;

        if (labels.Count != n || nextReturns.Count != n || lastReturns.Count != n)
            throw new ArgumentException("Inconsistent sizes of the input collections");

        var nonTieIds = Enumerable.Range(0, n).Where(i => !IsTie(labels[i])).ToArray();
        var ups = nonTieIds.Count(i => labels[i] == 1.0);
        var downs = nonTieIds.Length - ups;
        var baseRate = nonTieIds.Length > 0 ? (double)ups / nonTieIds.Length : 0.5;

        var truePositives = nonTieIds.Count(i => labels[i] == 1.0 && PredictsUp(pUp[i]));
        var trueNegatives = nonTieIds.Count(i => labels[i] == 0.0 && !PredictsUp(pUp[i]));
        var accuracy = Proportion.Create(truePositives + trueNegatives, nonTieIds.Length);

        var rates = new List<double>();

        if (ups > 0)
            rates.Add((double)truePositives / ups);

        if (downs > 0)
            rates.Add((double)trueNegatives / downs);

        var majorityAccuracy = nonTieIds.Length > 0 ? Math.Max(baseRate, 1 - baseRate) : double.NaN;
        var persistenceAccuracy = nonTieIds.Length > 0
            ? (double)nonTieIds.Count(i => lastReturns[i] > 0 == (labels[i] == 1.0)) / nonTieIds.Length : double.NaN;
        var bestBaseline = Math.Max(majorityAccuracy, persistenceAccuracy);

        var baseProbability = Math.Clamp(baseRate, Epsilon, 1 - Epsilon);
        var logLoss = 0.0;
        var baselineLogLoss = 0.0;
        var brier = 0.0;
        var baselineBrier = 0.0;

        for (var i = 0; i < n; i++)
        {
            logLoss += CrossEntropy(pUp[i], labels[i]);
            baselineLogLoss += CrossEntropy(baseProbability, labels[i]);
            brier += (pUp[i] - labels[i]) * (pUp[i] - labels[i]);
            baselineBrier += (baseProbability - labels[i]) * (baseProbability - labels[i]);
        }

        return new DirectionReport
        {
            SampleCount = n,
            TieCount = n - nonTieIds.Length,
            BaseRate = baseRate,
            Accuracy = accuracy,
            BalancedAccuracy = rates.Count > 0 ? rates.Average() : double.NaN,
            MajorityAccuracy = majorityAccuracy,
            PersistenceAccuracy = persistenceAccuracy,
            PValue = nonTieIds.Length > 0
                ? BinomialUpperTail(accuracy.Successes, accuracy.Trials, bestBaseline) : double.NaN,
            LogLoss = n > 0 ? logLoss / n : double.NaN,
            BaselineLogLoss = n > 0 ? baselineLogLoss / n : double.NaN,
            Brier = n > 0 ? brier / n : double.NaN,
            BaselineBrier = n > 0 ? baselineBrier / n : double.NaN,
            Auc = Auc(nonTieIds.Select(i => pUp[i]).ToArray(), nonTieIds.Select(i => labels[i] == 1.0).ToArray()),
            Calibration = BuildCalibration(pUp, labels),
            ConfidenceBuckets = (confidenceThresholds ?? DefaultConfidenceThresholds)
                .Select(t => BuildBucket(t, pUp, labels, nextReturns)).ToArray(),
            Backtest = RunBacktest(pUp, nextReturns, backtestThreshold, fee),
        };
    }

    /// <summary>
    /// Builds a 10-bin reliability table.
    /// </summary>
    private static CalibrationBin[] BuildCalibration(IReadOnlyList<double> pUp, IReadOnlyList<double> labels)
    {
        const int binCount = 10;
        var sumPredicted = new double[binCount];
        var sumObserved = new double[binCount];
        var counts = new int[binCount];

        for (var i = 0; i < pUp.Count; i++)
        {
            var bin = Math.Clamp((int)(pUp[i] * binCount), 0, binCount - 1);
            sumPredicted[bin] += pUp[i];
            sumObserved[bin] += labels[i];
            counts[bin]++;
        }

        return Enumerable.Range(0, binCount).Select(b => new CalibrationBin
        {
            From = (double)b / binCount,
            To = (double)(b + 1) / binCount,
            Count = counts[b],
            MeanPredicted = counts[b] > 0 ? sumPredicted[b] / counts[b] : double.NaN,
            Observed = counts[b] > 0 ? sumObserved[b] / counts[b] : double.NaN,
        }).ToArray();
    }

    /// <summary>
    /// Builds the confidence bucket for the given threshold.
    /// </summary>
    private static ConfidenceBucket BuildBucket(double threshold, IReadOnlyList<double> pUp,
        IReadOnlyList<double> labels, IReadOnlyList<double> nextReturns)
    {
        var upReturns = new List<double>();
        var downReturns = new List<double>();
        var trials = 0;
        var successes = 0;

        for (var i = 0; i < pUp.Count; i++)
        {
            // The tolerance keeps, e.g., p = 0.6 in the bucket of threshold 0.1 despite rounding errors.
            if (Math.Abs(pUp[i] - 0.5) < threshold - 1e-12)
                continue;

            var up = PredictsUp(pUp[i]);
            (up ? upReturns : downReturns).Add(nextReturns[i]);

            if (IsTie(labels[i]))
                continue;

            trials++;

            if (up == (labels[i] == 1.0))
                successes++;
        }

        var count = upReturns.Count + downReturns.Count;

        return new ConfidenceBucket
        {
            MinConfidence = threshold,
            Count = count,
            Coverage = pUp.Count > 0 ? (double)count / pUp.Count : double.NaN,
            Accuracy = Proportion.Create(successes, trials),
            UpCount = upReturns.Count,
            UpMeanReturn = upReturns.Count > 0 ? upReturns.Average() : double.NaN,
            UpMedianReturn = Median(upReturns),
            DownCount = downReturns.Count,
            DownMeanReturn = downReturns.Count > 0 ? downReturns.Average() : double.NaN,
            DownMedianReturn = Median(downReturns),
        };
    }

    /// <summary>
    /// Runs the informational backtest.
    /// </summary>
    private static BacktestSummary RunBacktest(IReadOnlyList<double> pUp, IReadOnlyList<double> nextReturns,
        double threshold, double fee)
    {
        var feeCost = -Math.Log(1 - fee);
        var n = pUp.Count;
        var longOnly = new double[n];
        var longShort = new double[n];
        var buyAndHold = new double[n];
        double longOnlyEquity = 0, longShortEquity = 0, buyAndHoldEquity = 0;
        int longOnlyPosition = 0, longShortPosition = 0, longOnlyTrades = 0, longShortTrades = 0;

        for (var i = 0; i < n; i++)
        {
            var newLongOnly = pUp[i] > threshold ? 1 : 0;
            var newLongShort = pUp[i] > threshold ? 1 : (pUp[i] < 1 - threshold ? -1 : 0);

            longOnlyTrades += Math.Abs(newLongOnly - longOnlyPosition);
            longOnlyEquity -= Math.Abs(newLongOnly - longOnlyPosition) * feeCost;
            longShortTrades += Math.Abs(newLongShort - longShortPosition);
            longShortEquity -= Math.Abs(newLongShort - longShortPosition) * feeCost;
            longOnlyPosition = newLongOnly;
            longShortPosition = newLongShort;

            if (i == 0)
                buyAndHoldEquity -= feeCost;

            longOnlyEquity += longOnlyPosition * nextReturns[i];
            longShortEquity += longShortPosition * nextReturns[i];
            buyAndHoldEquity += nextReturns[i];

            // Close all the positions at the end.
            if (i == n - 1)
            {
                longOnlyTrades += Math.Abs(longOnlyPosition);
                longOnlyEquity -= Math.Abs(longOnlyPosition) * feeCost;
                longShortTrades += Math.Abs(longShortPosition);
                longShortEquity -= Math.Abs(longShortPosition) * feeCost;
                buyAndHoldEquity -= feeCost;
            }

            longOnly[i] = longOnlyEquity;
            longShort[i] = longShortEquity;
            buyAndHold[i] = buyAndHoldEquity;
        }

        return new BacktestSummary
        {
            Threshold = threshold,
            Fee = fee,
            LongOnlyReturn = longOnlyEquity,
            LongOnlyTrades = longOnlyTrades,
            LongShortReturn = longShortEquity,
            LongShortTrades = longShortTrades,
            BuyAndHoldReturn = buyAndHoldEquity,
            LongOnlyCurve = longOnly,
            LongShortCurve = longShort,
            BuyAndHoldCurve = buyAndHold,
        };
    }
}
