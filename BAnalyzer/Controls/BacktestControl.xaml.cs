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
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using BAnalyzer.DataStructures;
using BAnalyzer.Utils;
using BAnalyzerCore.Backtest;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.TradeSim;
using ScottPlot;
using Color = ScottPlot.Color;
using Colors = ScottPlot.Colors;

namespace BAnalyzer.Controls;

/// <summary>
/// Interaction logic for BacktestControl.xaml
/// </summary>
public partial class BacktestControl : INotifyPropertyChanged
{
    /// <summary>
    /// A row of the results grid.
    /// </summary>
    public sealed record ResultRow(string Strategy, string Return, string Sharpe, string Trades, string InMarket,
        string Rising, string Flat, string Falling, string ToolTip);

    /// <summary>
    /// An item of the list of networks; the item without a network stands for "none".
    /// </summary>
    public sealed record ModelItem(PredictorModelEntry Entry, string Label)
    {
        /// <inheritdoc/>
        public override string ToString() => Label;
    }

    /// <summary>
    /// The format of the dates of the period.
    /// </summary>
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>
    /// Shown instead of a figure that can't be calculated.
    /// </summary>
    private const string NoFigure = "–";

    /// <summary>
    /// The length of the period tested by default.
    /// </summary>
    private const int DefaultPeriodYears = 2;

    /// <summary>
    /// The smallest candles offered: finer ones mean a very long history to download.
    /// </summary>
    private const int MinGranularitySeconds = 15 * 60;

    /// <summary>
    /// The largest fee that can be entered, in percent.
    /// </summary>
    private const decimal MaxFeePercent = 10m;

    /// <summary>
    /// The folder the downloaded histories are kept in, next to the settings of the application.
    /// </summary>
    private static readonly string HistoryFolder = Path.Combine("BacktestData", "Cache");

    /// <summary>
    /// The folder RnnPredictor keeps its networks in.
    /// </summary>
    private static readonly string ModelsFolder = Path.Combine(AppContext.BaseDirectory, "RnnPredictorData", "Models");

    /// <summary>
    /// The colors of the curves of the strategies, in the order of the results (the first one is the
    /// color of the text, for the strategy the others are measured against).
    /// </summary>
    private static readonly Color[] CurveColors =
        [Colors.DodgerBlue, Colors.LimeGreen, Colors.Gold, Colors.MediumOrchid, Colors.Cyan, Colors.HotPink];

    /// <summary>
    /// The exchanges.
    /// </summary>
    private IMultiExchange _client;

    /// <summary>
    /// The preferences the entered values are remembered in.
    /// </summary>
    private BacktestSettings _settings;

    /// <summary>
    /// The storage of the downloaded histories. There is one for the whole application, so that
    /// two windows never work on the same folder with stores that do not know of each other.
    /// </summary>
    private static readonly Lazy<HistoryStore> Store = new(() => new HistoryStore(HistoryFolder));

    /// <summary>
    /// Cancels the backtest that is running ("null" if none is).
    /// </summary>
    private CancellationTokenSource _cancellation;

    /// <summary>
    /// The report that is shown ("null" if none is).
    /// </summary>
    private BacktestReport _report;

    /// <summary>
    /// Constructor.
    /// </summary>
    public BacktestControl()
    {
        InitializeComponent();

        NumericTextBoxBehavior.Attach(FeeBox, 4);
        NumericTextBoxBehavior.Attach(ThresholdBox, 2);
        EquityPlot.Plot.Axes.DateTimeTicksBottom();
        DrawEquity();
    }

    #region Bindable properties

    private IReadOnlyList<ExchangeId> _exchanges;

    /// <summary>
    /// The exchanges to choose from.
    /// </summary>
    public IReadOnlyList<ExchangeId> Exchanges
    {
        get => _exchanges;
        private set => SetField(ref _exchanges, value);
    }

    private IReadOnlyList<string> _symbols;

    /// <summary>
    /// The symbols to choose from.
    /// </summary>
    public IReadOnlyList<string> Symbols
    {
        get => _symbols;
        private set => SetField(ref _symbols, value);
    }

    private IReadOnlyList<TimeGranularity> _granularities;

    /// <summary>
    /// The sizes of the candles to choose from.
    /// </summary>
    public IReadOnlyList<TimeGranularity> Granularities
    {
        get => _granularities;
        private set => SetField(ref _granularities, value);
    }

    private ExchangeId _selectedExchange;

    /// <summary>
    /// The exchange the history is taken from.
    /// </summary>
    public ExchangeId SelectedExchange
    {
        get => _selectedExchange;
        set
        {
            if (SetField(ref _selectedExchange, value))
                RefreshModels();
        }
    }

    private string _selectedSymbol;

    /// <summary>
    /// The symbol to test.
    /// </summary>
    public string SelectedSymbol
    {
        get => _selectedSymbol;
        set
        {
            // An editable combo-box reports "null" while the user types a text that matches no symbol.
            if (value != null && SetField(ref _selectedSymbol, value))
                RefreshModels();
        }
    }

    private TimeGranularity _selectedGranularity;

    /// <summary>
    /// The size of the candles the strategies decide on.
    /// </summary>
    public TimeGranularity SelectedGranularity
    {
        get => _selectedGranularity;
        set
        {
            if (SetField(ref _selectedGranularity, value))
                RefreshModels();
        }
    }

    /// <summary>
    /// The networks of the selected market, after the item that stands for "none".
    /// </summary>
    public ObservableCollection<ModelItem> Models { get; } = new();

    private ModelItem _selectedModel;

    /// <summary>
    /// The network to test as a strategy.
    /// </summary>
    public ModelItem SelectedModel
    {
        get => _selectedModel;
        set
        {
            if (!SetField(ref _selectedModel, value))
                return;

            OnPropertyChanged(nameof(HasModel));
            OnPropertyChanged(nameof(UnseenButtonText));
        }
    }

    /// <summary>
    /// "True" if a network is selected.
    /// </summary>
    public bool HasModel => SelectedModel?.Entry != null;

    /// <summary>
    /// The text of the button that moves the beginning of the period to where the selected network can be tested from.
    /// </summary>
    public string UnseenButtonText => HasModel
        ? $"Test from {FormatDate(GetFirstUnseenDay(SelectedModel.Entry.Info))}" : string.Empty;

    /// <summary>
    /// Explanation of the list of networks.
    /// </summary>
    public string NetworkHint => "A network trained with RnnPredictor for the selected exchange, symbol and candle " +
                                 "size. It is tested only on the candles it was not trained on.";

    /// <summary>
    /// Explanation of the threshold of the network.
    /// </summary>
    public string ThresholdHint => "The network holds the coin after a candle if it gives the next one a higher " +
                                   "probability of closing above it (0.5 – 0.99).";

    private string _runButtonText = "Run";

    /// <summary>
    /// The text of the button that starts and cancels a backtest.
    /// </summary>
    public string RunButtonText
    {
        get => _runButtonText;
        private set => SetField(ref _runButtonText, value);
    }

    private string _statusText;

    /// <summary>
    /// What is going on, or what went wrong.
    /// </summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    private Brush _statusBrush;

    /// <summary>
    /// Color of <see cref="StatusText"/>.
    /// </summary>
    public Brush StatusBrush
    {
        get => _statusBrush;
        private set => SetField(ref _statusBrush, value);
    }

    private string _summaryText;

    /// <summary>
    /// The tested period.
    /// </summary>
    public string SummaryText
    {
        get => _summaryText;
        private set => SetField(ref _summaryText, value);
    }

    /// <summary>
    /// Explanation of the figures.
    /// </summary>
    public string SummaryHint => "A strategy decides after each candle and trades at its closing price, with " +
                                 "everything it has. The return, the Sharpe ratio and the full days are those of " +
                                 "the Trade Simulator. A month is rising or falling if the price changed by 10 % " +
                                 "or more in it; the columns of the months show the return and the Sharpe ratio.";

    /// <summary>
    /// The results of the strategies.
    /// </summary>
    public ObservableCollection<ResultRow> Results { get; } = new();

    #endregion

    /// <summary>
    /// Binds the control to the given exchanges and settings; must be called once.
    /// </summary>
    public void Initialize(IMultiExchange client, BacktestSettings settings)
    {
        if (_client != null)
            throw new InvalidOperationException("The control is already initialized.");

        _client = client ?? throw new ArgumentNullException(nameof(client));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        Exchanges = client.Exchanges;
        Symbols = client.Symbols;
        Granularities = client.Granularities
            .Where(x => BacktestRunner.IsSupported(x) && x.Seconds >= MinGranularitySeconds).ToArray();

        SelectedExchange = Exchanges.Contains(settings.Exchange) ? settings.Exchange : Exchanges.FirstOrDefault();
        SelectedSymbol = Symbols.Contains(settings.Symbol) ? settings.Symbol :
            Symbols.Contains(BacktestSettings.DefaultSymbol) ? BacktestSettings.DefaultSymbol :
            Symbols.FirstOrDefault();
        SelectedGranularity = Granularities.Where(x => x.Seconds == settings.GranularitySeconds)
            .DefaultIfEmpty(Granularities.LastOrDefault()).First();

        FromBox.Text = TryParseDate(settings.From, out var from)
            ? FormatDate(from) : FormatDate(DateTime.UtcNow.Date.AddYears(-DefaultPeriodYears));
        FeeBox.Text = DataFormatter.FormatAmount(settings.FeePercent, 4);
        ThresholdBox.Text = DataFormatter.FormatAmount(settings.ModelThreshold, 2);

        RefreshModels();
    }

    /// <summary>
    /// Cancels the backtest that is running (if any).
    /// </summary>
    public void Cancel() => _cancellation?.Cancel();

    #region Networks

    /// <summary>
    /// Returns the first day (UTC) that lies entirely in what the given network has not been trained on.
    /// </summary>
    private static DateTime GetFirstUnseenDay(PredictorModelInfo model)
    {
        var unseen = BacktestRunner.GetFirstUnseenTime(model);
        return unseen == unseen.Date ? unseen : unseen.Date.AddDays(1);
    }

    /// <summary>
    /// Describes the given network in the list.
    /// </summary>
    private static string DescribeModel(PredictorModelInfo model) =>
        $"{model.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} · " +
        $"depth {model.Depth}" + (model.HasAuxiliary ? $" · with {model.AuxiliarySymbol}" : string.Empty) +
        $" · unseen from {FormatDate(GetFirstUnseenDay(model))}";

    /// <summary>
    /// Fills the list of networks with those of the selected market; the selected one stays if it is among them.
    /// </summary>
    private void RefreshModels()
    {
        if (_client == null)
            return;

        var selectedPath = SelectedModel?.Entry?.FilePath;
        var items = new List<ModelItem>();

        try
        {
            if (SelectedGranularity.IsValid && !string.IsNullOrEmpty(SelectedSymbol))
                items.AddRange(BacktestRunner.FindModels(ModelsFolder, SelectedExchange.ToString(), SelectedSymbol,
                    SelectedGranularity).Select(x => new ModelItem(x, DescribeModel(x.Info))));
        }
        catch (Exception)
        {
            // A folder that can't be read is a folder without networks.
            items.Clear();
        }

        // The list is rebuilt only if it has changed: rebuilding it closes the list the user may have open.
        if (!items.Select(x => (x.Entry.FilePath, x.Label))
                .SequenceEqual(Models.Skip(1).Select(x => (x.Entry.FilePath, x.Label))) || Models.Count == 0)
        {
            Models.Clear();
            Models.Add(new ModelItem(null, items.Count > 0 ? "None" : "None (no network for this market)"));

            foreach (var item in items)
                Models.Add(item);
        }

        SelectedModel = Models.FirstOrDefault(x => x.Entry != null && x.Entry.FilePath == selectedPath) ?? Models[0];
    }

    /// <summary>
    /// Visibility change handler: a network may have been trained while the window was hidden.
    /// </summary>
    private void BacktestControl_OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
            RefreshModels();
    }

    /// <summary>
    /// Click handler of the button that moves the beginning of the period
    /// to the first day the selected network can be tested on.
    /// </summary>
    private void StartAtUnseen_OnClick(object sender, RoutedEventArgs e)
    {
        if (HasModel)
            FromBox.Text = FormatDate(GetFirstUnseenDay(SelectedModel.Entry.Info));
    }

    #endregion

    #region Running

    /// <summary>
    /// Builds the request from what is entered; returns "false" and the reason if something is not valid.
    /// </summary>
    private bool TryCreateRequest(out BacktestRequest request, out string error)
    {
        request = null;

        if (string.IsNullOrEmpty(SelectedSymbol) || !SelectedGranularity.IsValid)
        {
            error = "Select a symbol and a candle size.";
            return false;
        }

        // A text that matches no symbol leaves the symbol selected before, which is not what the box shows.
        var typed = SymbolBox.Text?.Trim();

        if (!string.Equals(typed, SelectedSymbol, StringComparison.OrdinalIgnoreCase))
        {
            error = $"\"{typed}\" is not in the list of symbols: select one of them.";
            return false;
        }

        if (!TryParseDate(FromBox.Text, out var from))
        {
            error = $"Enter the first day of the period as year-month-day, e.g. {FormatDate(DateTime.UtcNow.Date)}.";
            return false;
        }

        var to = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(ToBox.Text))
        {
            if (!TryParseDate(ToBox.Text, out var lastDay))
            {
                error = "Enter the last day of the period as year-month-day, or leave it empty.";
                return false;
            }

            to = lastDay.AddDays(1);
        }

        if (to <= from)
        {
            error = "The period ends before it begins.";
            return false;
        }

        if (NumericTextBoxBehavior.Parse(FeeBox.Text) is not { } fee || fee < 0 || fee > MaxFeePercent)
        {
            error = $"Enter the fee in percent, from 0 to {MaxFeePercent}.";
            return false;
        }

        var threshold = NumericTextBoxBehavior.Parse(ThresholdBox.Text);

        if (HasModel && threshold is not (>= 0.5m and <= 0.99m))
        {
            error = "Enter the probability the network has to exceed, from 0.5 to 0.99.";
            return false;
        }

        _settings.Exchange = SelectedExchange;
        _settings.Symbol = SelectedSymbol;
        _settings.GranularitySeconds = SelectedGranularity.Seconds;
        _settings.From = FormatDate(from);
        _settings.FeePercent = fee;
        _settings.ModelThreshold = threshold is >= 0.5m and <= 0.99m ? threshold.Value : _settings.ModelThreshold;

        request = new BacktestRequest(SelectedExchange.ToString(), SelectedSymbol, SelectedGranularity, from, to,
            new BacktestOptions((double)(fee / 100)), SelectedModel?.Entry?.FilePath,
            threshold != null ? (double)threshold.Value : BacktestRunner.DefaultModelThreshold);
        error = null;
        return true;
    }

    /// <summary>
    /// Click handler of the button that starts a backtest, or cancels the one that is running.
    /// </summary>
    private async void Run_OnClick(object sender, RoutedEventArgs e)
    {
        if (_cancellation != null)
        {
            _cancellation.Cancel();
            return;
        }

        // A network may have been trained, or deleted, since the list was filled.
        RefreshModels();

        if (!TryCreateRequest(out var request, out var error))
        {
            SetStatus("✖ " + error, Brushes.Red);
            return;
        }

        var client = _client[SelectedExchange];

        if (client == null)
        {
            SetStatus($"✖ {SelectedExchange} is not available.", Brushes.Red);
            return;
        }

        var cancellation = _cancellation = new CancellationTokenSource();
        RunButtonText = "Cancel";
        SetStatus("Starting…", null);

        try
        {
            var store = Store.Value;
            var token = cancellation.Token;

            // The messages of a backtest that is over must not replace its result.
            var progress = new Progress<string>(x =>
            {
                if (_cancellation == cancellation)
                    SetStatus(x, null);
            });

            var outcome = await Task.Run(() => BacktestRunner.RunAsync(store, client, request, DateTime.UtcNow,
                progress, token), token);

            _cancellation = null;
            Show(outcome, request);
        }
        catch (OperationCanceledException)
        {
            _cancellation = null;
            SetStatus("Cancelled.", null);
        }
        finally
        {
            _cancellation = null;
            cancellation.Dispose();
            RunButtonText = "Run";
        }
    }

    /// <summary>
    /// Shows the given outcome of the given request.
    /// </summary>
    private void Show(BacktestOutcome outcome, BacktestRequest request)
    {
        _report = outcome.Report;
        Results.Clear();

        if (_report == null)
        {
            SummaryText = null;
            SetStatus("✖ " + outcome.Problem, Brushes.Red);
            DrawEquity();
            return;
        }

        var months = _report.Months;
        int Count(MarketRegime regime) => months.GetValueOrDefault(regime);

        SummaryText = $"{request.Symbol} on {request.Exchange}, {request.Granularity.Name} candles · " +
                      $"{FormatMoment(_report.Begin)} – {FormatMoment(_report.End)} UTC · " +
                      $"{FormatCount(_report.CandleCount)} candles" +
                      (_report.GapCount > 0 ? $" ({FormatCount(_report.GapCount)} without trading)" : string.Empty) +
                      $" · {FormatCount(_report.FullDays)} full days";

        RisingColumn.Header = $"Rising months ({Count(MarketRegime.Rising)})";
        FlatColumn.Header = $"Flat months ({Count(MarketRegime.Flat)})";
        FallingColumn.Header = $"Falling months ({Count(MarketRegime.Falling)})";

        foreach (var result in _report.Strategies)
            Results.Add(CreateRow(result));

        // A strategy that was left out is what the user has to know first.
        var leftOut = _report.Strategies.FirstOrDefault(x => !x.IsAvailable);

        if (leftOut != null)
            SetStatus($"⚠ {leftOut.Name} was not tested. {leftOut.Problem}" +
                      (outcome.Warning != null ? " " + outcome.Warning : string.Empty), Brushes.OrangeRed);
        else if (outcome.Warning != null)
            SetStatus("⚠ " + outcome.Warning, Brushes.OrangeRed);
        else
            SetStatus(_report.FullDays < 2
                ? "✔ Done. The Sharpe ratio needs at least two full days."
                : "✔ Done. Past results say little about the future.", Brushes.Green);

        DrawEquity();
    }

    /// <summary>
    /// Presents the given result of a strategy.
    /// </summary>
    private static ResultRow CreateRow(StrategyResult result)
    {
        if (!result.IsAvailable)
            return new ResultRow("⚠ " + result.Name, NoFigure, NoFigure, NoFigure, NoFigure, NoFigure, NoFigure,
                NoFigure, result.Problem);

        string Regime(MarketRegime regime) => result.Regimes.TryGetValue(regime, out var figures)
            ? $"{FormatPercent(figures.TotalReturn)}  /  {FormatRatio(figures.SharpeRatio)}" : NoFigure;

        return new ResultRow(result.Name, FormatPercent(result.Total.TotalReturn),
            FormatRatio(result.Total.SharpeRatio), FormatCount(result.Trades),
            (result.TimeInMarket * 100).ToString("0", CultureInfo.InvariantCulture) + " %",
            Regime(MarketRegime.Rising), Regime(MarketRegime.Flat), Regime(MarketRegime.Falling), result.Rule);
    }

    /// <summary>
    /// Draws the value of the account of each tested strategy over time (an empty plot if there is no report).
    /// </summary>
    private void DrawEquity()
    {
        var plot = EquityPlot.Plot;
        plot.Clear();
        ScottPlotPalette.Apply(plot);
        plot.YLabel("Return, %");
        plot.XLabel("UTC");
        plot.Legend.BackgroundColor = ScottPlotPalette.BackgroundColor;
        plot.Legend.FontColor = ScottPlotPalette.ForegroundColor;

        if (_report != null)
        {
            // The account is worth what was put into it at the beginning, and is valued at the end of each
            // day. The days are those of UTC, like everything else in the report, so the axis is not converted.
            var times = new[] { _report.Begin }.Concat(_report.Days.Select(x => x.AddDays(1)))
                .Select(x => x.ToOADate()).ToArray();
            times[^1] = _report.End.ToOADate();
            var colors = new Queue<Color>(CurveColors);

            foreach (var (result, i) in _report.Strategies.Select((x, i) => (x, i)).Where(x => x.x.IsAvailable))
            {
                var values = new[] { 0.0 }.Concat(result.Equity.Select(x => 100 * (x - 1))).ToArray();
                var color = i == 0 ? ScottPlotPalette.ForegroundColor :
                    colors.Count > 0 ? colors.Dequeue() : ScottPlotPalette.ForegroundColor;
                var line = plot.Add.ScatterLine(times, values, color);
                line.LegendText = result.Name;
                line.LineWidth = i == 0 ? 2 : 1.5f;
            }

            plot.ShowLegend(Alignment.UpperLeft);
            plot.Axes.AutoScale();
        }

        EquityPlot.Refresh();
    }

    /// <summary>
    /// Shows the given message in the status line ("null" brush means the default color).
    /// </summary>
    private void SetStatus(string text, Brush brush)
    {
        StatusText = text;
        StatusBrush = brush ?? TryFindResource("ForegroundColor") as Brush ?? Brushes.Gray;
    }

    #endregion

    #region Formatting

    /// <summary>
    /// Parses a day entered as year-month-day (UTC).
    /// </summary>
    private static bool TryParseDate(string text, out DateTime date) => DateTime.TryParseExact(text?.Trim(), DateFormat,
        CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out date);

    /// <summary>
    /// Formats a day as year-month-day.
    /// </summary>
    private static string FormatDate(DateTime date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats a moment with minutes.
    /// </summary>
    private static string FormatMoment(DateTime time) =>
        time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats a count with separators of thousands.
    /// </summary>
    private static string FormatCount(int count) => count.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats the given fraction as percent with its sign; a value that is not finite gives a dash.
    /// </summary>
    private static string FormatPercent(double fraction) => double.IsFinite(fraction)
        ? (fraction * 100).ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + " %" : NoFigure;

    /// <summary>
    /// Formats the given ratio with two decimals; a value that is missing or not finite gives a dash.
    /// </summary>
    private static string FormatRatio(double? ratio) => ratio == null || !double.IsFinite(ratio.Value)
        ? NoFigure : ratio.Value.ToString("0.00", CultureInfo.InvariantCulture);

    #endregion

    #region INotifyPropertyChanged

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Raises the "property changed" event.
    /// </summary>
    protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    /// <summary>
    /// Sets the field and raises the "property changed" event if the value has changed.
    /// </summary>
    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    #endregion
}
