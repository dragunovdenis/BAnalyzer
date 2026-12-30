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

using System.IO;
using BAnalyzer.DataStructures;
using BAnalyzer.Utils;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.Prediction.Search;
using RnnPredictor.DataStructures;

namespace RnnPredictor.Controllers;

/// <summary>
/// State shared by all the parts of the application: exchanges, the selected prediction target,
/// the history and model stores, the active model and the settings.
/// </summary>
public sealed class PredictorWorkspace : ObservableObject, IDisposable
{
    /// <summary>Maximal length of the history (in candles).</summary>
    public const int MaxHistoryCandles = 1_000_000;

    /// <summary>Minimal length of the history (in candles).</summary>
    public const int MinHistoryCandles = 1_000;

    /// <summary>Look-back (in candles) of the relative-volume feature.</summary>
    public const int VolumeLookback = 20;

    /// <summary>The earliest history start; no supported exchange has data before it.</summary>
    public static readonly DateTime EarliestHistoryStart = new(2017, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly Dictionary<ExchangeId, IReadOnlyList<string>> _symbolsPerExchange = new();
    private IMultiExchange _exchanges;
    private int _selectionChangeSuppression;

    /// <summary>Root folder of the data of the application.</summary>
    public string DataFolder { get; }

    /// <summary>Path to the settings file.</summary>
    public string SettingsFilePath { get; }

    /// <summary>Folder of the saved models.</summary>
    public string ModelsFolder { get; }

    /// <summary>Folder of the live prediction journals.</summary>
    public string JournalsFolder { get; }

    /// <summary>Settings.</summary>
    public RnnPredictorSettings Settings { get; }

    /// <summary>What the user should know about settings that could not be read; "null" otherwise.</summary>
    public string SettingsWarning { get; }

    /// <summary>History cache.</summary>
    public HistoryStore History { get; }

    /// <summary>Model store.</summary>
    public PredictorModelStore Models { get; }

    /// <summary>Store of the hyper-parameter searches.</summary>
    public SearchStore Searches { get; }

    /// <summary>
    /// Constructor.
    /// </summary>
    public PredictorWorkspace(string dataFolder)
    {
        DataFolder = dataFolder;
        SettingsFilePath = Path.Combine(dataFolder, "rnn-predictor-settings.xml");
        ModelsFolder = Path.Combine(dataFolder, "Models");
        JournalsFolder = Path.Combine(dataFolder, "Journals");
        Settings = RnnPredictorSettings.Load(SettingsFilePath, out var settingsWarning);
        SettingsWarning = settingsWarning;
        History = new HistoryStore(Path.Combine(dataFolder, "Cache"));
        Models = new PredictorModelStore(ModelsFolder);
        Searches = new SearchStore(Path.Combine(dataFolder, "Searches"));
        _selectedExchange = Settings.Exchange;
        _selectedSymbol = Settings.Symbol;
        _selectedAuxiliary = Settings.AuxiliarySymbol;
    }

    #region Connection

    private bool _isConnecting;

    /// <summary>"True" while connecting to the exchanges.</summary>
    public bool IsConnecting
    {
        get => _isConnecting;
        private set => SetField(ref _isConnecting, value);
    }

    private bool _isConnected;

    /// <summary>"True" if at least one of the exchanges is available.</summary>
    public bool IsConnected
    {
        get => _isConnected;
        private set => SetField(ref _isConnected, value);
    }

    private string _connectionError;

    /// <summary>Description of the last connection failure (possibly, of a single exchange) or "null".</summary>
    public string ConnectionError
    {
        get => _connectionError;
        private set => SetField(ref _connectionError, value);
    }

    /// <summary>
    /// Exchanges that could not be reached with the corresponding error messages.
    /// </summary>
    private readonly Dictionary<ExchangeId, string> _unavailableExchanges = new();

    /// <summary>
    /// Updates <see cref="ConnectionError"/> according to the availability of the exchanges.
    /// </summary>
    private void UpdateConnectionError() => ConnectionError = _unavailableExchanges.Count == 0 ? null :
        string.Join(" ", _unavailableExchanges.Select(x => $"{x.Key} is not available: {x.Value}"));

    /// <summary>
    /// Connects to the exchanges (retrieves symbols and granularities) and restores the selection.
    /// If some of the exchanges are not available, the other ones can be used;
    /// calling the method again retries only the unavailable ones.
    /// </summary>
    public async Task ConnectAsync()
    {
        if (IsConnecting || IsConnected && ConnectionError == null)
            return;

        IsConnecting = true;
        ConnectionError = null;

        try
        {
            if (IsConnected)
            {
                await RetryUnavailableExchangesAsync();
                return;
            }

            _exchanges = await Task.Run(() => new MultiExchange());

            foreach (var (exchange, error) in _exchanges.Failures)
                _unavailableExchanges[exchange] = error;

            Granularities = _exchanges.Granularities.Where(x => !x.IsMonth).ToArray();
            IsConnected = true;

            await SelectAsync(new PredictionTarget(Settings.Exchange, Settings.Symbol,
                Granularities.FirstOrDefault(x => x.Seconds == Settings.GranularitySeconds), Settings.AuxiliarySymbol));

            UpdateConnectionError();
        }
        catch (Exception e)
        {
            ConnectionError = $"Could not reach the exchanges: {(e is AggregateException a ? a.Flatten().InnerException : e)?.Message}";
        }
        finally
        {
            IsConnecting = false;
        }
    }

    /// <summary>
    /// Tries to reach the unavailable exchanges again.
    /// </summary>
    private async Task RetryUnavailableExchangesAsync()
    {
        var selectedWasUnavailable = _unavailableExchanges.ContainsKey(SelectedExchange);

        foreach (var exchange in _unavailableExchanges.Keys.ToArray())
            await LoadSymbolsAsync(exchange);

        // The actual symbols of the selected exchange have to replace the provisional ones.
        if (selectedWasUnavailable && !_unavailableExchanges.ContainsKey(SelectedExchange))
            await OnExchangeChangedAsync();

        UpdateConnectionError();
    }

    /// <summary>
    /// Returns symbols of the given exchange or "null" if the exchange is not available.
    /// </summary>
    private async Task<IReadOnlyList<string>> LoadSymbolsAsync(ExchangeId exchange)
    {
        if (_symbolsPerExchange.TryGetValue(exchange, out var symbols))
            return symbols;

        try
        {
            symbols = (await _exchanges[exchange].GetSymbolsAsync()).Where(x => x.EndsWith("USDT")).Order().ToArray();
            _symbolsPerExchange[exchange] = symbols;
            _unavailableExchanges.Remove(exchange);
            return symbols;
        }
        catch (Exception e)
        {
            _unavailableExchanges[exchange] = e.Message;
            return null;
        }
    }

    /// <summary>
    /// Returns the client of the given exchange or "null" if not connected.
    /// </summary>
    public IClientCached GetClient(ExchangeId exchange) => _exchanges?[exchange];

    #endregion

    #region Selection

    /// <summary>Supported exchanges.</summary>
    public IReadOnlyList<ExchangeId> Exchanges { get; } = [ExchangeId.Binance, ExchangeId.ByBit];

    private IReadOnlyList<TimeGranularity> _granularities = [];

    /// <summary>Granularities offered for selection.</summary>
    public IReadOnlyList<TimeGranularity> Granularities
    {
        get => _granularities;
        private set => SetField(ref _granularities, value);
    }

    private IReadOnlyList<string> _symbols = [];

    /// <summary>Symbols of the selected exchange.</summary>
    public IReadOnlyList<string> Symbols
    {
        get => _symbols;
        private set
        {
            if (SetField(ref _symbols, value))
                AuxiliaryChoices = [NoAuxiliary, .. value];
        }
    }

    /// <summary>The choice meaning "no auxiliary coin".</summary>
    public const string NoAuxiliary = "(none)";

    private IReadOnlyList<string> _auxiliaryChoices = [NoAuxiliary];

    /// <summary>Choices of the auxiliary coin: <see cref="NoAuxiliary"/> and the symbols of the selected exchange.</summary>
    public IReadOnlyList<string> AuxiliaryChoices
    {
        get => _auxiliaryChoices;
        private set => SetField(ref _auxiliaryChoices, value);
    }

    private string _selectedAuxiliary;

    /// <summary>Selected auxiliary coin or <see cref="NoAuxiliary"/>; it is never the selected symbol.</summary>
    public string SelectedAuxiliary
    {
        get => _selectedAuxiliary ?? NoAuxiliary;
        set
        {
            var symbol = string.IsNullOrWhiteSpace(value) || value == NoAuxiliary || value == SelectedSymbol ? null : value;

            if (_selectedAuxiliary == symbol)
            {
                // Keeps the combo-box in sync if the choice has been rejected.
                OnPropertyChanged();
                return;
            }

            _selectedAuxiliary = symbol;
            OnPropertyChanged();
            RaiseSelectionChanged();
        }
    }

    private ExchangeId _selectedExchange;

    /// <summary>Selected exchange.</summary>
    public ExchangeId SelectedExchange
    {
        get => _selectedExchange;
        set
        {
            if (value == ExchangeId.None || !SetField(ref _selectedExchange, value))
                return;

            _ = OnExchangeChangedAsync();
        }
    }

    /// <summary>
    /// Updates the symbols of the newly selected exchange and notifies about the selection change.
    /// </summary>
    private async Task OnExchangeChangedAsync()
    {
        _selectionChangeSuppression++;

        try
        {
            await RefreshSymbolsAsync();
        }
        finally
        {
            _selectionChangeSuppression--;
        }

        RaiseSelectionChanged();
    }

    private string _selectedSymbol;

    /// <summary>Selected symbol.</summary>
    public string SelectedSymbol
    {
        get => _selectedSymbol;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || !SetField(ref _selectedSymbol, value))
                return;

            if (_selectedAuxiliary == value)
            {
                _selectedAuxiliary = null;
                OnPropertyChanged(nameof(SelectedAuxiliary));
            }

            RaiseSelectionChanged();
        }
    }

    private TimeGranularity _selectedGranularity = TimeGranularity.Invalid;

    /// <summary>Selected granularity.</summary>
    public TimeGranularity SelectedGranularity
    {
        get => _selectedGranularity;
        set
        {
            if (!value.IsValid || !SetField(ref _selectedGranularity, value))
                return;

            RaiseSelectionChanged();
        }
    }

    /// <summary>The selected exchange, symbol, granularity and auxiliary coin.</summary>
    public PredictionTarget Target => new(SelectedExchange, SelectedSymbol, SelectedGranularity, _selectedAuxiliary);

    /// <summary>
    /// Raised when the selected target changes.
    /// </summary>
    public event EventHandler SelectionChanged;

    private void RaiseSelectionChanged()
    {
        if (_selectionChangeSuppression > 0)
            return;

        Settings.Exchange = SelectedExchange;
        Settings.Symbol = SelectedSymbol;
        Settings.AuxiliarySymbol = _selectedAuxiliary;

        if (SelectedGranularity.IsValid)
            Settings.GranularitySeconds = SelectedGranularity.Seconds;

        OnPropertyChanged(nameof(Target));
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Selects the given target (as far as it is supported).
    /// </summary>
    public async Task SelectAsync(PredictionTarget target)
    {
        _selectionChangeSuppression++;

        try
        {
            if (target.Exchange != ExchangeId.None)
                SetField(ref _selectedExchange, target.Exchange, nameof(SelectedExchange));

            await RefreshSymbolsAsync();
            SelectedSymbol = target.Symbol;

            var granularity = Granularities.FirstOrDefault(x => x.Seconds == target.Granularity.Seconds);
            SelectedGranularity = granularity.IsValid ? granularity : Granularities.FirstOrDefault();
            SelectedAuxiliary = target.AuxiliarySymbol != null && Symbols.Contains(target.AuxiliarySymbol)
                ? target.AuxiliarySymbol : NoAuxiliary;
        }
        finally
        {
            _selectionChangeSuppression--;
        }

        RaiseSelectionChanged();
    }

    /// <summary>
    /// Updates the symbol list according to the selected exchange.
    /// </summary>
    private async Task RefreshSymbolsAsync()
    {
        if (_exchanges == null)
            return;

        var exchange = SelectedExchange;

        // While the exchange is not available the symbols of the other ones are offered together with
        // the currently selected ones, so that the selection does not get lost.
        var symbols = await LoadSymbolsAsync(exchange) ??
            _exchanges.Symbols.Concat(new[] { SelectedSymbol, _selectedAuxiliary }.Where(x => !string.IsNullOrEmpty(x)))
                .Distinct().Order().ToArray();

        if (!IsConnecting)
            UpdateConnectionError();

        if (exchange != SelectedExchange)
            return;

        var symbol = SelectedSymbol;
        var auxiliary = _selectedAuxiliary;
        Symbols = symbols;

        // The auxiliary coin is restored (or dropped if the exchange does not list it).
        _selectedAuxiliary = auxiliary != null && symbols.Contains(auxiliary) ? auxiliary : null;
        OnPropertyChanged(nameof(SelectedAuxiliary));

        // Changing the item source of a combo-box can reset its selection; restore it.
        if (symbol != null && symbols.Contains(symbol))
        {
            _selectedSymbol = null;
            SelectedSymbol = symbol;
        }
        else if (symbols.Count > 0)
            SelectedSymbol = symbols.Contains("BTCUSDT") ? "BTCUSDT" : symbols[0];
    }

    #endregion

    #region History

    /// <summary>
    /// Returns the number of candles of the given granularity between the given moments.
    /// </summary>
    private static long CandlesBetween(DateTime from, DateTime to, TimeGranularity granularity) =>
        Math.Max(0, (to - from).Ticks / granularity.Span.Ticks);

    /// <summary>
    /// Returns the start of the history (according to the settings) of the given granularity.
    /// The history is never longer than <see cref="MaxHistoryCandles"/>.
    /// </summary>
    public DateTime GetHistoryStart(TimeGranularity granularity, DateTime nowUtc)
    {
        // Aligned to the candle grid, so that the start is a candle open time.
        nowUtc = new DateTime(nowUtc.Ticks - nowUtc.Ticks % granularity.Span.Ticks, DateTimeKind.Utc);
        var maxCandles = Math.Min(MaxHistoryCandles, CandlesBetween(EarliestHistoryStart, nowUtc, granularity));
        var candles = Settings.UseSinceDate
            ? CandlesBetween(Settings.SinceDate, nowUtc, granularity)
            : Settings.HistoryCandles;

        return nowUtc - granularity.Span * Math.Min(candles, maxCandles);
    }

    /// <summary>
    /// Returns the expected number of candles in the history of the given granularity
    /// (ignoring the listing time of the symbol).
    /// </summary>
    public int GetExpectedHistoryCandles(TimeGranularity granularity, DateTime nowUtc) =>
        (int)CandlesBetween(GetHistoryStart(granularity, nowUtc), nowUtc, granularity);

    /// <summary>
    /// Returns the cached candles of the given target (and of its auxiliary coin, "null" if there is none) that are
    /// closed as of <paramref name="now"/> and whose open times belong to [<paramref name="from"/>, <paramref name="to"/>).
    /// </summary>
    public (IReadOnlyList<KLine> Candles, IReadOnlyList<KLine> AuxiliaryCandles) GetClosedCandles(PredictionTarget target,
        DateTime from, DateTime to, DateTime now)
    {
        var candles = History.GetClosedKLines(target.ExchangeName, target.Symbol, target.Granularity, from, to, now);
        var auxiliaryCandles = target.HasAuxiliary
            ? History.GetClosedKLines(target.ExchangeName, target.AuxiliarySymbol, target.Granularity, from, to, now)
            : null;

        return (candles, auxiliaryCandles);
    }

    /// <summary>
    /// Returns the features (according to the settings) that are available for the given target:
    /// taker imbalance needs Binance data, calendar features make sense only for intraday granularities.
    /// </summary>
    public FeatureSet GetEffectiveFeatureSet(PredictionTarget target)
    {
        var set = (Settings.FeatureSet | FeatureSet.Core) & ~FeatureSet.Auxiliary;

        if (target.HasAuxiliary)
            set |= FeatureSet.Auxiliary;

        if (!IsTakerImbalanceAvailable(target))
            set &= ~FeatureSet.TakerImbalance;

        if (!IsCalendarAvailable(target))
            set &= ~FeatureSet.Calendar;

        return set;
    }

    /// <summary>"True" if the taker-imbalance feature is available for the given target.</summary>
    public static bool IsTakerImbalanceAvailable(PredictionTarget target) => target.Exchange == ExchangeId.Binance;

    /// <summary>"True" if the calendar features are available for the given target.</summary>
    public static bool IsCalendarAvailable(PredictionTarget target) =>
        target.Granularity.IsValid && target.Granularity.Span < TimeSpan.FromDays(1);

    /// <summary>
    /// Feature extractor for the given target according to the settings.
    /// </summary>
    public FeatureExtractor CreateExtractor(PredictionTarget target) => new(GetEffectiveFeatureSet(target), VolumeLookback);

    /// <summary>
    /// Feature extractor for the selected target according to the settings.
    /// </summary>
    public FeatureExtractor CreateExtractor() => CreateExtractor(Target);

    /// <summary>
    /// Dataset options according to the settings.
    /// </summary>
    public DatasetOptions CreateDatasetOptions() =>
        new(Settings.Depth, Settings.TieThreshold, Settings.TrainFraction, Settings.ValidationFraction);

    /// <summary>
    /// Raised when the settings affecting the dataset (depth, features, split, history range) change.
    /// </summary>
    public event EventHandler DatasetSettingsChanged;

    /// <summary>
    /// Raises <see cref="DatasetSettingsChanged"/>.
    /// </summary>
    public void NotifyDatasetSettingsChanged() => DatasetSettingsChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Raised when candles may have been downloaded for a training or a search.
    /// </summary>
    public event EventHandler HistoryChanged;

    /// <summary>
    /// Runs the given download for a training or a search in the background and raises <see cref="HistoryChanged"/>
    /// when it has ended in whatever way.
    /// </summary>
    public async Task<T> DownloadAsync<T>(Func<Task<T>> download)
    {
        try
        {
            return await Task.Run(download);
        }
        finally
        {
            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    #endregion

    private bool _isComputing;

    /// <summary>"True" while a training or a hyper-parameter search is running (only one of them can run at a time).</summary>
    public bool IsComputing
    {
        get => _isComputing;
        set => SetField(ref _isComputing, value);
    }

    #region Models

    private ActiveModel _activeModel;

    /// <summary>The model the application currently works with (or "null").</summary>
    public ActiveModel ActiveModel
    {
        get => _activeModel;
        set => SetField(ref _activeModel, value);
    }

    /// <summary>
    /// Raised when the content of the model store changes.
    /// </summary>
    public event EventHandler ModelsChanged;

    /// <summary>
    /// Raises <see cref="ModelsChanged"/>.
    /// </summary>
    public void NotifyModelsChanged() => ModelsChanged?.Invoke(this, EventArgs.Empty);

    #endregion

    /// <summary>
    /// Persists the settings.
    /// </summary>
    public void SaveSettings() => Settings.Save(SettingsFilePath);

    /// <inheritdoc/>
    public void Dispose() => _exchanges?.Dispose();
}
