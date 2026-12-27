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

using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using BAnalyzer.DataStructures;
using BAnalyzer.Utils;
using BAnalyzerCore.Prediction;
using RnnPredictor.Controllers;
using RnnPredictor.DataStructures;
using RnnPredictor.Utils;
using ScottPlot;

namespace RnnPredictor.Controls;

/// <summary>
/// A row of the metrics table.
/// </summary>
public sealed record MetricRow(string Metric, HelpTopic Help, string Train, string Validation, string Test, string Corrected);

/// <summary>
/// A row of the confidence-bucket table.
/// </summary>
public sealed record BucketRow(string Threshold, string Count, string Coverage, string Accuracy, string Up, string Down);

/// <summary>
/// Validation tab: evaluation of the active model on the train, validation and test periods of the cached history.
/// </summary>
public partial class ValidationTabControl : INotifyPropertyChanged
{
    /// <summary>Maximal number of test predictions displayed on the chart.</summary>
    private const int MaxChartPredictions = 500;

    /// <summary>Number of candles in the visible time frame of the chart.</summary>
    private const int VisibleChartCandles = 150;

    private readonly SemaphoreSlim _evaluationGate = new(1, 1);
    private PredictorWorkspace _workspace;
    private bool _isStale = true;
    private int _version;
    private (ActiveModel Model, RangeEvaluation Train, RangeEvaluation Validation, RangeEvaluation Test,
        CorrectedEvaluation Corrected) _last;

    /// <summary>
    /// Constructor.
    /// </summary>
    public ValidationTabControl()
    {
        InitializeComponent();
        EquityPlot.Plot.Axes.DateTimeTicksBottom();
    }

    /// <summary>
    /// Binds the control to the given workspace.
    /// </summary>
    public void Initialize(PredictorWorkspace workspace)
    {
        _workspace = workspace;
        Chart.DarkMode = workspace.Settings.DarkMode;

        workspace.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName != nameof(PredictorWorkspace.ActiveModel) || _last.Model?.Model == workspace.ActiveModel?.Model)
            {
                UpdateModelText();
                return;
            }

            _isStale = true;

            if (IsVisible)
                await EvaluateAsync();
            else
                Clear("");
        };

        Clear("No active model. Train a model on the Training tab or load one on the Models tab.");
    }

    /// <summary>
    /// Applies the given theme.
    /// </summary>
    public void ApplyTheme(bool darkMode)
    {
        Chart.DarkMode = darkMode;
        RedrawPlots();
    }

    #region Bindable state

    private string _modelText;

    /// <summary>Description of the evaluated model.</summary>
    public string ModelText
    {
        get => _modelText;
        private set => SetField(ref _modelText, value);
    }

    private string _statusText;

    /// <summary>Status line (progress, verdict or problems).</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    private bool _isBusy;

    /// <summary>"True" while evaluating.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetField(ref _isBusy, value))
                OnPropertyChanged(nameof(CanEvaluate));
        }
    }

    /// <summary>"True" if the evaluation can be (re)started.</summary>
    public bool CanEvaluate => !IsBusy && _workspace?.ActiveModel != null;

    private IReadOnlyList<MetricRow> _metricRows = [];

    /// <summary>Rows of the metrics table.</summary>
    public IReadOnlyList<MetricRow> MetricRows
    {
        get => _metricRows;
        private set => SetField(ref _metricRows, value);
    }

    private IReadOnlyList<BucketRow> _bucketRows = [];

    /// <summary>Rows of the confidence-bucket table.</summary>
    public IReadOnlyList<BucketRow> BucketRows
    {
        get => _bucketRows;
        private set => SetField(ref _bucketRows, value);
    }

    private string _correctionNote;

    /// <summary>Description of the confidence correction.</summary>
    public string CorrectionNote
    {
        get => _correctionNote;
        private set => SetField(ref _correctionNote, value);
    }

    private string _backtestNote;

    /// <summary>Explanation of the backtest rows.</summary>
    public string BacktestNote
    {
        get => _backtestNote;
        private set => SetField(ref _backtestNote, value);
    }

    private string _chartCaption;

    /// <summary>Caption of the chart.</summary>
    public string ChartCaption
    {
        get => _chartCaption;
        private set => SetField(ref _chartCaption, value);
    }

    #endregion

    #region Evaluation

    /// <summary>
    /// Visibility change handler: evaluates the active model when the tab is shown for the first time after a change.
    /// </summary>
    private async void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && _isStale)
            await EvaluateAsync();
    }

    /// <summary>
    /// Re-evaluate button click handler.
    /// </summary>
    private async void Evaluate_OnClick(object sender, RoutedEventArgs e) => await EvaluateAsync();

    /// <summary>
    /// Updates the description of the model.
    /// </summary>
    private void UpdateModelText()
    {
        var active = _workspace?.ActiveModel;
        var info = active?.Model.Info;

        ModelText = info == null ? "No active model" :
            $"{ReportFormatter.Model(info)} · features {info.FeatureSet} · trained {info.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm}" +
            (active.IsSaved ? "" : " (not saved)");

        OnPropertyChanged(nameof(CanEvaluate));
    }

    /// <summary>
    /// Clears the results and shows the given status.
    /// </summary>
    private void Clear(string status)
    {
        _last = default;
        UpdateModelText();
        StatusText = status;
        MetricRows = [];
        BucketRows = [];
        CorrectionNote = "";
        BacktestNote = "";
        ChartCaption = "";
        Chart.SetAnnotations([]);
        Chart.UpdatePlots(null);
        RedrawPlots();
    }

    /// <summary>
    /// Evaluates the active model on the cached history of its train, validation and test periods.
    /// </summary>
    private async Task EvaluateAsync()
    {
        var version = ++_version;
        _isStale = false;
        var active = _workspace?.ActiveModel;

        if (active == null)
        {
            Clear("No active model. Train a model on the Training tab or load one on the Models tab.");
            return;
        }

        await _evaluationGate.WaitAsync();

        try
        {
            if (version != _version)
                return;

            IsBusy = true;
            Clear("Evaluating the model on the cached history…");
            var model = active.Model;
            var info = model.Info;

            var (train, validation, test, corrected) = await Task.Run(() =>
            {
                var target = PredictionTarget.FromModel(info) ??
                             throw new InvalidOperationException($"Unsupported exchange \"{info.Exchange}\".");

                RangeEvaluation EvaluateSegment(SegmentInfo segment)
                {
                    var span = info.Granularity.Span;
                    var from = segment.Begin - span * (info.RequiredCandles + 1);
                    var (candles, auxiliaryCandles) = _workspace.GetClosedCandles(target, from, segment.End + span, DateTime.UtcNow);
                    return ModelEvaluator.Evaluate(model, candles, segment.Begin, segment.End, auxiliaryCandles);
                }

                var validationResult = EvaluateSegment(info.Validation);
                var testResult = EvaluateSegment(info.Test);
                return (EvaluateSegment(info.Train), validationResult, testResult, CorrectedEvaluation.Create(validationResult, testResult));
            });

            if (version != _version)
                return;

            _last = (active, train, validation, test, corrected);
            Show(info, train, validation, test, corrected);
        }
        catch (Exception exception)
        {
            if (version == _version)
                StatusText = $"Evaluation failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
            _evaluationGate.Release();
        }
    }

    /// <summary>
    /// Displays the given evaluation results.
    /// </summary>
    private void Show(PredictorModelInfo info, RangeEvaluation train, RangeEvaluation validation, RangeEvaluation test,
        CorrectedEvaluation corrected)
    {
        UpdateModelText();

        if (test.Count == 0)
        {
            StatusText = $"The history the model was tested on ({info.Test.Begin:yyyy-MM-dd} – {info.Test.End:yyyy-MM-dd} UTC) " +
                         $"is not in the cache{(info.HasAuxiliary ? $" for {info.Symbol} and {info.AuxiliarySymbol}" : "")}. " +
                         $"Download it on the Data tab (e.g. \"Since\" {info.Train.Begin:yyyy-MM-dd}).";
            return;
        }

        var mismatch = train.Count != info.Train.Count || validation.Count != info.Validation.Count || test.Count != info.Test.Count
            ? " Note: the cached history differs from the data the model was trained on (sample counts differ)."
            : "";

        StatusText = $"Test {info.Test.Begin:yyyy-MM-dd} – {info.Test.End:yyyy-MM-dd} UTC: {ReportFormatter.Verdict(test.Report)}{mismatch}";
        MetricRows = BuildMetricRows(train.Report, validation.Report, test.Report, corrected?.Report);
        BucketRows = test.Report.ConfidenceBuckets.Select(ToBucketRow).ToArray();
        CorrectionNote = DescribeCorrection(info, corrected);
        var backtest = test.Report.Backtest;
        BacktestNote = $"* Informational backtest on closed candles: long when P(up) > {ReportFormatter.Percent(backtest.Threshold, 0)}, " +
                       $"short (long/short only) when P(up) < {ReportFormatter.Percent(1 - backtest.Threshold, 0)}, " +
                       $"{ReportFormatter.Percent(backtest.Fee, 2)} fee per side. Not investment advice.";

        ShowChart(info, test, corrected);
        RedrawPlots();
    }

    private static string DescribeCorrection(PredictorModelInfo info, CorrectedEvaluation corrected)
    {
        if (corrected == null)
            return "Test, corrected: not available, because " + (ConfidenceCorrection.IsAvailable(info.Granularity)
                ? $"the validation and test periods have too few candles (at least {ConfidenceCorrection.MinSampleCount:N0} are needed before the corrected ones)."
                : "a year has too few candles of this length to judge the confidence.");

        var min = corrected.Corrections.Min(x => x.Slope);
        var max = corrected.Corrections.Max(x => x.Slope);
        return "Test, corrected: the confidence is rescaled every month using only the outcomes known by then. " +
               $"Factor {ReportFormatter.Number(min, 2)} – {ReportFormatter.Number(max, 2)} (below 1: the model is too confident).";
    }

    private static MetricRow BuildMetricRow(string name, HelpTopic help, Func<DirectionReport, string> format,
        DirectionReport train, DirectionReport validation, DirectionReport test, DirectionReport corrected) =>
        new(name, help, format(train), format(validation), format(test), corrected == null ? "–" : format(corrected));

    private static IReadOnlyList<MetricRow> BuildMetricRows(DirectionReport train, DirectionReport validation, DirectionReport test,
        DirectionReport corrected)
    {
        static string Return(double logReturn) => ReportFormatter.Percent(Math.Exp(logReturn) - 1, 2);

        return
        [
            BuildMetricRow("Samples (ties)", HelpTopics.SampleCount, r => $"{r.SampleCount:N0} ({r.TieCount:N0})", train, validation, test, corrected),
            BuildMetricRow("Base rate (up)", HelpTopics.BaseRate, r => ReportFormatter.Percent(r.BaseRate), train, validation, test, corrected),
            BuildMetricRow("Accuracy [95 % CI]", HelpTopics.Accuracy, r => ReportFormatter.Interval(r.Accuracy), train, validation, test, corrected),
            BuildMetricRow("Balanced accuracy", HelpTopics.BalancedAccuracy, r => ReportFormatter.Percent(r.BalancedAccuracy), train, validation, test, corrected),
            BuildMetricRow("Majority baseline", HelpTopics.MajorityBaseline, r => ReportFormatter.Percent(r.MajorityAccuracy), train, validation, test, corrected),
            BuildMetricRow("Persistence baseline", HelpTopics.PersistenceBaseline, r => ReportFormatter.Percent(r.PersistenceAccuracy), train, validation, test, corrected),
            BuildMetricRow("p-value vs. best baseline", HelpTopics.PValue, r => ReportFormatter.PValue(r.PValue), train, validation, test, corrected),
            BuildMetricRow("Log-loss", HelpTopics.LogLoss, r => ReportFormatter.Number(r.LogLoss), train, validation, test, corrected),
            BuildMetricRow("Log-loss of base rate", HelpTopics.BaselineLogLoss, r => ReportFormatter.Number(r.BaselineLogLoss), train, validation, test, corrected),
            BuildMetricRow("Log-loss skill", HelpTopics.LogLossSkill, r => ReportFormatter.Percent(r.LogLossSkill, 2), train, validation, test, corrected),
            BuildMetricRow("Brier skill", HelpTopics.BrierSkill, r => ReportFormatter.Percent(r.BrierSkill, 2), train, validation, test, corrected),
            BuildMetricRow("AUC", HelpTopics.Auc, r => ReportFormatter.Number(r.Auc, 3), train, validation, test, corrected),
            BuildMetricRow("Backtest long-only *", HelpTopics.BacktestLongOnly, r => $"{Return(r.Backtest.LongOnlyReturn)} ({r.Backtest.LongOnlyTrades:N0} trades)", train, validation, test, corrected),
            BuildMetricRow("Backtest long/short *", HelpTopics.BacktestLongShort, r => $"{Return(r.Backtest.LongShortReturn)} ({r.Backtest.LongShortTrades:N0} trades)", train, validation, test, corrected),
            BuildMetricRow("Buy and hold", HelpTopics.BuyAndHold, r => Return(r.Backtest.BuyAndHoldReturn), train, validation, test, corrected),
        ];
    }

    private static BucketRow ToBucketRow(ConfidenceBucket bucket)
    {
        static string Move(int count, double meanLogReturn) =>
            count == 0 ? "0" : $"{count:N0} / {ReportFormatter.Percent(Math.Exp(meanLogReturn) - 1, 3)}";

        return new BucketRow(bucket.MinConfidence.ToString("0.00", CultureInfo.InvariantCulture), bucket.Count.ToString("N0"),
            ReportFormatter.Percent(bucket.Coverage), ReportFormatter.Interval(bucket.Accuracy),
            Move(bucket.UpCount, bucket.UpMeanReturn), Move(bucket.DownCount, bucket.DownMeanReturn));
    }

    /// <summary>
    /// Shows the last test predictions on the candle chart.
    /// </summary>
    private void ShowChart(PredictorModelInfo info, RangeEvaluation test, CorrectedEvaluation corrected)
    {
        var first = Math.Max(0, test.Count - MaxChartPredictions);
        var candles = test.Candles;
        var annotations = new List<ChartAnnotation>();

        for (var i = first; i < test.Count; i++)
        {
            var candle = candles[test.TargetIndices[i]];
            var up = DirectionEvaluator.PredictsUp(test.PUp[i]);
            var outcome = DirectionEvaluator.IsTie(test.Labels[i]) ? AnnotationOutcome.Tie
                : up == (test.Labels[i] == 1.0) ? AnnotationOutcome.Hit : AnnotationOutcome.Miss;
            var outcomeText = outcome switch
            {
                AnnotationOutcome.Hit => "correct",
                AnnotationOutcome.Miss => "wrong",
                _ => "flat candle",
            };

            annotations.Add(ChartAnnotation.ForCandle(candle, up, outcome,
                $"Predicted {(up ? "up" : "down")}, P(up) = {ReportFormatter.Percent(test.PUp[i])}" +
                (corrected == null ? "" : $", corrected {ReportFormatter.Percent(corrected.PUp[i])}") + $": {outcomeText}"));
        }

        var shown = candles.Skip(test.TargetIndices[first]).Take(test.TargetIndices[^1] - test.TargetIndices[first] + 1)
            .Where(x => !x.IsInvalid()).ToArray();

        ChartCaption = $"Last {test.Count - first:N0} test predictions: ▲ up / ▼ down; blue = correct, orange = wrong, " +
                       "gray = flat candle. Hover a candle for details; drag to scroll.";
        Chart.SetAnnotations(annotations);
        Chart.UpdatePlots(shown.Length > 0 ? new ChartData(shown, [], [], 0, info.Granularity.Span.TotalDays * VisibleChartCandles)
            { EndsWithNewest = true } : null);
    }

    #endregion

    #region Plots

    /// <summary>
    /// Redraws the equity, calibration and ROC plots of the last evaluation.
    /// </summary>
    private void RedrawPlots()
    {
        var test = _last.Test is { Count: > 0 } ? _last.Test : null;
        DrawEquity(test);
        DrawCalibration(test, test == null ? null : _last.Corrected);
        DrawRoc(test);
    }

    private void DrawEquity(RangeEvaluation test)
    {
        var plot = PlotUtils.Prepare(EquityPlot, "Informational backtest on the test period (not investment advice)", "", "Return, %");

        if (test != null)
        {
            var span = test.Candles[test.TargetIndices[0]].CloseTime - test.Candles[test.TargetIndices[0]].OpenTime;
            var times = test.TargetIndices.Select(i => (test.Candles[i].OpenTime + span / 2).ToLocalTime().ToOADate()).ToArray();
            var backtest = test.Report.Backtest;

            void AddCurve(double[] curve, Color color, string label)
            {
                var line = plot.Add.ScatterLine(times, curve.Select(x => 100 * (Math.Exp(x) - 1)).ToArray(), color);
                line.LegendText = label;
            }

            AddCurve(backtest.BuyAndHoldCurve, ScottPlotPalette.ForegroundColor, "Buy and hold");
            AddCurve(backtest.LongOnlyCurve, Colors.DodgerBlue, "Long-only");
            AddCurve(backtest.LongShortCurve, Colors.LimeGreen, "Long/short");
            plot.ShowLegend(Alignment.UpperLeft);
            plot.Axes.AutoScale();
        }

        EquityPlot.Refresh();
    }

    private void DrawCalibration(RangeEvaluation test, CorrectedEvaluation corrected)
    {
        var plot = PlotUtils.Prepare(CalibrationPlot, "Reliability: observed frequency of \"up\" vs. predicted P(up)",
            "Predicted P(up)", "Observed frequency of up");

        if (test != null)
        {
            var bins = test.Report.Calibration.Where(x => x.Count > 0).ToArray();
            var correctedBins = corrected?.Report.Calibration.Where(x => x.Count > 0).ToArray() ?? [];
            var values = bins.Concat(correctedBins).SelectMany(x => new[] { x.MeanPredicted, x.Observed }).ToArray();
            var (min, max) = (values.Min(), values.Max());
            var diagonal = plot.Add.Line(min, min, max, max);
            diagonal.Color = ScottPlotPalette.ForegroundColor.WithAlpha(0.6);
            diagonal.LinePattern = LinePattern.Dashed;
            diagonal.LegendText = "Perfect calibration";

            void AddPoints(CalibrationBin[] shownBins, Color color, MarkerShape shape, string name)
            {
                var points = plot.Add.Scatter(shownBins.Select(x => x.MeanPredicted).ToArray(), shownBins.Select(x => x.Observed).ToArray(), color);
                points.MarkerSize = 8;
                points.MarkerShape = shape;
                points.LineWidth = 0;
                points.LegendText = $"{name}, bins of width 0.1 ({string.Join(", ", shownBins.Select(x => x.Count.ToString("N0")))} samples)";
            }

            AddPoints(bins, Colors.DodgerBlue, MarkerShape.FilledCircle, "Raw");

            if (correctedBins.Length > 0)
                AddPoints(correctedBins, Colors.Orange, MarkerShape.FilledDiamond, "Corrected");

            plot.ShowLegend(Alignment.UpperLeft);
            plot.Axes.AutoScale();
        }

        CalibrationPlot.Refresh();
    }

    private void DrawRoc(RangeEvaluation test)
    {
        var plot = PlotUtils.Prepare(RocPlot, "ROC curve (non-tie samples)", "False positive rate", "True positive rate");

        if (test != null)
        {
            var ids = Enumerable.Range(0, test.Count).Where(i => !DirectionEvaluator.IsTie(test.Labels[i])).ToArray();
            var (fpr, tpr) = DirectionEvaluator.RocCurve(ids.Select(i => test.PUp[i]).ToArray(),
                ids.Select(i => test.Labels[i] == 1.0).ToArray());

            var diagonal = plot.Add.Line(0, 0, 1, 1);
            diagonal.Color = ScottPlotPalette.ForegroundColor.WithAlpha(0.6);
            diagonal.LinePattern = LinePattern.Dashed;
            diagonal.LegendText = "Random guess";

            if (fpr.Length > 0)
            {
                var curve = plot.Add.ScatterLine(fpr, tpr, Colors.DodgerBlue);
                curve.LegendText = $"Model, AUC = {ReportFormatter.Number(test.Report.Auc, 3)}";
            }

            plot.ShowLegend(Alignment.LowerRight);
            plot.Axes.SetLimits(0, 1, 0, 1);
        }

        RocPlot.Refresh();
    }

    #endregion

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Raises <see cref="PropertyChanged"/>.
    /// </summary>
    private void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    /// <summary>
    /// Assigns the given value to the given field and raises <see cref="PropertyChanged"/> if the value has changed.
    /// </summary>
    private bool SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}
