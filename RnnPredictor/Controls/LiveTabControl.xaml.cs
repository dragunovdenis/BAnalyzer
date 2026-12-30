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
using System.IO;
using System.Windows;
using System.Windows.Threading;
using BAnalyzer.DataStructures;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;
using RnnPredictor.Controllers;
using RnnPredictor.DataStructures;
using RnnPredictor.Utils;

namespace RnnPredictor.Controls;

/// <summary>
/// A row of the journal table.
/// </summary>
public sealed record JournalRow(string Candle, string Made, string PUp, string Corrected, string Side, string PreviousClose, string Actual, string Outcome);

/// <summary>
/// Live tab: predictions of the active model on the latest candles and their scoring.
/// </summary>
public partial class LiveTabControl
{
    /// <summary>Number of recent candles displayed on the chart.</summary>
    private const int ChartCandles = 200;

    /// <summary>Number of candles in the visible time frame of the chart.</summary>
    private const int VisibleChartCandles = 100;

    /// <summary>Time to wait before a journal that could not be accessed is tried again.</summary>
    private static readonly TimeSpan JournalRetryDelay = TimeSpan.FromSeconds(2);

    private readonly DispatcherTimer _clock;
    private PredictorWorkspace _workspace;
    private ActiveModel _active;
    private PredictionJournal _journal;
    private LivePredictor _predictor;
    private LivePrediction _current;
    private IReadOnlyList<KLine> _candles = [];
    private int _modelVersion;

    /// <summary>
    /// Constructor.
    /// </summary>
    public LiveTabControl()
    {
        InitializeComponent();
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => UpdateCountdown();
        _clock.Start();
    }

    /// <summary>
    /// Binds the control to the given workspace.
    /// </summary>
    public void Initialize(PredictorWorkspace workspace)
    {
        _workspace = workspace;

        workspace.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName == nameof(PredictorWorkspace.ActiveModel))
                await OnActiveModelChangedAsync();
            else if (e.PropertyName == nameof(PredictorWorkspace.IsConnected))
                RefreshButtons();
        };

        ShowNoModel();
    }

    /// <summary>
    /// "True" if a live predictor exists, is still being released (it has to be shut down before exiting) or could not
    /// be released without an error that the user has not seen yet.
    /// </summary>
    public bool HasPredictor => _predictor != null || !_releases.IsCompletedSuccessfully;

    /// <summary>Releases of the predictors detached since the last time the result was shown.</summary>
    private Task _releases = Task.CompletedTask;

    /// <summary>
    /// Detaches the current predictor (if any) and starts releasing it; the returned task completes
    /// when all the predictors detached so far are released.
    /// </summary>
    private Task ReleasePredictor()
    {
        var predictor = _predictor;

        if (predictor != null)
        {
            _predictor = null;
            predictor.Updated -= Predictor_OnUpdated;
            predictor.Failed -= Predictor_OnFailed;
            _releases = ReleaseAsync(_releases, predictor);
        }

        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(LiveButtonText));
        OnPropertyChanged(nameof(CanToggleLive));
        return _releases;
    }

    private static async Task ReleaseAsync(Task previous, LivePredictor predictor)
    {
        try
        {
            await previous;
        }
        finally
        {
            await predictor.DisposeAsync();
        }
    }

    /// <summary>
    /// Stops the live loop and releases the predictor (waits for the running update to finish).
    /// </summary>
    public async Task ShutdownAsync()
    {
        try
        {
            await ReleasePredictor();
        }
        finally
        {
            // An error is shown by the caller, once.
            _releases = Task.CompletedTask;
        }
    }

    #region Bindable state

    private string _modelText;

    /// <summary>Description of the active model.</summary>
    public string ModelText { get => _modelText; private set => SetField(ref _modelText, value); }

    private string _statusText;

    /// <summary>Status line.</summary>
    public string StatusText { get => _statusText; private set => SetField(ref _statusText, value); }

    private bool _isBusy;

    /// <summary>"True" while a one-shot prediction is running.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetField(ref _isBusy, value))
                RefreshButtons();
        }
    }

    /// <summary>"True" if the live loop is running.</summary>
    public bool IsLive => _predictor is { IsRunning: true };

    /// <summary>"True" if a one-shot prediction can be made.</summary>
    public bool CanPredict => _active != null && _journal != null && _workspace is { IsConnected: true } && !IsBusy;

    /// <summary>"True" if the live loop can be started or stopped.</summary>
    public bool CanToggleLive => IsLive || CanPredict;

    /// <summary>
    /// Refreshes the state of the buttons.
    /// </summary>
    private void RefreshButtons()
    {
        OnPropertyChanged(nameof(CanPredict));
        OnPropertyChanged(nameof(CanToggleLive));
    }

    /// <summary>Text of the live button.</summary>
    public string LiveButtonText => IsLive ? "Stop live" : "Start live";

    private string _targetText;

    /// <summary>The predicted candle.</summary>
    public string TargetText { get => _targetText; private set => SetField(ref _targetText, value); }

    private string _countdownText;

    /// <summary>Time left until the predicted candle closes.</summary>
    public string CountdownText { get => _countdownText; private set => SetField(ref _countdownText, value); }

    private string _directionText;

    /// <summary>Predicted direction.</summary>
    public string DirectionText { get => _directionText; private set => SetField(ref _directionText, value); }

    private string _probabilityText;

    /// <summary>Predicted probability of "up".</summary>
    public string ProbabilityText { get => _probabilityText; private set => SetField(ref _probabilityText, value); }

    private string _correctedText;

    /// <summary>Probability of "up" with the corrected confidence.</summary>
    public string CorrectedText { get => _correctedText; private set => SetField(ref _correctedText, value); }

    private double _pUpValue = 0.5;

    /// <summary>Predicted probability of "up" (for the gauge).</summary>
    public double PUpValue { get => _pUpValue; private set => SetField(ref _pUpValue, value); }

    private string _impliedText;

    /// <summary>Empirical move implied by the prediction.</summary>
    public string ImpliedText { get => _impliedText; private set => SetField(ref _impliedText, value); }

    private string _contextText;

    /// <summary>Quality of the model on the test segment.</summary>
    public string ContextText { get => _contextText; private set => SetField(ref _contextText, value); }

    private string _liveMetricsText;

    /// <summary>Metrics of the resolved live predictions.</summary>
    public string LiveMetricsText { get => _liveMetricsText; private set => SetField(ref _liveMetricsText, value); }

    private string _driftText;

    /// <summary>Drift warning.</summary>
    public string DriftText { get => _driftText; private set => SetField(ref _driftText, value); }

    private IReadOnlyList<JournalRow> _journalRows = [];

    /// <summary>Rows of the journal table (newest first).</summary>
    public IReadOnlyList<JournalRow> JournalRows { get => _journalRows; private set => SetField(ref _journalRows, value); }

    #endregion

    #region Model and journal

    /// <summary>
    /// Shows that there is no active model.
    /// </summary>
    private void ShowNoModel()
    {
        ModelText = "No active model";
        StatusText = "Train a model on the Training tab or load one on the Models tab.";
        ShowPrediction(null);
        LiveMetricsText = "";
        DriftText = "";
        JournalRows = [];
        _candles = [];
        RefreshChart();
        RefreshButtons();
    }

    /// <summary>
    /// What can be done with the active model.
    /// </summary>
    private string ReadyText => "Press \"Predict now\" or \"Start live\"." + (_active is { IsSaved: true } ? ""
        : " The model is not saved: without its file, its journal can't be found again later.");

    /// <summary>
    /// Switches to the new active model: stops the live loop of the previous one and loads the journal of the new one.
    /// </summary>
    private async Task OnActiveModelChangedAsync()
    {
        var active = _workspace.ActiveModel;

        if (active?.Model == _active?.Model)
        {
            // The model has been saved or its file has been deleted.
            var readyText = ReadyText;
            _active = active;
            UpdateModelText();

            // A problem with the previous model may precede the text.
            if (StatusText.EndsWith(readyText, StringComparison.Ordinal))
                StatusText = StatusText[..^readyText.Length] + ReadyText;

            return;
        }

        var version = ++_modelVersion;

        // The new model takes over before waiting for the previous predictor to be released.
        var release = ReleasePredictor();
        _active = active;
        _journal = null;
        _current = null;
        _candles = [];
        RefreshButtons();

        if (active == null)
            ShowNoModel();
        else
        {
            UpdateModelText();
            ShowPrediction(null);
            StatusText = "Loading the journal…";
        }

        var releaseProblem = "";

        try
        {
            await release;
        }
        catch (Exception exception)
        {
            releaseProblem = $"Problem with the previous model: {exception.Message} ";
        }

        // If another model has been chosen meanwhile, its handler shows the problem.
        if (version != _modelVersion)
            return;

        if (release == _releases)
            _releases = Task.CompletedTask;

        if (active == null)
        {
            StatusText = releaseProblem + StatusText;
            return;
        }

        var info = active.Model.Info;
        var path = PredictionJournal.GetFilePath(_workspace.JournalsFolder, info.Id);

        while (_journal == null)
        {
            try
            {
                (_journal, var message) = PredictionJournal.LoadOrStartNew(path, info.Id);
                StatusText = releaseProblem + (message ?? ReadyText);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Another program may hold the file. No new journal is started, it would replace this one.
                StatusText = $"{releaseProblem}The journal can't be loaded, trying again: {exception.Message}";
                await Task.Delay(JournalRetryDelay);

                if (version != _modelVersion)
                    return;
            }
        }

        var now = DateTime.UtcNow;
        _current = _journal.Pending.LastOrDefault(x => x.ForCandleOpenUtc + info.Granularity.Span > now);
        ShowPrediction(_current);

        IReadOnlyList<KLine> cached;

        try
        {
            var span = info.Granularity.Span;
            cached = await Task.Run(() => _workspace.History.GetClosedKLines(info.Exchange, info.Symbol, info.Granularity,
                now - span * ChartCandles, DateTime.MaxValue, now));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            cached = [];
        }

        if (version != _modelVersion)
            return;

        // A prediction made meanwhile has brought more recent candles.
        if (_candles.Count == 0)
            _candles = cached;

        RefreshJournal();
        RefreshButtons();
    }

    private void UpdateModelText()
    {
        var info = _active?.Model.Info;

        ModelText = info == null ? "No active model" :
            $"{ReportFormatter.Model(info)} · trained {info.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm}" +
            (_active.IsSaved ? "" : " (not saved)");
    }

    /// <summary>
    /// Creates the live predictor of the active model (if not created yet).
    /// </summary>
    private LivePredictor EnsurePredictor()
    {
        if (_predictor != null)
            return _predictor;

        if (_active == null || _journal == null)
            return null;

        var info = _active.Model.Info;

        if (PredictionTarget.FromModel(info) is not { } target || _workspace.GetClient(target.Exchange) is not { } client)
        {
            StatusText = $"Not connected to {info.Exchange}.";
            return null;
        }

        var source = new HistoryCandleSource(_workspace.History, client, info.Exchange, info.Symbol, info.Granularity);
        var auxiliarySource = info.HasAuxiliary
            ? new HistoryCandleSource(_workspace.History, client, info.Exchange, info.AuxiliarySymbol, info.Granularity)
            : null;
        _predictor = new LivePredictor(_active.Model, source, _journal, TimeProvider.System, ChartCandles, auxiliarySource);
        _predictor.Updated += Predictor_OnUpdated;
        _predictor.Failed += Predictor_OnFailed;
        return _predictor;
    }

    #endregion

    #region Actions

    /// <summary>
    /// "Predict now" click handler.
    /// </summary>
    private async void PredictNow_OnClick(object sender, RoutedEventArgs e)
    {
        var predictor = EnsurePredictor();

        if (predictor == null)
            return;

        IsBusy = true;
        StatusText = "Updating the candles and predicting…";

        try
        {
            // The result is displayed by the "Updated" event handler.
            await predictor.UpdateAsync(CancellationToken.None);
        }
        catch (ObjectDisposedException)
        {
            // The active model has changed meanwhile.
        }
        catch (Exception exception)
        {
            StatusText = $"Prediction failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// "Start/Stop live" click handler.
    /// </summary>
    private async void Live_OnClick(object sender, RoutedEventArgs e)
    {
        if (IsLive)
        {
            var predictor = _predictor;
            await predictor.StopAsync();
            StatusText = "Live predictions stopped.";
        }
        else
        {
            var predictor = EnsurePredictor();

            if (predictor == null)
                return;

            predictor.Start();
            StatusText = "Live: a prediction is made as soon as a new candle starts and scored when it closes.";
        }

        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(LiveButtonText));
        OnPropertyChanged(nameof(CanToggleLive));
    }

    private void Predictor_OnUpdated(object sender, LiveUpdate update) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (sender == _predictor)
                Show(update);
        });

    private void Predictor_OnFailed(object sender, Exception exception) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (sender == _predictor)
                StatusText = $"{DateTime.Now:HH:mm:ss}: update failed ({exception.Message}); retrying shortly.";
        });

    /// <summary>
    /// Displays the result of an update.
    /// </summary>
    private void Show(LiveUpdate update)
    {
        var span = _active.Model.Info.Granularity.Span;
        _current = update.Prediction != null && update.Prediction.ForCandleOpenUtc + span > update.TimeUtc ? update.Prediction : null;
        _candles = update.Candles;
        ShowPrediction(_current);
        RefreshJournal();

        var scoredCount = update.Resolved.Count(x => !double.IsNaN(x.Label));
        var resolved = scoredCount > 0 ? $" {scoredCount} prediction(s) scored." : "";
        StatusText = $"{update.TimeUtc.ToLocalTime():HH:mm:ss}: " +
                     (update.Message ?? (update.IsNew ? "new prediction made." : "the current candle is already predicted.")) + resolved +
                     (IsLive ? " Live mode is on." : "");
    }

    #endregion

    #region Display

    /// <summary>
    /// Fills the prediction card.
    /// </summary>
    private void ShowPrediction(LivePrediction prediction)
    {
        var info = _active?.Model.Info;

        if (prediction == null || info == null)
        {
            TargetText = info == null ? "" : "No prediction for the current candle yet.";
            CountdownText = "";
            DirectionText = "–";
            ProbabilityText = "";
            CorrectedText = "";
            PUpValue = 0.5;
            ImpliedText = "";
            ContextText = info == null ? "" : DescribeModelQuality(info);
            return;
        }

        var span = info.Granularity.Span;
        var open = prediction.ForCandleOpenUtc.ToLocalTime();
        TargetText = $"Candle {open:yyyy-MM-dd HH:mm} – {open + span:HH:mm} (local time), " +
                     $"predicted at {prediction.MadeUtc.ToLocalTime():HH:mm:ss} from the closed candles before it.";
        DirectionText = prediction.PredictsUp ? "▲ UP" : "▼ DOWN";
        ProbabilityText = $"P(up) = {ReportFormatter.Percent(prediction.PUp)}";
        CorrectedText = prediction.CorrectedPUp is { } corrected
            ? $"Corrected P(up) = {ReportFormatter.Percent(corrected)}"
            : "Corrected P(up): not available";
        PUpValue = prediction.PUp;
        ImpliedText = DescribeImpliedMove(prediction);
        ContextText = DescribeModelQuality(info);
        UpdateCountdown();
    }

    private static string DescribeImpliedMove(LivePrediction prediction)
    {
        var implied = prediction.Implied;

        if (implied == null)
            return "Too few test samples at this confidence to estimate the size of the move.";

        string Price(double logReturn) => ReportFormatter.Price(prediction.CloseAtPrediction * Math.Exp(logReturn));

        return $"In the test period, when the model was at least this confident (|P − 0.5| ≥ {implied.MinConfidence.ToString("0.00", CultureInfo.InvariantCulture)}) and said " +
               $"{(prediction.PredictsUp ? "up" : "down")} ({implied.SampleCount:N0} cases), the candle moved on average " +
               $"{ReportFormatter.Percent(Math.Exp(implied.MeanReturn) - 1, 3)} (median {ReportFormatter.Percent(Math.Exp(implied.MedianReturn) - 1, 3)}): " +
               $"from {ReportFormatter.Price(prediction.CloseAtPrediction)} to ≈ {Price(implied.MeanReturn)} " +
               $"(median ≈ {Price(implied.MedianReturn)}). Accuracy at this confidence: {ReportFormatter.Interval(implied.Accuracy)}.";
    }

    private static string DescribeModelQuality(PredictorModelInfo info) =>
        info.TestReport == null ? "" :
            $"Test accuracy of the model: {ReportFormatter.Interval(info.TestReport.Accuracy)}. {ReportFormatter.Verdict(info.TestReport)}";

    /// <summary>
    /// Updates the countdown of the current prediction.
    /// </summary>
    private void UpdateCountdown()
    {
        if (_current == null || _active == null)
            return;

        var left = _current.ForCandleOpenUtc + _active.Model.Info.Granularity.Span - DateTime.UtcNow;
        CountdownText = left > TimeSpan.Zero
            ? $"Closes in {(left.TotalHours >= 1 ? $"{(int)left.TotalHours} h " : "")}{left.Minutes:D2} min {left.Seconds:D2} s."
            : IsLive ? "Closed; waiting for the exchange to publish it…" : "Closed; press \"Predict now\" to score it and predict the next one.";
    }

    /// <summary>
    /// Refreshes the journal table, the live metrics and the chart.
    /// </summary>
    private void RefreshJournal()
    {
        if (_journal == null || _active == null)
            return;

        var info = _active.Model.Info;
        var resolved = _journal.Resolved;
        var pending = _journal.Pending;

        JournalRows = pending.Select(ToRow).Concat(resolved.Select(ToRow)).OrderByDescending(x => x.Key).Select(x => x.Row).ToArray();

        var live = _journal.GetLiveReport();
        var scoredCount = live?.SampleCount ?? 0;
        var notScoredText = resolved.Count > scoredCount
            ? $", {resolved.Count - scoredCount:N0} not scored (candle missing or too old)" : "";
        LiveMetricsText = live == null
            ? $"No scored live predictions yet ({pending.Count} pending{notScoredText})."
            : $"{scoredCount:N0} scored ({live.TieCount:N0} flat){notScoredText}, {pending.Count} pending. Accuracy {ReportFormatter.Interval(live.Accuracy)} " +
              $"vs. {ReportFormatter.Percent(info.TestReport?.Accuracy?.Value ?? double.NaN)} on the test period; " +
              $"log-loss {ReportFormatter.Number(live.LogLoss)} (base rate {ReportFormatter.Number(live.BaselineLogLoss)}), " +
              $"Brier {ReportFormatter.Number(live.Brier)}.";

        if (_journal.GetCorrectionReports() is { Raw: { } raw, Corrected: { } corrected })
            LiveMetricsText += $"\nCorrected probabilities ({corrected.SampleCount:N0} scored): log-loss {ReportFormatter.Number(corrected.LogLoss)} " +
                               $"vs. {ReportFormatter.Number(raw.LogLoss)} raw, Brier {ReportFormatter.Number(corrected.Brier)} vs. {ReportFormatter.Number(raw.Brier)} raw.";

        DriftText = PredictionJournal.IsDrifting(live, info.TestReport)
            ? "⚠ Drift: the live accuracy is significantly below the test accuracy; the model may no longer fit the market."
            : live != null && live.Accuracy.Trials < PredictionJournal.MinDriftTrials
                ? $"Drift is judged after {PredictionJournal.MinDriftTrials} scored non-flat predictions."
                : "";

        RefreshChart();
    }

    private static (DateTime Key, JournalRow Row) ToRow(LivePrediction prediction) =>
        (prediction.ForCandleOpenUtc, new JournalRow(prediction.ForCandleOpenUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
            prediction.MadeUtc.ToLocalTime().ToString("MM-dd HH:mm:ss"), ReportFormatter.Percent(prediction.PUp),
            prediction.CorrectedPUp is { } corrected ? ReportFormatter.Percent(corrected) : "–",
            prediction.PredictsUp ? "▲ up" : "▼ down", ReportFormatter.Price(prediction.CloseAtPrediction), "", "pending"));

    private static (DateTime Key, JournalRow Row) ToRow(ResolvedPrediction resolved)
    {
        var (key, row) = ToRow(resolved.Prediction);
        var outcome = resolved.Correct switch
        {
            true => "✔ correct",
            false => "✘ wrong",
            null => double.IsNaN(resolved.Label) ? "not scored" : "flat",
        };

        return (key, row with
        {
            Actual = double.IsFinite(resolved.ActualReturn) ? ReportFormatter.Percent(Math.Exp(resolved.ActualReturn) - 1, 3) : "n/a",
            Outcome = outcome,
        });
    }

    /// <summary>
    /// Shows the recent candles with the prediction markers.
    /// </summary>
    private void RefreshChart()
    {
        var info = _active?.Model.Info;
        var candles = _candles.Where(x => !x.IsInvalid()).TakeLast(ChartCandles).ToArray();

        if (info == null || candles.Length == 0 || _journal == null)
        {
            Chart.SetAnnotations([]);
            Chart.UpdatePlots(null);
            return;
        }

        var span = info.Granularity.Span;
        var byOpenTime = candles.ToDictionary(x => x.OpenTime);
        var annotations = new List<ChartAnnotation>();

        foreach (var resolved in _journal.Resolved)
        {
            if (!byOpenTime.TryGetValue(resolved.Prediction.ForCandleOpenUtc, out var candle))
                continue;

            var up = resolved.Prediction.PredictsUp;
            var outcome = resolved.Correct switch { true => AnnotationOutcome.Hit, false => AnnotationOutcome.Miss, null => AnnotationOutcome.Tie };
            annotations.Add(ChartAnnotation.ForCandle(candle, up, outcome,
                $"Predicted {(up ? "up" : "down")}, P(up) = {ReportFormatter.Percent(resolved.Prediction.PUp)}" +
                (resolved.Prediction.CorrectedPUp is { } corrected ? $", corrected {ReportFormatter.Percent(corrected)}" : "")));
        }

        Chart.SetAnnotations(annotations);
        Chart.UpdatePlots(new ChartData(candles, [], [], span.TotalDays * VisibleChartCandles) { EndsWithNewest = true });
    }

    #endregion
}
