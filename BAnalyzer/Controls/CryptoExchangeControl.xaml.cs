//Copyright (c) 2024 Denys Dragunov, dragunovdenis@gmail.com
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

using BAnalyzer.Controllers;
using BAnalyzer.DataStructures;
using BAnalyzer.Interfaces;
using BAnalyzer.Utils;
using BAnalyzerCore;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Utils;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Threading;
using BAnalyzerCore.Clients;
using BAnalyzerCore.Ollama;

namespace BAnalyzer.Controls;

/// <summary>
/// Interaction logic for ExchangeChartControl.xaml
/// </summary>
public partial class CryptoExchangeControl : IDisposable, ISynchronizableExchangeControl
{
    private readonly IMultiExchange _client = null;

    private readonly DispatcherTimer _updateTimer;

    private readonly ObservableCollection<string> _symbols = null!;

    /// <summary>
    /// Collection of available symbols
    /// </summary>
    public ObservableCollection<string> Symbols
    {
        get => _symbols;
        private init => SetField(ref _symbols, value);
    }

    /// <summary>
    /// The selected exchange descriptor.
    /// </summary>
    public string ExchangeDescriptor
    {
        get => _settings.ExchangeDescriptor;
        set => _settings.ExchangeDescriptor = value;
    }

    /// <summary>
    /// Currently selected time interval.
    /// </summary>
    public TimeGranularity TimeDiscretization
    {
        get => _settings.TimeDiscretization;
        set => _settings.TimeDiscretization = value;
    }

    private string _price = null!;

    /// <summary>
    /// Current price
    /// </summary>
    public string Price
    {
        get => _price;
        private set => SetField(ref _price, value);
    }
    
    private readonly ObservableCollection<TimeGranularity> _availableTimeIntervals = null!;

    /// <summary>
    /// Collection of available time intervals.
    /// </summary>
    public ObservableCollection<TimeGranularity> AvailableTimeIntervals
    {
        get => _availableTimeIntervals;
        private init => SetField(ref _availableTimeIntervals, value);
    }

    /// <summary>
    /// Calculates indicators of the corresponding type.
    /// </summary>
    private static async Task<int[]> CalculateIndicators(AnalysisIndicatorType type, TimeSeriesAnalyzer.Input[] input, int windowSize)
    {
        switch (type)
        {
            case AnalysisIndicatorType.None: return [];
            case AnalysisIndicatorType.Spike: return await TimeSeriesAnalyzer.DetectSpikesAsync(input, windowSize);
            case AnalysisIndicatorType.Change:
                return await TimeSeriesAnalyzer.DetectChangePointsAsync(input, windowSize);
            default: throw new InvalidOperationException("Unknown analysis type");
        }
    }

    /// <summary>
    /// Analysis settings.
    /// </summary>
    private readonly record struct AnalysisSettings(AnalysisIndicatorType AnalysisIndicator, int AnalysisWindowSize);

    /// <summary>
    /// Returns price and volume indicators calculated according to the current settings.
    /// </summary>
    private static async Task<(IList<int> PriceIndicators, IList<int> VolumeIndicators)>
        CalculateIndicatorPoints(IList<KLine> sticks, IList<double> tradeVolumeData, AnalysisSettings settings)
    {
        var analysisIndicator = settings.AnalysisIndicator;
        var analysisWindowSize = settings.AnalysisWindowSize;

        var priceDataLow = sticks.Select(x => new TimeSeriesAnalyzer.Input
            { InData = (float)x.LowPrice }).ToArray();

        var priceDataHigh = sticks.Select(x => new TimeSeriesAnalyzer.Input
            { InData = (float)x.HighPrice }).ToArray();

        var priceIndicatorsLow = await CalculateIndicators(analysisIndicator, priceDataLow, analysisWindowSize);
        var priceIndicatorsHigh = await CalculateIndicators(analysisIndicator, priceDataHigh, analysisWindowSize);
        var priceIndicators = priceIndicatorsLow.ToHashSet().Concat(priceIndicatorsHigh).ToArray();

        var volumeData = tradeVolumeData.Select(x => new TimeSeriesAnalyzer.Input { InData = (float)x }).ToArray();
        var volumeIndicators = await CalculateIndicators(analysisIndicator, volumeData, analysisWindowSize);

        return (priceIndicators, volumeIndicators);
    }

    /// <summary>
    /// A coin on an exchange; the client is "null" if the exchange is not available.
    /// </summary>
    private sealed record MarketInput(string Symbol, IClientCached Client);

    /// <summary>
    /// What the chart is to show.
    /// </summary>
    private sealed record ChartInput(TimeFrame TimeFrame, MarketInput Market, AnalysisSettings Analysis,
        OutlookInput Outlooks);

    /// <summary>
    /// The outlooks that are to be marked on the chart; "null" stands for none.
    /// </summary>
    private sealed record OutlookInput(VerdictJournal Journal, TimeSpan Horizon);

    /// <summary>
    /// What is shown on the chart.
    /// </summary>
    private sealed record ChartContent(ChartData Data, IReadOnlyList<ChartAnnotation> Annotations);

    /// <summary>
    /// Retrieves the sticks-and-price data for the given time interval.
    /// </summary>
    private static async Task<ChartContent> RetrieveSticks(ChartInput input, bool isFundamental,
        CancellationToken token)
    {
        var timeFrame = input.TimeFrame;
        var (symbol, client) = input.Market;

        if (!timeFrame.Discretization.IsValid || symbol is null or "" || client == null ||
            token.IsCancellationRequested)
            return null;

        var frameExtension = 0.25 * timeFrame.Duration;
        var (sticks, success) = await client.GetKLinesAsync(symbol,
            timeFrame.Discretization, timeFrame.Begin.Subtract(frameExtension),
            timeFrame.End.Add(frameExtension), isFundamental);

        if (!success || token.IsCancellationRequested)
            return null;

        if (sticks.IsNullOrEmpty())
            return new ChartContent(ChartData.CreateInvalid, []);

        var (priceIndicators, volumeIndicators) =
            await CalculateIndicatorPoints(sticks, ChartData.ToTradeVolumes(sticks), input.Analysis);

        IReadOnlyList<ChartAnnotation> marks = input.Outlooks is { } outlooks
            ? OutlookMarks.Create(outlooks.Journal.Records, symbol, outlooks.Horizon, sticks,
                timeFrame.Discretization, DateTime.UtcNow)
            : [];

        return new ChartContent(new ChartData(sticks, priceIndicators,
            volumeIndicators, timeFrame.Duration.TotalDays), marks);
    }

    /// <summary>
    /// Retrieves the current price of the given symbol.
    /// </summary>
    private static async Task<IPriceData> RetrievePrice(MarketInput input) =>
        input.Client == null ? null : await input.Client.GetPriceAsync(input.Symbol, 500);

    /// <summary>
    /// Retrieves order data for the given symbol.
    /// </summary>
    private static async Task<IOrderBook> RetrieveOrderBook(MarketInput input) =>
        input.Symbol is null or "" || input.Client == null ? null : await input.Client.GetOrderBookAsync(input.Symbol);

    /// <summary>
    /// Visualizes the given sticks-and-price data. Must be called in UI thread.
    /// </summary>
    private void VisualizeSticks(ChartContent content)
    {
        var chartData = content.Data;
        Chart.UpdatePlots(chartData.IsValid ? chartData : null, content.Annotations);

        if (!chartData.IsValid) // reset time frame
            Chart.TimeFrameEndLocalTime = double.PositiveInfinity;
    }

    /// <summary>
    /// Visualizes the given <paramref name="price"/>
    /// </summary>
    private void VisualizePrice(double price) =>
        Price = double.IsNaN(price) ? "N/A" : $"Value: {DataFormatter.FormatPrice(price)} USDT";

    /// <summary>
    /// Updates order book control with the given content.
    /// </summary>
    private void VisualizeOrders(IOrderBook orderBook) => Orders.Update(orderBook);

    private readonly LatestUpdater<ChartInput, ChartContent> _chartUpdater;
    private readonly LatestUpdater<MarketInput, IPriceData> _priceUpdater;
    private readonly LatestUpdater<MarketInput, IOrderBook> _orderUpdater;

    /// <summary>
    /// The market the chart, the price and the orders are shown of.
    /// </summary>
    private MarketInput Market => new(ExchangeDescriptor, _client[Settings.ExchangeId]);

    /// <summary>
    /// Updates chart.
    /// </summary>
    private Task UpdateChartAsync(bool force) => _chartUpdater.UpdateAsync(new ChartInput(
        new TimeFrame(TimeDiscretization, Settings.StickRange,
            DateTimeUtils.LocalToUtcOad(Chart.TimeFrameEndLocalTime)),
        Market, new AnalysisSettings(Settings.CurrentAnalysisIndicator, Settings.MainAnalysisWindow),
        Settings.OutlookHorizon > TimeSpan.Zero
            ? new OutlookInput(VerdictJournalController.Journal, Settings.OutlookHorizon)
            : null), force);

    /// <summary>
    /// Updates orders.
    /// </summary>
    private Task UpdateOrdersAsync() => OrdersTab.IsSelected ? _orderUpdater.UpdateAsync(Market) : Task.CompletedTask;

    private readonly ExchangeSettings _settings;

    /// <inheritdoc/>
    public ISynchronizableChart SyncChart => Chart;

    /// <inheritdoc/>
    IExchangeSettings ISynchronizableExchangeControl.Settings => _settings;

    /// <summary>
    /// Settings.
    /// </summary>
    public ExchangeSettings Settings
    {
        get => _settings;

        private init 
        {
            if (_settings != value)
            {
                if (_settings !=  null)
                    _settings.PropertyChanged -= Settings_PropertyChanged;

                _settings = value;

                if (_settings != null)
                    _settings.PropertyChanged += Settings_PropertyChanged;
            }
        }
    }

    /// <summary>
    /// Handles property changed events of the settings.
    /// </summary>
    private async void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e) =>
        await UpdateChartAsync(force: false);

    private ObservableCollection<ExchangeId> _exchanges;

    /// <summary>
    /// IDs of available exchanges.
    /// </summary>
    public ObservableCollection<ExchangeId> Exchanges
    {
        get => _exchanges;
        private set => SetField(ref _exchanges, value);
    }

    /// <summary>
    /// Constructor.
    /// </summary>
    public CryptoExchangeControl(IMultiExchange client, ExchangeSettings settings,
        IChartSynchronizationController syncController)
    {
        _chartUpdater = new(RetrieveSticks, VisualizeSticks, x => x.Market, () => Chart.UpdatePlots(null));
        _priceUpdater = new((x, _, _) => RetrievePrice(x), x => VisualizePrice(x.Price), x => x,
            () => VisualizePrice(double.NaN));
        _orderUpdater = new((x, _, _) => RetrieveOrderBook(x), VisualizeOrders, x => x, () => VisualizeOrders(null));
        Settings = settings;
        _client = client;
        AvailableTimeIntervals = new ObservableCollection<TimeGranularity>(client.Granularities);
        Exchanges = new ObservableCollection<ExchangeId>(client.Exchanges);
        // The selected symbol might be absent if one of the exchanges is not available at the moment.
        Symbols = new ObservableCollection<string>(settings.ExchangeDescriptor is null or "" ? client.Symbols :
            client.Symbols.Union([settings.ExchangeDescriptor]));

        InitializeComponent();

        syncController?.Register(this);

        Chart.PropertyChanged += Chart_PropertyChanged;

        _updateTimer = new DispatcherTimer()
        {
            Interval = TimeSpan.FromSeconds(1.0)
        };

        _updateTimer.Tick += TimerTickEventHandler;
        _updateTimer.Start();
    }

    /// <summary>
    /// Handles "tick" event of the timer.
    /// </summary>
    private async void TimerTickEventHandler(object sender, EventArgs e)
    {
        await UpdateChartAsync(force: true);
        await _priceUpdater.UpdateAsync(Market);
        await UpdateOrdersAsync();
    }

    /// <summary>
    /// Handles changes of the chart properties.
    /// </summary>
    private async void Chart_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (sender is ExchangeChartControl && e.PropertyName == nameof(ExchangeChartControl.TimeFrameEndLocalTime))
            await UpdateChartAsync(force: false);
    }

    /// <summary>
    /// Disposes resources.
    /// </summary>
    public void Dispose() { _updateTimer.Stop(); }

    /// <summary>
    /// Handles selection-changed event for tabs.
    /// </summary>
    private async void TabControl_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // The selection changes of the combo-boxes on the tabs arrive here as well; some of them do
        // so while the control is still being loaded, when the "Orders" tab does not exist yet.
        if (e.OriginalSource == sender && OrdersTab.IsSelected)
            await UpdateOrdersAsync();
    }
}