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
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using BAnalyzer.Utils;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.Prediction.Search;
using RnnPredictor.Controllers;
using RnnPredictor.DataStructures;
using RnnPredictor.Utils;
using ScottPlot;
using ScottPlot.WPF;

namespace RnnPredictor.Controls;

/// <summary>
/// Training tab: hyper-parameters, training progress and the result of training.
/// </summary>
public partial class TrainingTabControl : INotifyPropertyChanged
{
    /// <summary>Maximal depth.</summary>
    public const int MaxDepth = 10_000;

    /// <summary>Maximal size of a hidden layer.</summary>
    public const int MaxLayerSize = 4096;

    /// <summary>Maximal batch size, number of epochs and early-stop patience.</summary>
    public const int MaxCount = 100_000;

    /// <summary>Maximal learning rate and L2 regularization factor.</summary>
    public const int MaxRate = 100;

    private readonly List<EpochReport> _epochs = [];
    private PredictorWorkspace _workspace;
    private CancellationTokenSource _cancellation;
    private Stopwatch _stopwatch;
    private int _maxEpochs;
    private double _baselineLoss = double.NaN;
    private double _majorityAccuracy = double.NaN;
    private PredictorModel _model;
    private bool _isModelSaved;

    /// <summary>
    /// Constructor.
    /// </summary>
    public TrainingTabControl()
    {
        InitializeComponent();
        InitializePlot(LossPlot);
        InitializePlot(AccuracyPlot);
    }

    /// <summary>
    /// Binds the control to the given workspace.
    /// </summary>
    public void Initialize(PredictorWorkspace workspace)
    {
        _workspace = workspace;
        var s = workspace.Settings;
        var t = s.Training;
        _depthText = Format(s.Depth);
        _hiddenLayersText = string.Join(",", t.HiddenLayers);
        _learningRateText = Format(t.LearningRate);
        _batchSizeText = Format(t.BatchSize);
        _maxEpochsText = Format(t.MaxEpochs);
        _earlyStopText = Format(t.EarlyStopPatience);
        _l2Text = Format(t.L2);
        _tieThresholdText = Format(s.TieThreshold);
        _trainFractionText = Format(s.TrainFraction);
        _validationFractionText = Format(s.ValidationFraction);
        _seedText = Format(t.Seed);

        workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PredictorWorkspace.Target))
            {
                OnPropertyChanged(nameof(IsTakerImbalanceEnabled));
                OnPropertyChanged(nameof(IsCalendarEnabled));
                OnPropertyChanged(nameof(CanTrain));
            }
            else if (e.PropertyName is nameof(PredictorWorkspace.IsComputing))
                OnPropertyChanged(nameof(CanTrain));
        };

        StatusText = "Download the history on the Data tab, adjust the hyper-parameters and press \"Train\".";
        OnPropertyChanged(string.Empty);
        RedrawPlots();
    }

    private static string Format(double value) => value.ToString(CultureInfo.InvariantCulture);

    #region Inputs

    private string _depthText;

    /// <summary>Depth as typed by the user.</summary>
    public string DepthText { get => _depthText; set => SetInput(ref _depthText, value); }

    private string _hiddenLayersText;

    /// <summary>Hidden layer sizes as typed by the user.</summary>
    public string HiddenLayersText { get => _hiddenLayersText; set => SetInput(ref _hiddenLayersText, value); }

    private string _learningRateText;

    /// <summary>Learning rate as typed by the user.</summary>
    public string LearningRateText { get => _learningRateText; set => SetInput(ref _learningRateText, value); }

    private string _batchSizeText;

    /// <summary>Batch size as typed by the user.</summary>
    public string BatchSizeText { get => _batchSizeText; set => SetInput(ref _batchSizeText, value); }

    private string _maxEpochsText;

    /// <summary>Maximal number of epochs as typed by the user.</summary>
    public string MaxEpochsText { get => _maxEpochsText; set => SetInput(ref _maxEpochsText, value); }

    private string _earlyStopText;

    /// <summary>Early-stop patience as typed by the user.</summary>
    public string EarlyStopText { get => _earlyStopText; set => SetInput(ref _earlyStopText, value); }

    private string _l2Text;

    /// <summary>L2 regularization factor as typed by the user.</summary>
    public string L2Text { get => _l2Text; set => SetInput(ref _l2Text, value); }

    private string _tieThresholdText;

    /// <summary>Tie threshold as typed by the user.</summary>
    public string TieThresholdText { get => _tieThresholdText; set => SetInput(ref _tieThresholdText, value); }

    private string _trainFractionText;

    /// <summary>Train fraction as typed by the user.</summary>
    public string TrainFractionText { get => _trainFractionText; set => SetInput(ref _trainFractionText, value); }

    private string _validationFractionText;

    /// <summary>Validation fraction as typed by the user.</summary>
    public string ValidationFractionText { get => _validationFractionText; set => SetInput(ref _validationFractionText, value); }

    private string _seedText;

    /// <summary>Seed as typed by the user.</summary>
    public string SeedText { get => _seedText; set => SetInput(ref _seedText, value); }

    /// <summary>"True" if the taker-imbalance feature is requested.</summary>
    public bool UseTakerImbalance
    {
        get => _workspace != null && _workspace.Settings.FeatureSet.HasFlag(FeatureSet.TakerImbalance);
        set => SetFeature(FeatureSet.TakerImbalance, value);
    }

    /// <summary>"True" if the calendar features are requested.</summary>
    public bool UseCalendar
    {
        get => _workspace != null && _workspace.Settings.FeatureSet.HasFlag(FeatureSet.Calendar);
        set => SetFeature(FeatureSet.Calendar, value);
    }

    /// <summary>"True" if the taker-imbalance feature can be chosen for the selected target.</summary>
    public bool IsTakerImbalanceEnabled => _workspace != null && !IsTraining &&
                                           PredictorWorkspace.IsTakerImbalanceAvailable(_workspace.Target);

    /// <summary>"True" if the calendar features can be chosen for the selected target.</summary>
    public bool IsCalendarEnabled => _workspace != null && !IsTraining &&
                                     PredictorWorkspace.IsCalendarAvailable(_workspace.Target);

    private void SetFeature(FeatureSet feature, bool value)
    {
        if (_workspace == null)
            return;

        var settings = _workspace.Settings;
        settings.FeatureSet = value ? settings.FeatureSet | feature : settings.FeatureSet & ~feature;
        OnPropertyChanged(feature == FeatureSet.Calendar ? nameof(UseCalendar) : nameof(UseTakerImbalance));
        _workspace.NotifyDatasetSettingsChanged();
    }

    /// <summary>
    /// Fills in the given hyper-parameters.
    /// </summary>
    public void Apply(Candidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        DepthText = Format(candidate.Depth);
        HiddenLayersText = string.Join(",", candidate.Training.HiddenLayers);
        LearningRateText = Format(candidate.Training.LearningRate);
        BatchSizeText = Format(candidate.Training.BatchSize);
        L2Text = Format(candidate.Training.L2);
        UseTakerImbalance = candidate.Features.HasFlag(FeatureSet.TakerImbalance);
        UseCalendar = candidate.Features.HasFlag(FeatureSet.Calendar);
    }

    private string _inputError;

    /// <summary>Description of an invalid input or "null".</summary>
    public string InputError
    {
        get => _inputError;
        private set
        {
            if (SetField(ref _inputError, value))
                OnPropertyChanged(nameof(CanTrain));
        }
    }

    /// <summary>
    /// Assigns an input field, validates all the inputs and stores them in the settings if they are valid.
    /// </summary>
    private void SetInput(ref string field, string value, [CallerMemberName] string propertyName = null)
    {
        if (!SetField(ref field, value, propertyName) || _workspace == null)
            return;

        if (TryReadInputs(out var datasetOptions, out var trainingOptions, out var error))
        {
            var settings = _workspace.Settings;
            settings.Depth = datasetOptions.Depth;
            settings.TieThreshold = datasetOptions.TieThreshold;
            settings.TrainFraction = datasetOptions.TrainFraction;
            settings.ValidationFraction = datasetOptions.ValidationFraction;
            settings.Training = trainingOptions;
            _workspace.NotifyDatasetSettingsChanged();
        }

        InputError = error;
    }

    /// <summary>
    /// Parses and validates the inputs.
    /// </summary>
    private bool TryReadInputs(out DatasetOptions datasetOptions, out TrainingOptions trainingOptions, out string error)
    {
        datasetOptions = null;
        trainingOptions = null;

        try
        {
            datasetOptions = new DatasetOptions(
                ParseInt(DepthText, "Depth", 1, MaxDepth),
                ParseDouble(TieThresholdText, "Tie threshold", 0, 1),
                ParseDouble(TrainFractionText, "Train fraction", 0, 1),
                ParseDouble(ValidationFractionText, "Validation fraction", 0, 1));
            datasetOptions.Validate();

            trainingOptions = _workspace.Settings.Training with
            {
                HiddenLayers = ParseLayers(HiddenLayersText),
                LearningRate = ParseDouble(LearningRateText, "Learning rate", 0, MaxRate),
                BatchSize = ParseInt(BatchSizeText, "Batch size", 1, MaxCount),
                MaxEpochs = ParseInt(MaxEpochsText, "Max epochs", 1, MaxCount),
                EarlyStopPatience = ParseInt(EarlyStopText, "Early-stop patience", 1, MaxCount),
                L2 = ParseDouble(L2Text, "L2 regularization", 0, MaxRate),
                Seed = ParseInt(SeedText, "Seed", int.MinValue, int.MaxValue),
            };
            trainingOptions.Validate();

            error = null;
            return true;
        }
        catch (ArgumentException e)
        {
            error = e is ArgumentOutOfRangeException { ParamName: nameof(DatasetOptions.TrainFraction) }
                ? "Train and validation fractions must be positive and sum up to less than 1."
                : e.Message;
            return false;
        }
    }

    internal static int ParseInt(string text, string name, int min, int max)
    {
        if (!int.TryParse(text?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ||
            value < min || value > max)
            throw new ArgumentException($"{name}: enter an integer between {min} and {max}.");

        return value;
    }

    internal static double ParseDouble(string text, string name, double min, double max)
    {
        if (!double.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !(value >= min && value <= max))
            throw new ArgumentException($"{name}: enter a number between {min} and {max}.");

        return value;
    }

    private static int[] ParseLayers(string text)
    {
        var parts = (text ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries);
        var result = parts.Select(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : -1).ToArray();

        if (result.Length == 0 || result.Any(x => x < 1 || x > MaxLayerSize))
            throw new ArgumentException($"Hidden layers: enter one or more sizes (1-{MaxLayerSize}) separated by commas, e.g. \"32\" or \"32,16\".");

        return result;
    }

    #endregion

    #region Training

    private bool _isTraining;

    /// <summary>"True" while training.</summary>
    public bool IsTraining
    {
        get => _isTraining;
        private set
        {
            if (!SetField(ref _isTraining, value))
                return;

            _workspace.IsComputing = value;
            OnPropertyChanged(nameof(CanTrain));
            OnPropertyChanged(nameof(CanSave));
            OnPropertyChanged(nameof(IsTakerImbalanceEnabled));
            OnPropertyChanged(nameof(IsCalendarEnabled));
        }
    }

    /// <summary>"True" if training can be started.</summary>
    public bool CanTrain => _workspace is { Target.IsValid: true, IsComputing: false } && !IsTraining && InputError == null;

    private string _statusText;

    /// <summary>Status of training.</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    private double _progressValue;

    /// <summary>Progress of training in [0, 1].</summary>
    public double ProgressValue
    {
        get => _progressValue;
        private set => SetField(ref _progressValue, value);
    }

    private string _resultText;

    /// <summary>Description of the result of training.</summary>
    public string ResultText
    {
        get => _resultText;
        private set => SetField(ref _resultText, value);
    }

    /// <summary>
    /// Stops training (the best net found so far is kept).
    /// </summary>
    public void Stop() => _cancellation?.Cancel();

    /// <summary>
    /// Stop button click handler.
    /// </summary>
    private void Stop_OnClick(object sender, RoutedEventArgs e)
    {
        Stop();
        StatusText = "Stopping after the current batch…";
    }

    /// <summary>
    /// Train button click handler.
    /// </summary>
    private async void Train_OnClick(object sender, RoutedEventArgs e)
    {
        if (!CanTrain || !TryReadInputs(out var datasetOptions, out var trainingOptions, out _))
            return;

        var target = _workspace.Target;
        var extractor = _workspace.CreateExtractor(target);
        var from = _workspace.GetHistoryStart(target.Granularity, DateTime.UtcNow);

        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        IsTraining = true;
        ResetResults();
        _maxEpochs = trainingOptions.MaxEpochs;

        try
        {
            StatusText = $"{target}: reading the cached history…";
            var now = DateTime.UtcNow;
            var (candles, auxiliaryCandles) = await Task.Run(() => _workspace.GetClosedCandles(target, from, DateTime.MaxValue, now));

            if (candles.Count == 0)
                throw new InvalidOperationException("Nothing is cached; download the history on the Data tab first.");

            if (auxiliaryCandles is { Count: 0 })
                throw new InvalidOperationException($"Nothing is cached for the auxiliary coin {target.AuxiliarySymbol}; " +
                                                    "download the history on the Data tab first.");

            StatusText = $"{target}: building the dataset from {candles.Count:N0} candles…";
            var data = await Task.Run(() => DatasetBuilder.Build(candles, extractor, datasetOptions, auxiliaryCandles));
            cancellation.Token.ThrowIfCancellationRequested();
            ComputeReferences(data);

            StatusText = $"{target}: training on {data.Train.Count:N0} samples " +
                         $"(validation {data.Validation.Count:N0}, test {data.Test.Count:N0})…";
            _stopwatch = Stopwatch.StartNew();
            var result = await RnnTrainer.TrainAsync(data, trainingOptions,
                new Progress<TrainingProgress>(x => OnProgress(target, x)), cancellation.Token);

            _epochs.Clear();
            _epochs.AddRange(result.Epochs);
            RedrawPlots();
            ProgressValue = 1;

            if (!result.HasNet)
            {
                StatusText = $"{target}: training stopped before the first epoch was completed; no model.";
                return;
            }

            _model = PredictorModel.Create(result, data, extractor, trainingOptions, target.ExchangeName,
                target.Symbol, target.Granularity, DateTime.UtcNow, target.AuxiliarySymbol);
            _isModelSaved = false;
            _workspace.ActiveModel = new ActiveModel(_model, result, data);
            ResultText = DescribeResult(target, result);
            StatusText = $"{target}: {ReportFormatter.StopReason(result.StopReason)} after {result.Epochs.Count} epochs " +
                         $"({ReportFormatter.Duration(result.Elapsed)}); the model is active. Save it to keep it.";
        }
        catch (OperationCanceledException)
        {
            StatusText = $"{target}: training cancelled.";
        }
        catch (Exception exception)
        {
            StatusText = $"{target}: training failed: {exception.Message}";
        }
        finally
        {
            _cancellation = null;
            IsTraining = false;
            OnPropertyChanged(nameof(CanSave));
        }
    }

    /// <summary>
    /// Clears the results of the previous training.
    /// </summary>
    private void ResetResults()
    {
        _epochs.Clear();
        _model = null;
        _isModelSaved = false;
        _baselineLoss = double.NaN;
        _majorityAccuracy = double.NaN;
        ProgressValue = 0;
        ResultText = "";
        NoteText = "";
        RedrawPlots();
    }

    /// <summary>
    /// Computes the reference (naive) levels of the validation loss and accuracy.
    /// </summary>
    private void ComputeReferences(PredictionDataset data)
    {
        var labels = data.Validation.GetLabels();
        var up = labels.Count(x => x == 1.0);
        var down = labels.Count(x => x == 0.0);

        if (up + down == 0)
            return;

        var baseRate = (double)up / (up + down);
        _baselineLoss = DirectionEvaluator.LossAndAccuracy(Enumerable.Repeat(baseRate, labels.Length).ToArray(), labels).LogLoss;
        _majorityAccuracy = (double)Math.Max(up, down) / (up + down);
    }

    /// <summary>
    /// Handles progress reports of the trainer.
    /// </summary>
    private void OnProgress(PredictionTarget target, TrainingProgress progress)
    {
        if (!IsTraining || _cancellation is { IsCancellationRequested: true })
            return;

        if (progress.EpochReport != null)
        {
            _epochs.Add(progress.EpochReport);
            RedrawPlots();
        }

        var done = Math.Clamp((progress.Epoch - 1 + (double)progress.Batch / Math.Max(1, progress.BatchCount)) / _maxEpochs, 0, 1);
        ProgressValue = done;
        var elapsed = _stopwatch.Elapsed;
        var remaining = done > 0 ? TimeSpan.FromTicks((long)(elapsed.Ticks * (1 - done) / done)) : TimeSpan.Zero;
        var best = _epochs.LastOrDefault(x => x.IsBest);

        StatusText = $"{target}: epoch {progress.Epoch}/{_maxEpochs}, batch {progress.Batch:N0}/{progress.BatchCount:N0}; " +
                     $"elapsed {ReportFormatter.Duration(elapsed)}, at most {ReportFormatter.Duration(remaining)} left" +
                     (best != null ? $"; best validation log-loss {ReportFormatter.Number(best.ValidationLoss)} " +
                                     $"(accuracy {ReportFormatter.Percent(best.ValidationAccuracy)}) at epoch {best.Epoch}" : "") + ".";
    }

    /// <summary>
    /// Describes the result of training.
    /// </summary>
    private static string DescribeResult(PredictionTarget target, TrainingResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{target}: {ReportFormatter.StopReason(result.StopReason)}; {result.Epochs.Count} epochs, " +
                      $"best epoch {result.BestEpoch}, {ReportFormatter.Duration(result.Elapsed)}. Metrics of the best net:");
        sb.AppendLine(ReportFormatter.Summary("Train", result.TrainReport));
        sb.AppendLine(ReportFormatter.Summary("Validation", result.ValidationReport));
        sb.Append(ReportFormatter.Summary("Test", result.TestReport));
        return sb.ToString();
    }

    #endregion

    #region Saving

    /// <summary>"True" if there is an unsaved trained model.</summary>
    public bool CanSave => _model != null && !_isModelSaved && !IsTraining;

    private string _noteText;

    /// <summary>Note to save with the model.</summary>
    public string NoteText
    {
        get => _noteText;
        set => SetField(ref _noteText, value);
    }

    /// <summary>
    /// Save button click handler.
    /// </summary>
    private async void Save_OnClick(object sender, RoutedEventArgs e)
    {
        var model = _model;

        if (!CanSave)
            return;

        model.SetNote(string.IsNullOrWhiteSpace(NoteText) ? null : NoteText.Trim());

        try
        {
            var path = await Task.Run(() => _workspace.Models.Save(model));
            _isModelSaved = true;
            OnPropertyChanged(nameof(CanSave));

            if (_workspace.ActiveModel?.Model == model)
                _workspace.ActiveModel = _workspace.ActiveModel with { FilePath = path };

            _workspace.NotifyModelsChanged();
            StatusText = $"The model is saved to {path}.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusText = $"Failed to save the model: {exception.Message}";
        }
    }

    #endregion

    #region Plots

    /// <summary>
    /// Re-applies the color palette (after a theme change).
    /// </summary>
    public void ApplyTheme() => RedrawPlots();

    private static void InitializePlot(WpfPlot plot) =>
        plot.Plot.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericAutomatic { IntegerTicksOnly = true };

    /// <summary>
    /// Redraws the learning curves.
    /// </summary>
    private void RedrawPlots()
    {
        DrawCurves(LossPlot, "Log-loss (last step)", x => x.TrainLoss, x => x.ValidationLoss, _baselineLoss, "Base rate (validation)");
        DrawCurves(AccuracyPlot, "Accuracy (last step)", x => x.TrainAccuracy, x => x.ValidationAccuracy, _majorityAccuracy, "Majority (validation)");
    }

    private void DrawCurves(WpfPlot control, string title, Func<EpochReport, double> train,
        Func<EpochReport, double> validation, double reference, string referenceLabel)
    {
        var plot = PlotUtils.Prepare(control, title, "Epoch", "");
        var foreground = ScottPlotPalette.ForegroundColor;

        if (_epochs.Count > 0)
        {
            var epochs = _epochs.Select(x => (double)x.Epoch).ToArray();
            var trainCurve = plot.Add.Scatter(epochs, _epochs.Select(train).ToArray(), Colors.DodgerBlue);
            trainCurve.LegendText = "Train";
            var validationCurve = plot.Add.Scatter(epochs, _epochs.Select(validation).ToArray(), Colors.Orange);
            validationCurve.LegendText = "Validation";

            var best = _epochs.LastOrDefault(x => x.IsBest);

            if (best != null)
            {
                var line = plot.Add.VerticalLine(best.Epoch, 1, foreground, LinePattern.Dotted);
                line.LegendText = "Best epoch";
            }
        }

        if (double.IsFinite(reference))
        {
            var line = plot.Add.HorizontalLine(reference, 1, foreground.WithAlpha(0.7), LinePattern.Dashed);
            line.LegendText = referenceLabel;
        }

        plot.ShowLegend(Alignment.UpperRight);

        if (_epochs.Count > 0)
            plot.Axes.AutoScale();
        else
            plot.Axes.SetLimits(0, 10, 0, 1);

        control.Refresh();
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
