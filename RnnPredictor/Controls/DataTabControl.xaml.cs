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
using System.Windows.Threading;
using BAnalyzer.DataStructures;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;
using RnnPredictor.Controllers;
using RnnPredictor.Utils;

namespace RnnPredictor.Controls;

/// <summary>
/// Data tab: choice of the history range, download of the history and a summary of the cached data.
/// </summary>
public partial class DataTabControl : INotifyPropertyChanged
{
    /// <summary>Maximal number of candles displayed on the chart.</summary>
    private const int MaxChartCandles = 2_000;

    /// <summary>Number of candles in the visible time frame of the chart.</summary>
    private const int VisibleChartCandles = 150;

    private const double BytesInMegabyte = 1024.0 * 1024.0;

    private const string DateFormat = "yyyy-MM-dd";

    private readonly DispatcherTimer _summaryTimer;
    private PredictorWorkspace _workspace;
    private CancellationTokenSource _downloadCancellation;
    private int _summaryVersion;

    /// <summary>
    /// Constructor.
    /// </summary>
    public DataTabControl()
    {
        InitializeComponent();
        _summaryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _summaryTimer.Tick += async (_, _) =>
        {
            _summaryTimer.Stop();
            await RefreshSummaryAsync();
        };
    }

    /// <summary>
    /// Binds the control to the given workspace.
    /// </summary>
    public void Initialize(PredictorWorkspace workspace)
    {
        _workspace = workspace;
        _historyCandlesText = workspace.Settings.HistoryCandles.ToString(CultureInfo.InvariantCulture);
        _sinceDateText = workspace.Settings.SinceDate.ToString(DateFormat, CultureInfo.InvariantCulture);
        Chart.DarkMode = workspace.Settings.DarkMode;

        workspace.SelectionChanged += (_, _) =>
        {
            CancelDownload();
            UpdateEstimate();
            ScheduleSummaryRefresh();
        };

        workspace.DatasetSettingsChanged += (_, _) =>
        {
            UpdateEstimate();
            ScheduleSummaryRefresh();
        };

        workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PredictorWorkspace.IsConnected) or nameof(PredictorWorkspace.Target))
                OnPropertyChanged(nameof(CanDownload));
        };

        OnPropertyChanged(string.Empty);
    }

    /// <summary>
    /// Applies the given theme to the chart.
    /// </summary>
    public void ApplyTheme(bool darkMode) => Chart.DarkMode = darkMode;

    #region History range

    /// <summary>"True" if the history is defined by its length.</summary>
    public bool UseLastCandles
    {
        get => _workspace is { Settings.UseSinceDate: false };
        set
        {
            if (value)
                UseSinceDate = false;
        }
    }

    /// <summary>"True" if the history is defined by its start date.</summary>
    public bool UseSinceDate
    {
        get => _workspace is { Settings.UseSinceDate: true };
        set
        {
            if (_workspace == null || _workspace.Settings.UseSinceDate == value)
                return;

            _workspace.Settings.UseSinceDate = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(UseLastCandles));
            ApplyHistoryInputs();
        }
    }

    private string _historyCandlesText;

    /// <summary>Length of the history (in candles) as typed by the user.</summary>
    public string HistoryCandlesText
    {
        get => _historyCandlesText;
        set
        {
            if (SetField(ref _historyCandlesText, value))
                ApplyHistoryInputs();
        }
    }

    private string _sinceDateText;

    /// <summary>Start of the history as typed by the user.</summary>
    public string SinceDateText
    {
        get => _sinceDateText;
        set
        {
            if (SetField(ref _sinceDateText, value))
                ApplyHistoryInputs();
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
                OnPropertyChanged(nameof(CanDownload));
        }
    }

    /// <summary>
    /// Validates the history inputs and stores them in the settings.
    /// </summary>
    private void ApplyHistoryInputs()
    {
        if (_workspace == null)
            return;

        var settings = _workspace.Settings;

        if (settings.UseSinceDate)
        {
            if (!DateTime.TryParseExact(SinceDateText?.Trim(), DateFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date) ||
                date < PredictorWorkspace.EarliestHistoryStart || date >= DateTime.UtcNow)
            {
                InputError = $"Enter a date between {PredictorWorkspace.EarliestHistoryStart.ToString(DateFormat, CultureInfo.InvariantCulture)} and today.";
                return;
            }

            settings.SinceDate = date;
        }
        else
        {
            var text = new string((HistoryCandlesText ?? "").Where(c => !char.IsWhiteSpace(c) && c != ',' && c != '_').ToArray());

            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var candles) ||
                candles < PredictorWorkspace.MinHistoryCandles || candles > PredictorWorkspace.MaxHistoryCandles)
            {
                InputError = $"Enter a number of candles between {PredictorWorkspace.MinHistoryCandles:N0} " +
                             $"and {PredictorWorkspace.MaxHistoryCandles:N0}.";
                return;
            }

            settings.HistoryCandles = candles;
        }

        InputError = null;
        _workspace.NotifyDatasetSettingsChanged();
    }

    private string _estimateText;

    /// <summary>Estimated size of the history and of the dataset.</summary>
    public string EstimateText
    {
        get => _estimateText;
        private set => SetField(ref _estimateText, value);
    }

    /// <summary>
    /// Updates <see cref="EstimateText"/>.
    /// </summary>
    private void UpdateEstimate()
    {
        var target = _workspace?.Target;

        if (target is not { IsValid: true })
        {
            EstimateText = "Select an exchange, a symbol and a granularity.";
            return;
        }

        var now = DateTime.UtcNow;
        var candles = _workspace.GetExpectedHistoryCandles(target.Granularity, now);
        var from = _workspace.GetHistoryStart(target.Granularity, now);
        var counts = DatasetBuilder.Estimate(candles, _workspace.CreateExtractor(), _workspace.CreateDatasetOptions());
        var capped = candles >= PredictorWorkspace.MaxHistoryCandles ? $" (capped at {PredictorWorkspace.MaxHistoryCandles:N0})" : "";

        EstimateText = $"Up to {candles:N0} candles{capped} since {from:yyyy-MM-dd HH:mm} UTC " +
                       $"(≈ {candles * (double)KLine.SizeInBytes / BytesInMegabyte:F1} MB; less if the symbol was listed later). " +
                       $"At depth {_workspace.Settings.Depth}: ≈ {counts.Samples:N0} samples → train {counts.Train:N0} / " +
                       $"validation {counts.Validation:N0} / test {counts.Test:N0}.";
    }

    #endregion

    #region Download

    private bool _isDownloading;

    /// <summary>"True" while downloading.</summary>
    public bool IsDownloading
    {
        get => _isDownloading;
        private set
        {
            if (SetField(ref _isDownloading, value))
                OnPropertyChanged(nameof(CanDownload));
        }
    }

    /// <summary>"True" if download can be started.</summary>
    public bool CanDownload => _workspace is { IsConnected: true, Target.IsValid: true } && !IsDownloading && InputError == null;

    private string _progressText;

    /// <summary>Progress of the download.</summary>
    public string ProgressText
    {
        get => _progressText;
        private set => SetField(ref _progressText, value);
    }

    /// <summary>
    /// Cancels the running download (if any).
    /// </summary>
    public void CancelDownload() => _downloadCancellation?.Cancel();

    private Task _downloadTask = Task.CompletedTask;

    /// <summary>
    /// Cancels the running download (if any) and waits until the downloaded data is persisted.
    /// </summary>
    public async Task StopDownloadAsync()
    {
        CancelDownload();
        await _downloadTask;
    }

    /// <summary>
    /// Download button click handler.
    /// </summary>
    private async void Download_OnClick(object sender, RoutedEventArgs e)
    {
        if (!CanDownload)
            return;

        _downloadTask = DownloadAsync();
        await _downloadTask;
        await RefreshSummaryAsync();
    }

    /// <summary>
    /// Downloads the missing history of the selected coin and of the auxiliary coin (if any); never throws.
    /// </summary>
    private async Task DownloadAsync()
    {
        var target = _workspace.Target;
        var client = _workspace.GetClient(target.Exchange);

        if (client == null)
            return;

        var from = _workspace.GetHistoryStart(target.Granularity, DateTime.UtcNow);
        using var cancellation = new CancellationTokenSource();
        _downloadCancellation = cancellation;
        IsDownloading = true;
        ProgressText = $"Downloading {target} since {from:yyyy-MM-dd HH:mm} UTC…";
        string[] symbols = target.HasAuxiliary ? [target.Symbol, target.AuxiliarySymbol] : [target.Symbol];

        try
        {
            var success = true;

            foreach (var symbol in symbols)
            {
                success &= await _workspace.History.UpdateAsync(client, target.ExchangeName, symbol,
                    target.Granularity, from, (_, begin, end, bytes) => Dispatcher.BeginInvoke(() =>
                    {
                        if (!cancellation.IsCancellationRequested)
                            ProgressText = $"Downloading {symbol} · {target.Granularity.Name} · {target.Exchange}: cached range " +
                                           $"{begin:yyyy-MM-dd HH:mm} – {end:yyyy-MM-dd HH:mm} UTC; " +
                                           $"{bytes / KLine.SizeInBytes:N0} candles ({bytes / BytesInMegabyte:F1} MB) downloaded…";
                    }), cancellation.Token);
            }

            ProgressText = success ? $"{target}: the history is up to date."
                : $"{target}: some requests to the exchange failed; the data downloaded so far is kept. Try again later.";
        }
        catch (OperationCanceledException)
        {
            ProgressText = $"{target}: download cancelled; the data downloaded so far is kept.";
        }
        catch (Exception exception)
        {
            ProgressText = $"{target}: download failed: {exception.Message}";
        }
        finally
        {
            _downloadCancellation = null;
            IsDownloading = false;
        }
    }

    /// <summary>
    /// Cancel button click handler.
    /// </summary>
    private void Cancel_OnClick(object sender, RoutedEventArgs e) => CancelDownload();

    #endregion

    #region Cache summary

    private bool _hasChartData;

    /// <summary>"True" if the chart has data to display.</summary>
    public bool HasChartData
    {
        get => _hasChartData;
        private set => SetField(ref _hasChartData, value);
    }

    /// <summary>
    /// Displays the given candles on the chart.
    /// </summary>
    private void ShowOnChart(KLine[] candles, TimeGranularity granularity)
    {
        HasChartData = candles is { Length: > 0 };
        Chart.UpdatePlots(HasChartData ?
            new ChartData(candles, [], [], 0, granularity.Span.TotalDays * VisibleChartCandles) { EndsWithNewest = true } : null);
    }

    private string _summaryText;

    /// <summary>Summary of the cached data.</summary>
    public string SummaryText
    {
        get => _summaryText;
        private set => SetField(ref _summaryText, value);
    }

    /// <summary>
    /// Refreshes the summary after a short delay (to coalesce bursts of changes).
    /// </summary>
    private void ScheduleSummaryRefresh()
    {
        _summaryTimer.Stop();
        _summaryTimer.Start();
    }

    /// <summary>
    /// Updates the summary of the cached data and the chart.
    /// </summary>
    private async Task RefreshSummaryAsync()
    {
        var version = ++_summaryVersion;
        var target = _workspace?.Target;

        if (target is not { IsValid: true })
        {
            SummaryText = "";
            ShowOnChart(null, default);
            return;
        }

        SummaryText = "Reading the cache…";
        var extractor = _workspace.CreateExtractor();
        var options = _workspace.CreateDatasetOptions();
        var now = DateTime.UtcNow;
        var from = _workspace.GetHistoryStart(target.Granularity, now);

        try
        {
            var (summary, auxiliarySummary, rangeCount, counts, chartCandles) = await Task.Run(() =>
            {
                var history = _workspace.History;
                var all = history.Describe(target.ExchangeName, target.Symbol, target.Granularity);
                var auxiliaryAll = target.HasAuxiliary
                    ? history.Describe(target.ExchangeName, target.AuxiliarySymbol, target.Granularity)
                    : null;
                var (range, auxiliaryRange) = _workspace.GetClosedCandles(target, from, DateTime.MaxValue, now);
                var datasetCounts = DatasetBuilder.Survey(range, extractor, options, auxiliaryRange);
                var chart = range.Where(x => !x.IsInvalid()).TakeLast(MaxChartCandles).ToArray();
                return (all, auxiliaryAll, range.Count, datasetCounts, chart);
            });

            if (version != _summaryVersion)
                return;

            if (summary.IsEmpty)
            {
                SummaryText = $"Nothing is cached for {target} yet. Press \"Download / Update\" to fetch the history.";
                ShowOnChart(null, default);
                return;
            }

            var windows = counts.Samples + counts.Skipped;
            var split = counts.IsSplittable
                ? $"train {counts.Train:N0} / validation {counts.Validation:N0} / test {counts.Test:N0} ({counts.Embargoed:N0} dropped by the embargo)"
                : "not enough for a train / validation / test split";

            static string Describe(string symbol, HistorySummary s) => s.IsEmpty ? $"{symbol}: nothing cached"
                : $"{symbol}: {s.Begin:yyyy-MM-dd HH:mm} – {s.End:yyyy-MM-dd HH:mm} UTC, " +
                  $"{s.CandleCount:N0} candles ({s.InvalidCount:N0} gaps), {s.SizeInBytes / BytesInMegabyte:F1} MB";

            var auxiliaryText = auxiliarySummary == null ? ""
                : $"\nAuxiliary {Describe(target.AuxiliarySymbol, auxiliarySummary)}" +
                  (auxiliarySummary.IsEmpty ? ". Press \"Download / Update\" to fetch it." : ".");

            SummaryText = $"{Describe(target.Symbol, summary)} ({target.Granularity.Name}, {target.Exchange}).{auxiliaryText}\n" +
                          $"Selected range: {rangeCount:N0} closed candles → {counts.Samples:N0} usable samples at depth {options.Depth}" +
                          (target.HasAuxiliary ? " valid for both coins" : "") + " " +
                          $"({(windows > 0 ? (double)counts.Samples / windows : 0):P1} of the windows) → {split}.";

            ShowOnChart(chartCandles, target.Granularity);
        }
        catch (Exception exception)
        {
            if (version == _summaryVersion)
                SummaryText = $"Failed to read the cache: {exception.Message}";
        }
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
