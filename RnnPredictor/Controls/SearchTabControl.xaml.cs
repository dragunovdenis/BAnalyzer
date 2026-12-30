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

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using BAnalyzer.DataStructures;
using BAnalyzer.Utils;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.Prediction.Search;
using RnnPredictor.Controllers;
using RnnPredictor.DataStructures;
using RnnPredictor.Utils;
using ScottPlot;

namespace RnnPredictor.Controls;

/// <summary>
/// A row of the ranking of a search.
/// </summary>
public sealed class SearchRow(RankedCandidate ranked, int? winner)
{
    /// <summary>The candidate.</summary>
    public RankedCandidate Ranked { get; } = ranked;

    /// <summary>Marks the winner and the current settings.</summary>
    public string Mark { get; } = ranked.Id == winner ? ranked.Id == 0 ? "★ current" : "★ winner" : ranked.Id == 0 ? "current" : "";

    /// <summary>How thoroughly the candidate has been examined.</summary>
    public string Stage { get; } = ranked.Stage switch { 1 => "partly", 2 => "fully", _ => "repeatedly" };

    /// <summary>Log-loss skill.</summary>
    public string Skill { get; } = ReportFormatter.Percent(ranked.Skill, 3);

    /// <summary>Difference from the current settings.</summary>
    public string Difference { get; } = ranked.Id == 0 ? "–"
        : $"{ReportFormatter.Percent(ranked.VersusBaseline.Difference, 3)} ± {ReportFormatter.Percent(ranked.VersusBaseline.StandardError, 3)}";

    /// <summary>Depth.</summary>
    public int Depth => Ranked.Candidate.Depth;

    /// <summary>Hidden layers.</summary>
    public string Hidden { get; } = string.Join(",", ranked.Candidate.Training.HiddenLayers);

    /// <summary>Learning rate.</summary>
    public string LearningRate { get; } = ranked.Candidate.Training.LearningRate.ToString(CultureInfo.InvariantCulture);

    /// <summary>Batch size.</summary>
    public int BatchSize => Ranked.Candidate.Training.BatchSize;

    /// <summary>L2 regularization factor.</summary>
    public string L2 { get; } = ranked.Candidate.Training.L2.ToString(CultureInfo.InvariantCulture);

    /// <summary>Features.</summary>
    public string Features { get; } = ranked.Candidate.Features.ToString();
}

/// <summary>
/// A stored search offered for selection.
/// </summary>
public sealed record StoredSearch(SearchState State)
{
    /// <inheritdoc/>
    public override string ToString() =>
        $"{State.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm} · {State.Target.Symbol} · {State.Target.Granularity.Name}";
}

/// <summary>
/// Hyper-parameter that can be plotted against the score.
/// </summary>
public sealed record SearchAxis(string Name, Func<Candidate, double> GetValue, bool IsLogarithmic)
{
    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>
/// Search tab: looks for better hyper-parameters.
/// </summary>
public partial class SearchTabControl
{
    /// <summary>Minimal interval between updates of the ranking while searching.</summary>
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private PredictorWorkspace _workspace;
    private Action<Candidate> _applyToTraining;
    private CancellationTokenSource _cancellation;
    private Task _search = Task.CompletedTask;
    private SearchState _shown;
    private IReadOnlyList<RankedCandidate> _ranking = [];

    /// <summary>
    /// Constructor.
    /// </summary>
    public SearchTabControl()
    {
        InitializeComponent();
        ThemeListener.Attach(this, RedrawPlot, SkillPlot);
    }

    /// <summary>
    /// Binds the control to the given workspace.
    /// </summary>
    /// <param name="workspace">The workspace.</param>
    /// <param name="applyToTraining">Fills in hyper-parameters on the Training tab.</param>
    public void Initialize(PredictorWorkspace workspace, Action<Candidate> applyToTraining)
    {
        _workspace = workspace;
        _applyToTraining = applyToTraining;
        var space = workspace.Settings.SearchSpace;
        _depthText = Format(space.Depth.Min, space.Depth.Max);
        _layerSizeText = Format(space.LayerSize.Min, space.LayerSize.Max);
        _maxLayersText = Format(space.MaxLayers);
        _learningRateText = Format(space.LearningRate.Min, space.LearningRate.Max);
        _batchSizesText = string.Join(",", space.BatchSizes);
        _l2Text = Format(space.L2.Min, space.L2.Max);
        _threadsText = Format(workspace.Settings.SearchThreads);

        workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PredictorWorkspace.Target) or nameof(PredictorWorkspace.IsComputing))
                OnPropertyChanged(string.Empty);
        };

        StatusText = "Choose what to try and press \"Start\". Missing history is downloaded first.";
        OnPropertyChanged(string.Empty);
        RedrawPlot();
    }

    private static string Format(double value) => value.ToString("0.##########", CultureInfo.InvariantCulture);

    private static string Format(double min, double max) => min == max ? Format(min) : $"{Format(min)}-{Format(max)}";

    #region Inputs

    private string _depthText;

    /// <summary>Range of depths as typed by the user.</summary>
    public string DepthText { get => _depthText; set => SetInput(ref _depthText, value); }

    private string _layerSizeText;

    /// <summary>Range of the sizes of the hidden layers as typed by the user.</summary>
    public string LayerSizeText { get => _layerSizeText; set => SetInput(ref _layerSizeText, value); }

    private string _maxLayersText;

    /// <summary>Maximal number of hidden layers as typed by the user.</summary>
    public string MaxLayersText { get => _maxLayersText; set => SetInput(ref _maxLayersText, value); }

    private string _learningRateText;

    /// <summary>Range of learning rates as typed by the user.</summary>
    public string LearningRateText { get => _learningRateText; set => SetInput(ref _learningRateText, value); }

    private string _batchSizesText;

    /// <summary>Batch sizes as typed by the user.</summary>
    public string BatchSizesText { get => _batchSizesText; set => SetInput(ref _batchSizesText, value); }

    private string _l2Text;

    /// <summary>Range of L2 regularization factors as typed by the user.</summary>
    public string L2Text { get => _l2Text; set => SetInput(ref _l2Text, value); }

    private string _threadsText;

    /// <summary>Number of parallel trainings as typed by the user.</summary>
    public string ThreadsText { get => _threadsText; set => SetInput(ref _threadsText, value); }

    /// <summary>"True" if the taker imbalance is switched on and off by the search.</summary>
    public bool TryTakerImbalance
    {
        get => _workspace != null && _workspace.Settings.SearchFeatures.HasFlag(FeatureSet.TakerImbalance);
        set => SetFeature(FeatureSet.TakerImbalance, value);
    }

    /// <summary>"True" if the calendar features are switched on and off by the search.</summary>
    public bool TryCalendar
    {
        get => _workspace != null && _workspace.Settings.SearchFeatures.HasFlag(FeatureSet.Calendar);
        set => SetFeature(FeatureSet.Calendar, value);
    }

    /// <summary>"True" if the taker imbalance is available for the selected target.</summary>
    public bool IsTakerImbalanceEnabled => CanEdit && PredictorWorkspace.IsTakerImbalanceAvailable(_workspace.Target);

    /// <summary>"True" if the calendar features are available for the selected target.</summary>
    public bool IsCalendarEnabled => CanEdit && PredictorWorkspace.IsCalendarAvailable(_workspace.Target);

    private void SetFeature(FeatureSet feature, bool value)
    {
        if (_workspace == null)
            return;

        var settings = _workspace.Settings;
        settings.SearchFeatures = value ? settings.SearchFeatures | feature : settings.SearchFeatures & ~feature;
    }

    /// <summary>Levels of thoroughness.</summary>
    public IReadOnlyList<SearchEffort> Efforts { get; } = Enum.GetValues<SearchEffort>();

    /// <summary>The selected thoroughness.</summary>
    public SearchEffort Effort
    {
        get => _workspace?.Settings.SearchEffort ?? SearchEffort.Normal;
        set
        {
            if (_workspace == null)
                return;

            _workspace.Settings.SearchEffort = value;
            OnPropertyChanged();
        }
    }

    private string _inputError;

    /// <summary>Description of an invalid input or "null".</summary>
    public string InputError
    {
        get => _inputError;
        private set
        {
            if (SetField(ref _inputError, value))
                OnPropertyChanged(nameof(CanStart));
        }
    }

    /// <summary>
    /// Assigns an input field, validates all the inputs and stores them in the settings if they are valid.
    /// </summary>
    private void SetInput(ref string field, string value, [CallerMemberName] string propertyName = null)
    {
        if (!SetField(ref field, value, propertyName) || _workspace == null)
            return;

        try
        {
            var depth = ParseRange(DepthText, "Depth", 1, TrainingTabControl.MaxDepth);
            var layerSize = ParseRange(LayerSizeText, "Neurons per layer", 1, TrainingTabControl.MaxLayerSize);
            var learningRate = ParseRange(LearningRateText, "Learning rate", 0, TrainingTabControl.MaxRate);
            var l2 = ParseRange(L2Text, "L2 regularization", 0, TrainingTabControl.MaxRate, allowZero: true);
            var space = new SearchSpace
            {
                Depth = new IntRange(ToInt(depth.Min, "Depth"), ToInt(depth.Max, "Depth")),
                LayerSize = new IntRange(ToInt(layerSize.Min, "Neurons per layer"), ToInt(layerSize.Max, "Neurons per layer")),
                MaxLayers = TrainingTabControl.ParseInt(MaxLayersText, "Hidden layers, at most", 1, 5),
                LearningRate = new RealRange(learningRate.Min, learningRate.Max),
                BatchSizes = (BatchSizesText ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => TrainingTabControl.ParseInt(x, "Batch sizes", 1, TrainingTabControl.MaxCount)).ToArray(),
                L2 = new RealRange(l2.Min, l2.Max),
            };
            space.Validate();
            _workspace.Settings.SearchThreads = TrainingTabControl.ParseInt(ThreadsText, "Threads", 1, Environment.ProcessorCount);
            _workspace.Settings.SearchSpace = space;
            InputError = null;
        }
        catch (ArgumentException e)
        {
            InputError = GetMessage(e);
        }
    }

    /// <summary>
    /// Returns the message without the name of the parameter, which says nothing to the user.
    /// </summary>
    private static string GetMessage(ArgumentException e) => e.Message.Split(" (Parameter ")[0];

    private static int ToInt(double value, string name) => value == Math.Floor(value) ? (int)value
        : throw new ArgumentException($"{name}: enter integers.");

    /// <summary>
    /// Parses a range like "6-48" or a single value; both ends must be positive, unless a single zero is allowed.
    /// </summary>
    private static (double Min, double Max) ParseRange(string text, string name, double min, double max,
        bool allowZero = false)
    {
        // The minus of an exponent (1e-5) does not separate the ends.
        var parts = Regex.Split(text?.Trim() ?? "", @"(?<![eE])\s*[-–]\s*");
        var result = (Min: TrainingTabControl.ParseDouble(parts[0], name, min, max), Max: TrainingTabControl.ParseDouble(parts[^1], name, min, max));

        if (parts.Length > 2 || !(result.Min > 0 || allowZero && result.Max == 0) || result.Min > result.Max)
            throw new ArgumentException($"{name}: enter a range of positive numbers, e.g. \"6-48\", or a single number.");

        return result;
    }

    #endregion

    #region Search

    /// <summary>"True" while a search started on this tab is running.</summary>
    public bool IsSearching => _cancellation != null;

    /// <summary>"True" if the inputs can be changed.</summary>
    public bool CanEdit => _workspace != null && !IsSearching;

    /// <summary>"True" if a new search can be started.</summary>
    public bool CanStart => _workspace is { Target.IsValid: true, IsComputing: false } && InputError == null;

    /// <summary>"True" if the shown search can be continued.</summary>
    public bool CanContinue => _workspace is { IsComputing: false } && _shown is { Final: null };

    /// <summary>"True" if the shown search can be deleted.</summary>
    public bool CanDelete => !IsSearching && _selectedSearch != null;

    private string _statusText;

    /// <summary>Status of the search.</summary>
    public string StatusText { get => _statusText; private set => SetField(ref _statusText, value); }

    private string _verdictText;

    /// <summary>The verdict of the shown search.</summary>
    public string VerdictText { get => _verdictText; private set => SetField(ref _verdictText, value); }

    private double _progressValue;

    /// <summary>Progress of the current round in [0, 1].</summary>
    public double ProgressValue { get => _progressValue; private set => SetField(ref _progressValue, value); }

    /// <summary>
    /// Start button click handler.
    /// </summary>
    private void Start_OnClick(object sender, RoutedEventArgs e)
    {
        if (!CanStart)
            return;

        try
        {
            StartSearch(CreateSearch());
        }
        catch (ArgumentException exception)
        {
            StatusText = GetMessage(exception);
        }
    }

    /// <summary>
    /// Creates a search according to the inputs.
    /// </summary>
    private SearchState CreateSearch()
    {
        var settings = _workspace.Settings;
        var target = _workspace.Target;
        var now = DateTime.UtcNow;
        var features = new List<FeatureSet> { _workspace.GetEffectiveFeatureSet(target) };

        void Vary(FeatureSet feature, bool isAvailable)
        {
            if (isAvailable && settings.SearchFeatures.HasFlag(feature))
                features.AddRange(features.Select(x => x ^ feature).ToArray());
        }

        Vary(FeatureSet.TakerImbalance, PredictorWorkspace.IsTakerImbalanceAvailable(target));
        Vary(FeatureSet.Calendar, PredictorWorkspace.IsCalendarAvailable(target));

        var options = settings.SearchEffort switch
        {
            SearchEffort.Quick => SearchOptions.Quick,
            SearchEffort.Thorough => SearchOptions.Thorough,
            _ => SearchOptions.Normal,
        };

        return new SearchState(
            new SearchTarget(target.ExchangeName, target.Symbol, target.AuxiliarySymbol, target.Granularity.Encode(),
                _workspace.GetHistoryStart(target.Granularity, now), now),
            new Candidate(settings.Depth, features[0], settings.Training),
            settings.SearchSpace with { FeatureSets = features.ToArray() },
            options with
            {
                TieThreshold = settings.TieThreshold, TrainFraction = settings.TrainFraction,
                ValidationFraction = settings.ValidationFraction, VolumeLookback = PredictorWorkspace.VolumeLookback,
            });
    }

    /// <summary>
    /// Continue button click handler.
    /// </summary>
    private void Continue_OnClick(object sender, RoutedEventArgs e)
    {
        if (CanContinue)
            StartSearch(_shown);
    }

    /// <summary>
    /// Stop button click handler.
    /// </summary>
    private async void Stop_OnClick(object sender, RoutedEventArgs e) => await StopAsync();

    /// <summary>
    /// Stops the search (if any); the returned task completes when it has stopped.
    /// </summary>
    public Task StopAsync()
    {
        if (IsSearching)
        {
            StatusText = "Stopping…";
            _cancellation.Cancel();
        }

        return _search;
    }

    private void StartSearch(SearchState state) => _search = RunAsync(state);

    /// <summary>
    /// Runs the given search.
    /// </summary>
    private async Task RunAsync(SearchState state)
    {
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        _workspace.IsComputing = true;
        _selectedSearch = null;
        ShowRanking(state, [], null);
        ProgressValue = 0;
        StatusText = $"{state.Target}: preparing the data…";
        string warning = null;
        OnPropertyChanged(string.Empty);

        try
        {
            var threads = _workspace.Settings.SearchThreads;

            // A search that has been started goes on with the data it was started with.
            if (state.DataSignature == null)
            {
                warning = await UpdateHistoryAsync(state, cancellation);
                VerdictText = warning;
                StatusText = $"{state.Target}: preparing the data…";
            }

            var progress = new RankingProgress(state, (x, ranking, left) => Dispatcher.BeginInvoke(() =>
                OnProgress(state, cancellation, x, ranking, left, warning)));
            string path = null;
            var uses = 0;

            using (var model = await Task.Run(() =>
                   {
                       var data = SearchRunner.CreateData(state, _workspace.History);
                       _workspace.Searches.Save(state);
                       uses = _workspace.Searches.CountHoldoutUses(state, data.HoldoutBegin, data.HoldoutEnd);
                       return SearchRunner.Run(state, data, _workspace.Searches, threads, progress, cancellation.Token);
                   }))
            {
                if (model != null)
                    path = await Task.Run(() => _workspace.Models.Save(model));
            }

            var verdict = path == null ? null : DescribeVerdict(state, uses);
            ShowRanking(state, SearchRanking.Rank(state), $"{verdict} {warning}".Trim());
            StatusText = path == null ? $"{state.Target}: stopped. Press \"Continue\" to go on."
                : $"{state.Target}: finished. The model of the winner is saved; you can load it on the Models tab.";

            if (path != null)
            {
                ProgressValue = 1;
                _workspace.NotifyModelsChanged();
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = $"{state.Target}: stopped before the first training. Press \"Continue\" to go on.";
        }
        catch (Exception exception)
        {
            StatusText = $"{state.Target}: the search failed: {exception.Message}";

            // A search without any training is not worth continuing: a new one gets a better period.
            if (state.DataSignature == null)
                _shown = null;
        }
        finally
        {
            _cancellation = null;
            _workspace.IsComputing = false;
            OnPropertyChanged(string.Empty);
        }

        await RefreshSearchesAsync();
    }

    /// <summary>
    /// Downloads what is missing in the history of the given new search and returns the warning (if any).
    /// If this is canceled, the search is stored, so that it can be continued later.
    /// </summary>
    private async Task<string> UpdateHistoryAsync(SearchState state, CancellationTokenSource cancellation)
    {
        var client = Enum.TryParse<ExchangeId>(state.Target.Exchange, out var exchange)
            ? _workspace.GetClient(exchange) : null;
        var progress = new Progress<string>(x =>
        {
            if (_cancellation == cancellation && !cancellation.IsCancellationRequested)
                StatusText = $"{state.Target}: {x}";
        });

        try
        {
            return await _workspace.DownloadAsync(() => SearchRunner.UpdateHistoryAsync(state, _workspace.History,
                client, progress, cancellation.Token));
        }
        catch (OperationCanceledException)
        {
            await Task.Run(() => _workspace.Searches.Save(state));
            throw;
        }
    }

    /// <summary>
    /// Shows the progress of the running search.
    /// </summary>
    private void OnProgress(SearchState state, CancellationTokenSource cancellation, SearchProgress progress,
        IReadOnlyList<RankedCandidate> ranking, TimeSpan? left, string warning)
    {
        if (_cancellation != cancellation || cancellation.IsCancellationRequested)
            return;

        ProgressValue = (double)progress.Completed / Math.Max(1, progress.Total);
        var round = progress.Round == HyperParameterSearch.FinalRound ? "comparing the winner with the current settings on unseen data"
            : $"round {progress.Round} of {HyperParameterSearch.FinalRound}";
        StatusText = $"{state.Target}: {round}, {progress.Completed:N0} of {progress.Total:N0} trainings" +
                     (left is { } time ? $", at most about {ReportFormatter.Duration(time)} left in this round." : ".");
        ShowRanking(state, ranking, warning);
    }

    /// <summary>
    /// Ranks the candidates whenever trainings complete. Called by the threads of the search while nobody changes the state.
    /// </summary>
    private sealed class RankingProgress(SearchState state, Action<SearchProgress, IReadOnlyList<RankedCandidate>, TimeSpan?> show) : IProgress<SearchProgress>
    {
        private readonly Stopwatch _sinceRefresh = Stopwatch.StartNew();
        private readonly Stopwatch _round = new();
        private int _completedBefore;

        /// <inheritdoc/>
        public void Report(SearchProgress value)
        {
            var isFirst = !_round.IsRunning || value.Completed == 0 || value.Completed < _completedBefore;

            if (isFirst)
            {
                _completedBefore = value.Completed;
                _round.Restart();
            }
            else if (value.Completed < value.Total && _sinceRefresh.Elapsed < RefreshInterval)
                return;

            _sinceRefresh.Restart();
            var completed = value.Completed - _completedBefore;
            show(value, SearchRanking.Rank(state),
                completed > 0 ? _round.Elapsed * ((double)(value.Total - value.Completed) / completed) : null);

            // The next report belongs to the next round.
            if (value.Completed == value.Total)
                _round.Reset();
        }
    }

    #endregion

    #region Results

    private IReadOnlyList<SearchRow> _rows = [];

    /// <summary>Rows of the ranking.</summary>
    public IReadOnlyList<SearchRow> Rows { get => _rows; private set => SetField(ref _rows, value); }

    private SearchRow _selectedRow;

    /// <summary>The selected row of the ranking.</summary>
    public SearchRow SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetField(ref _selectedRow, value))
                OnPropertyChanged(nameof(CanCopy));
        }
    }

    /// <summary>"True" if the selected candidate can be copied to the Training tab.</summary>
    public bool CanCopy => SelectedRow != null && _workspace is { IsComputing: false };

    /// <summary>
    /// Shows the given ranking.
    /// </summary>
    private void ShowRanking(SearchState state, IReadOnlyList<RankedCandidate> ranking, string verdict)
    {
        // The same number means another candidate in another search.
        var selected = _shown?.Id == state.Id ? SelectedRow?.Ranked.Id : null;
        var winner = state.Final?.Winner;
        _shown = state;
        _ranking = ranking;
        Rows = ranking.OrderByDescending(x => x.Id == winner).Select(x => new SearchRow(x, winner)).ToArray();
        SelectedRow = Rows.FirstOrDefault(x => x.Ranked.Id == selected) ?? (winner != null ? Rows.FirstOrDefault() : null);
        VerdictText = verdict;
        OnPropertyChanged(nameof(CanContinue));
        RedrawPlot();
    }

    /// <summary>
    /// Describes the outcome of a finished search.
    /// </summary>
    private static string DescribeVerdict(SearchState state, int holdoutUses)
    {
        var final = state.Final;
        var verdict = final.Winner == 0 ? "The current settings have won: the search has found nothing better."
            : final.Verdict switch
            {
                SearchVerdict.Better => "The winner is better than the current settings.",
                SearchVerdict.Worse => "The winner is worse than the current settings on unseen data. Keep the current ones.",
                _ => "No reliable difference between the winner and the current settings on unseen data. Keeping the current ones is just as good.",
            };

        static string Describe(HoldoutResult[] x) => $"log-loss skill {ReportFormatter.Percent(x.Average(y => y.Skill), 3)}, " +
                                                     $"accuracy {ReportFormatter.Percent(x.Average(y => y.Accuracy), 2)}";

        return $"{verdict} Unseen period {final.HoldoutBegin:yyyy-MM-dd} – {final.HoldoutEnd:yyyy-MM-dd}, averages of {final.WinnerResults.Length} trainings: " +
               (final.Winner == 0 ? "" : $"winner {Describe(final.WinnerResults)}; ") + $"current settings {Describe(final.BaselineResults)}." +
               (final.Winner == 0 ? "" : $" Difference in skill {ReportFormatter.Percent(final.Difference, 3)} " +
                                         $"[{ReportFormatter.Percent(final.Lower, 3)} – {ReportFormatter.Percent(final.Upper, 3)}].") +
               (holdoutUses > 0 ? $" ⚠ {holdoutUses} other search(es) of this coin and granularity have used the same period, which makes the verdict less reliable." : "");
    }

    /// <summary>
    /// Copy button click handler.
    /// </summary>
    private void Copy_OnClick(object sender, RoutedEventArgs e)
    {
        if (!CanCopy)
            return;

        _applyToTraining(SelectedRow.Ranked.Candidate);
        StatusText = $"Copied to the Training tab: {SelectedRow.Ranked.Candidate}.";
    }

    #endregion

    #region Stored searches

    /// <summary>The stored searches (newest first).</summary>
    public ObservableCollection<StoredSearch> Searches { get; } = [];

    private StoredSearch _selectedSearch;

    /// <summary>The stored search that is shown.</summary>
    public StoredSearch SelectedSearch
    {
        get => _selectedSearch;
        set
        {
            if (IsSearching || !SetField(ref _selectedSearch, value))
                return;

            OnPropertyChanged(nameof(CanDelete));

            if (value != null)
                Show(value.State);
        }
    }

    private async void Show(SearchState state)
    {
        var (ranking, uses) = await Task.Run(() => (SearchRanking.Rank(state), state.Final == null ? 0
            : _workspace.Searches.CountHoldoutUses(state, state.Final.HoldoutBegin, state.Final.HoldoutEnd)));

        if (IsSearching || _selectedSearch?.State != state)
            return;

        ProgressValue = 0;
        StatusText = $"{state.Target}: search of {state.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm}, {state.Trials.Count:N0} trainings" +
                     (state.Final == null ? "; not finished, press \"Continue\" to go on." : ".");
        ShowRanking(state, ranking, state.Final == null ? null : DescribeVerdict(state, uses));
    }

    /// <summary>
    /// Reads the stored searches again.
    /// </summary>
    private async Task RefreshSearchesAsync()
    {
        var searches = await Task.Run(() => _workspace.Searches.List());
        var shown = _shown?.Id;
        Searches.Clear();

        foreach (var search in searches)
            Searches.Add(new StoredSearch(search));

        // The shown results stay as they are.
        _selectedSearch = Searches.FirstOrDefault(x => x.State.Id == shown);
        OnPropertyChanged(nameof(SelectedSearch));
        OnPropertyChanged(nameof(CanDelete));
    }

    /// <summary>
    /// Visibility change handler: the stored searches are read when the tab is shown.
    /// </summary>
    private async void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && _workspace != null && !IsSearching)
            await RefreshSearchesAsync();
    }

    /// <summary>
    /// Delete button click handler.
    /// </summary>
    private async void Delete_OnClick(object sender, RoutedEventArgs e)
    {
        if (!CanDelete || MessageBox.Show(Window.GetWindow(this)!, $"Delete the search \"{_selectedSearch}\"? Saved models stay.",
                "RnnPredictor", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try
        {
            File.Delete(_workspace.Searches.GetPath(_selectedSearch.State));
            _shown = null;
            _ranking = [];
            Rows = [];
            VerdictText = null;
            StatusText = "The search is deleted.";
            OnPropertyChanged(nameof(CanContinue));
            RedrawPlot();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StatusText = $"Failed to delete the search: {exception.Message}";
        }

        await RefreshSearchesAsync();
    }

    #endregion

    #region Plot

    /// <summary>Hyper-parameters that can be plotted.</summary>
    public IReadOnlyList<SearchAxis> Axes { get; } =
    [
        new("Depth (candles)", x => x.Depth, true),
        new("Number of weights", x => x.WeightCount, true),
        new("Learning rate", x => x.Training.LearningRate, true),
        new("Batch size", x => x.Training.BatchSize, true),
        new("L2 regularization (0 is shown on the left)", x => x.Training.L2 > 0 ? x.Training.L2 : 1e-6, true),
    ];

    private SearchAxis _selectedAxis;

    /// <summary>The plotted hyper-parameter.</summary>
    public SearchAxis SelectedAxis
    {
        get => _selectedAxis ?? Axes[0];
        set
        {
            if (SetField(ref _selectedAxis, value))
                RedrawPlot();
        }
    }

    /// <summary>
    /// Draws the skills of the candidates against the selected hyper-parameter.
    /// </summary>
    private void RedrawPlot()
    {
        var axis = SelectedAxis;
        var plot = PlotUtils.Prepare(SkillPlot, "Log-loss skill of the candidates (higher is better)", axis.Name, "Skill, %");
        plot.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericAutomatic
        {
            LabelFormatter = x => Math.Pow(10, x).ToString("G2", CultureInfo.InvariantCulture),
        };

        void Add(string name, Color color, MarkerShape shape, Func<RankedCandidate, bool> predicate)
        {
            var shown = _ranking.Where(x => predicate(x) && double.IsFinite(x.Skill)).ToArray();

            if (shown.Length == 0)
                return;

            var points = plot.Add.ScatterPoints(shown.Select(x => Math.Log10(axis.GetValue(x.Candidate))).ToArray(),
                shown.Select(x => 100 * x.Skill).ToArray(), color);
            points.MarkerSize = 8;
            points.MarkerShape = shape;
            points.LegendText = name;
        }

        Add("Examined partly", ScottPlotPalette.ForegroundColor.WithAlpha(0.5), MarkerShape.OpenCircle, x => x.Id != 0 && x.Stage == 1);
        Add("Examined on all periods", Colors.DodgerBlue, MarkerShape.FilledCircle, x => x.Id != 0 && x.Stage == 2);
        Add("Examined repeatedly", Colors.LimeGreen, MarkerShape.FilledCircle, x => x.Id != 0 && x.Stage == 3);
        Add("Current settings", Colors.Orange, MarkerShape.FilledDiamond, x => x.Id == 0);

        if (_ranking.Count > 0)
        {
            plot.ShowLegend(Alignment.LowerRight);
            plot.Axes.AutoScale();

            // A few hopeless candidates must not flatten the interesting part of the chart.
            var skills = _ranking.Select(x => 100 * x.Skill).Where(double.IsFinite).Order().ToArray();

            if (skills.Length > 0)
            {
                var (best, median) = (skills[^1], skills[skills.Length / 2]);
                var bottom = Math.Max(skills[0], best - 3 * (best - median));
                var margin = Math.Max(0.1 * (best - bottom), 0.01);
                plot.Axes.SetLimitsY(bottom - margin, best + margin);
            }
        }

        SkillPlot.Refresh();
    }

    #endregion
}
