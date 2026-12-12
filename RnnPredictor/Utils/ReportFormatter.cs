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

using System.Globalization;
using System.Text;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;

namespace RnnPredictor.Utils;

/// <summary>
/// Human-readable representation of evaluation results.
/// </summary>
public static class ReportFormatter
{
    /// <summary>
    /// Significance level used for verdicts.
    /// </summary>
    public const double SignificanceLevel = 0.05;

    /// <summary>
    /// Formats the given share as percents.
    /// </summary>
    public static string Percent(double value, int decimals = 1) => double.IsFinite(value)
        ? (100 * value).ToString("F" + decimals, CultureInfo.InvariantCulture) + " %" : "n/a";

    /// <summary>
    /// Formats the given proportion as "value [lower – upper]".
    /// </summary>
    public static string Interval(Proportion p) => p == null || p.Trials == 0 ? "n/a"
        : $"{Percent(p.Value)} [{Percent(p.Lower)} – {Percent(p.Upper)}]";

    /// <summary>
    /// Formats the given proportion as "value ± half-width of the confidence interval".
    /// </summary>
    public static string Compact(Proportion p) => p == null || p.Trials == 0 ? "n/a"
        : $"{Percent(p.Value)} ± {Percent(0.5 * (p.Upper - p.Lower))}";

    /// <summary>
    /// Formats the given p-value.
    /// </summary>
    public static string PValue(double p) => !double.IsFinite(p) ? "n/a"
        : p < 0.001 ? "< 0.001" : p.ToString("F3", CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats the given p-value as "p = value" or "p &lt; 0.001".
    /// </summary>
    public static string PStatement(double p) => double.IsFinite(p) && p < 0.001 ? "p < 0.001" : $"p = {PValue(p)}";

    /// <summary>
    /// Formats the given number with the given number of decimals.
    /// </summary>
    public static string Number(double value, int decimals = 4) => double.IsFinite(value)
        ? value.ToString("F" + decimals, CultureInfo.InvariantCulture) : "n/a";

    /// <summary>
    /// Formats the given price (two decimals for prices of at least 1, up to six significant decimals otherwise).
    /// </summary>
    public static string Price(double price) => !double.IsFinite(price) ? "n/a"
        : Math.Abs(price) >= 1 ? price.ToString("N2", CultureInfo.CurrentCulture) : price.ToString("0.######", CultureInfo.CurrentCulture);

    /// <summary>
    /// Formats the given duration.
    /// </summary>
    public static string Duration(TimeSpan span) => span.TotalHours >= 1
        ? $"{(int)span.TotalHours} h {span.Minutes:D2} min"
        : span.TotalMinutes >= 1 ? $"{span.Minutes} min {span.Seconds:D2} s" : $"{span.TotalSeconds:F0} s";

    /// <summary>
    /// One-line verdict on whether the predictions beat the naive baselines.
    /// </summary>
    public static string Verdict(DirectionReport report)
    {
        if (report == null || report.Accuracy == null || report.Accuracy.Trials == 0)
            return "No samples to evaluate.";

        var baseline = Math.Max(report.MajorityAccuracy, report.PersistenceAccuracy);

        if (report.PValue < SignificanceLevel)
            return $"Beats the best naive baseline ({Percent(baseline)}), {PStatement(report.PValue)}.";

        return $"Not distinguishable from the best naive baseline ({Percent(baseline)}), {PStatement(report.PValue)}.";
    }

    /// <summary>
    /// Multi-line summary of the given report.
    /// </summary>
    public static string Summary(string title, DirectionReport report)
    {
        if (report == null)
            return $"{title}: n/a";

        var sb = new StringBuilder();
        sb.AppendLine($"{title} ({report.SampleCount:N0} samples, {report.TieCount:N0} ties, base rate up {Percent(report.BaseRate)}):");
        sb.AppendLine($"   accuracy {Interval(report.Accuracy)}, majority {Percent(report.MajorityAccuracy)}, " +
                      $"persistence {Percent(report.PersistenceAccuracy)}, {PStatement(report.PValue)}");
        sb.AppendLine($"   log-loss {Number(report.LogLoss)} (base rate {Number(report.BaselineLogLoss)}, skill {Percent(report.LogLossSkill, 2)}), " +
                      $"AUC {Number(report.Auc, 3)}");
        sb.Append($"   {Verdict(report)}");
        return sb.ToString();
    }

    /// <summary>
    /// Describes the reason the training stopped.
    /// </summary>
    public static string StopReason(TrainingStopReason reason) => reason switch
    {
        TrainingStopReason.MaxEpochs => "maximal number of epochs reached",
        TrainingStopReason.EarlyStop => "early stop (no improvement on validation)",
        TrainingStopReason.Cancelled => "stopped by the user",
        TrainingStopReason.Diverged => "diverged (non-finite loss)",
        _ => reason.ToString(),
    };

    /// <summary>
    /// Formats the given prediction target as "symbol (+auxiliary symbol) · granularity · exchange".
    /// </summary>
    public static string Target(string symbol, string auxiliarySymbol, TimeGranularity granularity, string exchange) =>
        $"{symbol}{(string.IsNullOrEmpty(auxiliarySymbol) ? "" : $" (+{auxiliarySymbol})")} · {granularity.Name} · {exchange}";

    /// <summary>
    /// Formats the target and the architecture of the given model.
    /// </summary>
    public static string Model(PredictorModelInfo info) =>
        $"{Target(info.Symbol, info.AuxiliarySymbol, info.Granularity, info.Exchange)} · depth {info.Depth} · " +
        $"hidden [{string.Join(",", info.HiddenLayers)}]";
}
