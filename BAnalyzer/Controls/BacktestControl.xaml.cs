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
using BAnalyzerCore.Bots;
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
/// <remarks>
/// The control knows the bots by their presets only: it shows their names, lets the editor build
/// the inputs of their parameters and hands their definitions to the backtest.
/// </remarks>
public partial class BacktestControl : INotifyPropertyChanged
{
    /// <summary>
    /// A row of the results grid.
    /// </summary>
    public sealed record ResultRow(string Bot, string Return, string Sharpe, string Tuning, string Check,
        string Trades, string InMarket, string Rising, string Flat, string Falling, string ToolTip);

    /// <summary>
    /// A bot of the list.
    /// </summary>
    /// <param name="Definition">What the bot is.</param>
    /// <param name="Name">The name of the bot, e.g. "SMA(20)".</param>
    /// <param name="Color">The color of the bot in the list and of its curve in the chart.</param>
    /// <param name="Help">The explanation of the kind of bot.</param>
    /// <param name="HasParameters">"True" if the bot has parameters to edit.</param>
    /// <param name="CanRemove">"True" if the bot can be removed from the list.</param>
    /// <param name="ColorIndex">The place of the color in the palette; <see cref="NoColor"/> for the yardstick.</param>
    public sealed record BotRow(BotDefinition Definition, string Name, Brush Color, HelpTopic Help,
        bool HasParameters, bool CanRemove, int ColorIndex);

    /// <summary>
    /// A bot on its way into the list.
    /// </summary>
    /// <param name="Definition">What the bot is.</param>
    /// <param name="ColorIndex">The place of its color in the palette, or <see cref="NoColor"/>
    /// if it has none yet.</param>
    private readonly record struct BotEntry(BotDefinition Definition, int ColorIndex);

    /// <summary>
    /// Stands for the place in the palette of a bot that has no color of the palette (yet).
    /// </summary>
    private const int NoColor = -1;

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
    /// The largest share of the period that can be set aside for checking, in percent.
    /// </summary>
    private const int MaxCheckPercent = (int)(BacktestOptions.MaxCheckShare * 100);

    /// <summary>
    /// The folder the downloaded histories are kept in, next to the settings of the application.
    /// </summary>
    private static readonly string HistoryFolder = Path.Combine("BacktestData", "Cache");

    /// <summary>
    /// The folder RnnPredictor keeps its networks in.
    /// </summary>
    private static readonly string ModelsFolder = Path.Combine(AppContext.BaseDirectory, "RnnPredictorData", "Models");

    /// <summary>
    /// The storage of the downloaded histories. There is one for the whole application, so that
    /// two windows never work on the same folder with stores that do not know of each other.
    /// </summary>
    private static readonly Lazy<HistoryStore> Store = new(() => new HistoryStore(HistoryFolder));

    /// <summary>
    /// The colors of the bots, in the order of the list. "Buy and hold" has the color of the text instead:
    /// it is what the others are measured against.
    /// </summary>
    private static readonly Color[] BotColors =
    [
        Colors.DodgerBlue, Colors.LimeGreen, Colors.Gold, Colors.MediumOrchid, Colors.Cyan, Colors.HotPink,
        Colors.Orange, Colors.Tomato, Colors.SlateBlue, Colors.Khaki, Colors.Turquoise, Colors.Silver,
    ];

    /// <summary>
    /// The identifier of the preset that is the yardstick of the others.
    /// </summary>
    private static readonly string YardstickId = new BuyAndHoldPreset().Id;

    /// <summary>
    /// The exchanges.
    /// </summary>
    private IMultiExchange _client;

    /// <summary>
    /// The preferences the entered values are remembered in.
    /// </summary>
    private BacktestSettings _settings;

    /// <summary>
    /// Cancels the backtest that is running ("null" if none is).
    /// </summary>
    private CancellationTokenSource _cancellation;

    /// <summary>
    /// The report that is shown ("null" if none is).
    /// </summary>
    private BacktestReport _report;

    /// <summary>
    /// The colors of the curves of the report that is shown, one per bot of the report.
    /// </summary>
    private Color[] _reportColors = [];

    /// <summary>
    /// The bots of the report that is shown ("null" if none is).
    /// </summary>
    private IReadOnlyList<BotDefinition> _reportBots;

    /// <summary>
    /// The first day none of the networks in the list has been trained on ("null" without a network).
    /// </summary>
    private DateTime? _unseenDay;

    /// <summary>
    /// Constructor.
    /// </summary>
    public BacktestControl()
    {
        InitializeComponent();

        NumericTextBoxBehavior.Attach(FeeBox, 4);
        NumericTextBoxBehavior.Attach(CheckShareBox, 0);
        EquityPlot.Plot.Axes.DateTimeTicksBottom();
        TuningColumn.Visibility = CheckColumn.Visibility = Visibility.Collapsed;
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
                RefreshUnseenDay();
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
                RefreshUnseenDay();
        }
    }

    private TimeGranularity _selectedGranularity;

    /// <summary>
    /// The size of the candles the bots decide on.
    /// </summary>
    public TimeGranularity SelectedGranularity
    {
        get => _selectedGranularity;
        set
        {
            if (SetField(ref _selectedGranularity, value))
                RefreshUnseenDay();
        }
    }

    /// <summary>
    /// The kinds of bots that can be added.
    /// </summary>
    public IReadOnlyList<string> Presets { get; } = BotCatalog.Presets.Where(x => x.Id != YardstickId)
        .Select(x => x.Name).ToArray();

    /// <summary>
    /// The bots to test.
    /// </summary>
    public ObservableCollection<BotRow> Bots { get; } = new();

    /// <summary>
    /// "True" if another bot can be added to the list.
    /// </summary>
    public bool CanAddBot => Bots.Count < BotCatalog.MaxBots;

    /// <summary>
    /// Tool-tip of the "Add" button.
    /// </summary>
    public string AddBotToolTip => CanAddBot
        ? "Add a bot of the selected kind to the list"
        : $"No more than {BotCatalog.MaxBots} bots can be tested at once";

    /// <summary>
    /// "True" if the list has a network of the selected market, so that there is a first day to test it from.
    /// </summary>
    public bool HasUnseenDay => _unseenDay != null;

    /// <summary>
    /// The text of the button that moves the beginning of the period to where the networks can be tested from.
    /// </summary>
    public string UnseenButtonText => _unseenDay != null ? $"Test from {FormatDate(_unseenDay.Value)}" : string.Empty;

    private string _listHint;

    /// <summary>
    /// Says that the results that are shown are not those of the list of bots, or "null" if they are.
    /// </summary>
    public string ListHint
    {
        get => _listHint;
        private set => SetField(ref _listHint, value);
    }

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
    /// The results of the bots.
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
        CheckShareBox.Text = Math.Clamp(settings.CheckPercent, 0, MaxCheckPercent)
            .ToString(CultureInfo.InvariantCulture);
        PresetBox.SelectedIndex = 0;

        SetBots((settings.Bots is { Count: > 0 } ? settings.Bots : BotCatalog.CreateDefaultDefinitions())
            .Select(x => new BotEntry(x, NoColor)));
    }

    /// <summary>
    /// Cancels the backtest that is running (if any).
    /// </summary>
    public void Cancel() => _cancellation?.Cancel();

    #region Bots

    /// <summary>
    /// Returns the color at the given place of the palette; the color of the text for <see cref="NoColor"/>,
    /// which is that of the yardstick.
    /// </summary>
    private static Color GetColor(int colorIndex) =>
        colorIndex < 0 ? ScottPlotPalette.ForegroundColor : BotColors[colorIndex % BotColors.Length];

    /// <summary>
    /// Replaces the list of bots by the given ones, remembers it and brings what depends on it up to date.
    /// </summary>
    private void SetBots(IEnumerable<BotEntry> entries)
    {
        var list = entries.Where(x => x.Definition != null)
            .Select(x => x with { Definition = x.Definition.Clone() }).ToList();

        // The yardstick is always there, and only once.
        if (list.Count(x => x.Definition.PresetId == YardstickId) != 1)
        {
            list.RemoveAll(x => x.Definition.PresetId == YardstickId);
            list.Insert(0, new BotEntry(BotCatalog.Find(YardstickId).CreateDefinition(), NoColor));
        }

        // What is too much is taken from the end, but never the yardstick.
        while (list.Count > BotCatalog.MaxBots)
            list.RemoveAt(list.FindLastIndex(x => x.Definition.PresetId != YardstickId));

        // A bot keeps its color for as long as it is in the list, so that its dot goes on matching its curve
        // while other bots come and go. A new bot gets the first color that is free; the yardstick has
        // the color of the text.
        var taken = new HashSet<int>();

        for (var i = 0; i < list.Count; i++)
        {
            var isYardstick = list[i].Definition.PresetId == YardstickId;
            var index = isYardstick ? NoColor : list[i].ColorIndex;

            if (!isYardstick && (index < 0 || index >= BotColors.Length || !taken.Add(index)))
            {
                index = Enumerable.Range(0, BotColors.Length).First(x => !taken.Contains(x) &&
                    list.Skip(i + 1).All(y => y.ColorIndex != x));
                taken.Add(index);
            }

            list[i] = list[i] with { ColorIndex = index };
        }

        ScottPlotPalette.LoadColors();
        Bots.Clear();

        foreach (var (definition, colorIndex) in list)
        {
            var preset = BotCatalog.Find(definition);
            var color = GetColor(colorIndex);

            Bots.Add(new BotRow(definition, BotCatalog.Describe(definition),
                new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B)),
                preset != null ? BacktestHelp.ForPreset(preset) : BacktestHelp.UnknownBot,
                preset is { Parameters.Count: > 0 }, definition.PresetId != YardstickId, colorIndex));
        }

        if (_settings != null)
            _settings.Bots = list.Select(x => x.Definition.Clone()).ToList();

        OnPropertyChanged(nameof(CanAddBot));
        OnPropertyChanged(nameof(AddBotToolTip));
        RefreshUnseenDay();
        RefreshListHint();
    }

    /// <summary>
    /// Returns the definitions of the bots of the list, in its order.
    /// </summary>
    private List<BotDefinition> GetDefinitions() => Bots.Select(x => x.Definition).ToList();

    /// <summary>
    /// Returns the bots of the list with their colors, in its order.
    /// </summary>
    private List<BotEntry> GetEntries() => Bots.Select(x => new BotEntry(x.Definition, x.ColorIndex)).ToList();

    /// <summary>
    /// Returns "true" if the two given lists hold the same bots in the same order.
    /// </summary>
    private static bool AreSame(IReadOnlyList<BotDefinition> one, IReadOnlyList<BotDefinition> other) =>
        one.Count == other.Count && one.Zip(other).All(x => x.First.IsSameAs(x.Second));

    /// <summary>
    /// Says, next to the list, whether the results that are shown are those of another list of bots.
    /// </summary>
    private void RefreshListHint() => ListHint = _reportBots != null && !AreSame(GetDefinitions(), _reportBots)
        ? "⚠ The results below are those of another list of bots: press \"Run\" to test this one."
        : null;

    /// <summary>
    /// Returns the networks of RnnPredictor that predict the selected market, the newest first.
    /// </summary>
    private IReadOnlyList<PredictorModelEntry> FindNetworks()
    {
        try
        {
            return SelectedGranularity.IsValid && !string.IsNullOrEmpty(SelectedSymbol)
                ? BacktestRunner.FindModels(ModelsFolder, SelectedExchange.ToString(), SelectedSymbol,
                    SelectedGranularity)
                : [];
        }
        catch (Exception)
        {
            // A folder that can't be read is a folder without networks.
            return [];
        }
    }

    /// <summary>
    /// Returns the first day (UTC) that lies entirely in what the given network has not been trained on.
    /// </summary>
    private static DateTime GetFirstUnseenDay(PredictorModelInfo model)
    {
        var unseen = BacktestRunner.GetFirstUnseenTime(model);
        return unseen == unseen.Date ? unseen : unseen.Date.AddDays(1);
    }

    /// <summary>
    /// Describes the given network in the list of the editor. It begins with what the name of a bot
    /// that follows the network shows of it, so that the two can be matched.
    /// </summary>
    private static string DescribeNetwork(PredictorModelEntry network) =>
        $"{NetworkPreset.GetTag(network.FilePath)} · depth {network.Info.Depth}" +
        (network.Info.HasAuxiliary ? $" · with {network.Info.AuxiliarySymbol}" : string.Empty) +
        $" · unseen from {FormatDate(GetFirstUnseenDay(network.Info))}";

    /// <summary>
    /// Finds the first day all the networks of the list (those of the selected market) can be tested from.
    /// </summary>
    private void RefreshUnseenDay()
    {
        DateTime? day = null;

        if (_client != null)
        {
            var used = Bots.SelectMany(x => BotCatalog.Find(x.Definition)?.Parameters
                    .Where(y => y.Kind == BotParameterKind.Network && y.AppliesTo(x.Definition))
                    .Select(y => x.Definition.GetValue(y.Key)) ?? [])
                .Where(x => !string.IsNullOrEmpty(x)).ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (used.Count > 0)
            {
                var days = FindNetworks().Where(x => used.Contains(Path.GetFileName(x.FilePath)))
                    .Select(x => GetFirstUnseenDay(x.Info)).ToArray();
                day = days.Length > 0 ? days.Max() : null;
            }
        }

        _unseenDay = day;
        OnPropertyChanged(nameof(HasUnseenDay));
        OnPropertyChanged(nameof(UnseenButtonText));
    }

    /// <summary>
    /// Opens the parameters of a bot with the given definition; returns the edited definition,
    /// or "null" if the user has given up.
    /// </summary>
    private BotDefinition Edit(BotDefinition definition)
    {
        var preset = BotCatalog.Find(definition);

        if (preset == null)
            return null;

        var networks = preset.Parameters.Any(x => x.Kind == BotParameterKind.Network)
            ? FindNetworks().Select(x => new BotEditorWindow.NetworkChoice(Path.GetFileName(x.FilePath),
                DescribeNetwork(x))).ToArray()
            : [];

        var editor = new BotEditorWindow(preset, definition, networks) { Owner = Window.GetWindow(this) };
        return editor.ShowDialog() == true ? editor.Definition : null;
    }

    /// <summary>
    /// Returns the bot of the list the given button belongs to.
    /// </summary>
    private static BotRow GetRow(object sender) => (sender as FrameworkElement)?.DataContext as BotRow;

    /// <summary>
    /// "Add" click handler: adds a bot of the selected kind, after its parameters have been entered.
    /// </summary>
    private void AddBot_OnClick(object sender, RoutedEventArgs e)
    {
        var preset = BotCatalog.Presets.FirstOrDefault(x => x.Name == PresetBox.SelectedItem as string);

        if (preset == null || !CanAddBot)
            return;

        var definition = preset.CreateDefinition();

        if (preset.Parameters.Count > 0)
            definition = Edit(definition);

        if (definition != null)
            SetBots(GetEntries().Append(new BotEntry(definition, NoColor)));
    }

    /// <summary>
    /// "Edit" click handler: changes the parameters of a bot.
    /// </summary>
    private void EditBot_OnClick(object sender, RoutedEventArgs e)
    {
        if (GetRow(sender) is not { } row || Edit(row.Definition) is not { } edited)
            return;

        var entries = GetEntries();
        var index = Bots.IndexOf(row);
        entries[index] = entries[index] with { Definition = edited };
        SetBots(entries);
    }

    /// <summary>
    /// "Copy" click handler: adds a bot with the parameters of another one and opens them.
    /// </summary>
    private void CopyBot_OnClick(object sender, RoutedEventArgs e)
    {
        if (GetRow(sender) is not { } row)
            return;

        if (!CanAddBot)
        {
            SetStatus("✖ " + AddBotToolTip + ".", Brushes.Red);
            return;
        }

        if (Edit(row.Definition) is not { } copy)
            return;

        var entries = GetEntries();
        entries.Insert(Bots.IndexOf(row) + 1, new BotEntry(copy, NoColor));
        SetBots(entries);
    }

    /// <summary>
    /// "X" click handler: removes a bot from the list.
    /// </summary>
    private void RemoveBot_OnClick(object sender, RoutedEventArgs e)
    {
        if (GetRow(sender) is not { CanRemove: true } row)
            return;

        var entries = GetEntries();
        entries.RemoveAt(Bots.IndexOf(row));
        SetBots(entries);
    }

    /// <summary>
    /// "Defaults" click handler: back to the bots the list starts with, if the user means it.
    /// </summary>
    private void DefaultBots_OnClick(object sender, RoutedEventArgs e)
    {
        var defaults = BotCatalog.CreateDefaultDefinitions();

        if (AreSame(GetDefinitions(), defaults))
            return;

        const string question = "Replace the list of bots by the five it starts with? " +
                                "The bots you have set up will be gone.";
        var owner = Window.GetWindow(this);
        var answer = owner != null
            ? MessageBox.Show(owner, question, "Backtester", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel)
            : MessageBox.Show(question, "Backtester", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel);

        if (answer == MessageBoxResult.OK)
            SetBots(defaults.Select(x => new BotEntry(x, NoColor)));
    }

    /// <summary>
    /// Click handler of the button that moves the beginning of the period
    /// to the first day the networks of the list can be tested on.
    /// </summary>
    private void StartAtUnseen_OnClick(object sender, RoutedEventArgs e)
    {
        if (_unseenDay != null)
            FromBox.Text = FormatDate(_unseenDay.Value);
    }

    /// <summary>
    /// Visibility change handler: a network may have been trained while the window was hidden.
    /// </summary>
    private void BacktestControl_OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
            RefreshUnseenDay();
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

        if (NumericTextBoxBehavior.Parse(CheckShareBox.Text) is not { } check || check < 0 || check > MaxCheckPercent)
        {
            error = $"Enter the part of the period to check in percent, from 0 to {MaxCheckPercent}.";
            return false;
        }

        _settings.Exchange = SelectedExchange;
        _settings.Symbol = SelectedSymbol;
        _settings.GranularitySeconds = SelectedGranularity.Seconds;
        _settings.From = FormatDate(from);
        _settings.FeePercent = fee;
        _settings.CheckPercent = (int)check;

        request = new BacktestRequest(SelectedExchange.ToString(), SelectedSymbol, SelectedGranularity, from, to,
            new BacktestOptions(FeeRate: (double)(fee / 100), CheckShare: (double)(check / 100)),
            GetDefinitions().Select(x => x.Clone()).ToArray(), ModelsFolder);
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

        // The colors of the curves are those the bots have in the list now, whatever is changed meanwhile.
        ScottPlotPalette.LoadColors();
        var colors = Bots.Select(x => GetColor(x.ColorIndex)).ToArray();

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
            Show(outcome, request, colors);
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
    /// <param name="outcome">The outcome.</param>
    /// <param name="request">The request.</param>
    /// <param name="colors">The colors of the curves of the bots of the request.</param>
    private void Show(BacktestOutcome outcome, BacktestRequest request, Color[] colors)
    {
        _report = outcome.Report;
        _reportColors = colors;
        _reportBots = _report != null ? request.Bots : null;
        Results.Clear();
        // The list may have been changed while the backtest was running.
        RefreshListHint();

        if (_report == null)
        {
            SummaryText = null;
            SetStatus("✖ " + outcome.Problem, Brushes.Red);
            DrawEquity();
            return;
        }

        var months = _report.Months;
        int Count(MarketRegime regime) => months.GetValueOrDefault(regime);
        var isSplit = _report.CheckBegin != null;

        SummaryText = $"{request.Symbol} on {request.Exchange}, {request.Granularity.Name} candles · " +
                      $"{FormatMoment(_report.Begin)} – {FormatMoment(_report.End)} UTC · " +
                      $"{FormatCount(_report.CandleCount)} candles" +
                      (_report.GapCount > 0 ? $" ({FormatCount(_report.GapCount)} without trading)" : string.Empty) +
                      $" · {FormatCount(_report.FullDays)} full days" +
                      (isSplit ? $" · check from {FormatDate(_report.CheckBegin.Value)}" : string.Empty);

        TuningColumn.Visibility = CheckColumn.Visibility = isSplit ? Visibility.Visible : Visibility.Collapsed;
        RisingColumn.Header = $"Rising months ({Count(MarketRegime.Rising)})";
        FlatColumn.Header = $"Flat months ({Count(MarketRegime.Flat)})";
        FallingColumn.Header = $"Falling months ({Count(MarketRegime.Falling)})";

        foreach (var result in _report.Bots)
            Results.Add(CreateRow(result));

        // The bots that were left out are what the user has to know first.
        var leftOut = _report.Bots.Where(x => !x.IsAvailable).ToArray();

        if (leftOut.Length > 0)
            SetStatus("⚠ " + string.Join(" ", leftOut.Select(x => $"{x.Name} was not tested. {x.Problem}")) +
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
    /// Presents the given result of a bot.
    /// </summary>
    private static ResultRow CreateRow(BotResult result)
    {
        if (!result.IsAvailable)
            return new ResultRow("⚠ " + result.Name, NoFigure, NoFigure, NoFigure, NoFigure, NoFigure, NoFigure,
                NoFigure, NoFigure, NoFigure, result.Problem);

        static string Pair(PerformanceFigures figures) => figures != null
            ? $"{FormatPercent(figures.TotalReturn)}  /  {FormatRatio(figures.SharpeRatio)}" : NoFigure;

        return new ResultRow(result.Name, FormatPercent(result.Total.TotalReturn),
            FormatRatio(result.Total.SharpeRatio), Pair(result.Tuning), Pair(result.Check),
            FormatCount(result.Trades), (result.TimeInMarket * 100).ToString("0", CultureInfo.InvariantCulture) + " %",
            Pair(result.Regimes.GetValueOrDefault(MarketRegime.Rising)),
            Pair(result.Regimes.GetValueOrDefault(MarketRegime.Flat)),
            Pair(result.Regimes.GetValueOrDefault(MarketRegime.Falling)), result.MissingHistory > 0
                ? $"{result.Name}\n{result.Rule}\n⚠ The history before the period was " +
                  $"{FormatCount(result.MissingHistory)} candles shorter than the bot needs."
                : $"{result.Name}\n{result.Rule}");
    }

    /// <summary>
    /// Draws the value of the account of each tested bot over time (an empty plot if there is no report).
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

            for (var i = 0; i < _report.Bots.Count; i++)
            {
                var result = _report.Bots[i];

                if (!result.IsAvailable)
                    continue;

                var color = i < _reportColors.Length ? _reportColors[i] : ScottPlotPalette.ForegroundColor;
                var values = new[] { 0.0 }.Concat(result.Equity.Select(x => 100 * (x - 1))).ToArray();
                var line = plot.Add.ScatterLine(times, values, color);
                line.LegendText = result.Name;
                line.LineWidth = color == ScottPlotPalette.ForegroundColor ? 2 : 1.5f;
            }

            if (_report.CheckBegin is { } checkBegin)
            {
                var split = plot.Add.VerticalLine(checkBegin.ToOADate());
                split.Color = ScottPlotPalette.ForegroundColor.WithAlpha(0.7);
                split.LinePattern = LinePattern.Dashed;
                split.LineWidth = 1;
                split.LegendText = "check part begins";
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
