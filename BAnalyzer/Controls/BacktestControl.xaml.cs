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
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using BAnalyzer.Controllers;
using BAnalyzer.DataStructures;
using BAnalyzer.Utils;
using BAnalyzerCore.Backtest;
using BAnalyzerCore.Bots;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.TradeSim;
using ScottPlot;
using static BAnalyzer.Utils.BacktestFormat;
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
public partial class BacktestControl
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
    /// <param name="Color">The color of the bot in the list and of its curve ("null": that of the text).</param>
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
    /// Cancels the backtest or the optimization that is running ("null" if none is).
    /// </summary>
    private CancellationTokenSource _cancellation;

    /// <summary>
    /// The report that is shown ("null" if none is).
    /// </summary>
    private BacktestReport _report;

    /// <summary>
    /// The places in the palette of the colors of the curves of the report that is shown, one per bot of the report.
    /// </summary>
    private int[] _reportColors = [];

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
        ThemeListener.Attach(this, DrawEquity, EquityPlot);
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
    public bool CanAddBot => IsListEditable && Bots.Count < BotCatalog.MaxBots;

    /// <summary>
    /// Tool-tip of the "Add" button.
    /// </summary>
    public string AddBotToolTip => CanAddBot ? "Add a bot of the selected kind to the list"
        : IsListEditable ? $"No more than {BotCatalog.MaxBots} bots can be tested at once"
        : "The list can't be changed while its bots are being optimized";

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

    private bool _isRunning;

    /// <summary>
    /// "True" while a backtest is being made.
    /// </summary>
    private bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (!SetField(ref _isRunning, value))
                return;

            OnPropertyChanged(nameof(RunButtonText));
            OnPropertyChanged(nameof(CanOptimize));
        }
    }

    /// <summary>
    /// The text of the button that starts and cancels a backtest.
    /// </summary>
    public string RunButtonText => IsRunning ? "Cancel" : "Run";

    private bool _isOptimizing;

    /// <summary>
    /// "True" while the parameters of the bots are being searched for.
    /// </summary>
    private bool IsOptimizing
    {
        get => _isOptimizing;
        set
        {
            if (!SetField(ref _isOptimizing, value))
                return;

            OnPropertyChanged(nameof(OptimizeButtonText));
            OnPropertyChanged(nameof(CanRun));
            OnPropertyChanged(nameof(IsListEditable));
            OnPropertyChanged(nameof(CanAddBot));
            OnPropertyChanged(nameof(AddBotToolTip));
        }
    }

    /// <summary>
    /// The text of the button that starts and cancels an optimization.
    /// </summary>
    public string OptimizeButtonText => IsOptimizing ? "Cancel" : "Optimize";

    /// <summary>
    /// "True" if a backtest can be started or cancelled: not while an optimization is running.
    /// </summary>
    public bool CanRun => !IsOptimizing;

    /// <summary>
    /// "True" if an optimization can be started or cancelled: not while a backtest is running.
    /// </summary>
    public bool CanOptimize => !IsRunning;

    /// <summary>
    /// "True" if the list of bots can be changed: not while its bots are being optimized. What is found is
    /// for the bots of the list as it was when the search began.
    /// </summary>
    public bool IsListEditable => !IsOptimizing;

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
    /// Cancels the backtest or the optimization that is running (if any).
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
    /// Returns a brush of the color at the given place of the palette; "null" for that of the text.
    /// </summary>
    private static SolidColorBrush CreateBrush(int colorIndex)
    {
        if (colorIndex < 0)
            return null;

        var color = GetColor(colorIndex);
        return new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B));
    }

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

        Bots.Clear();

        foreach (var (definition, colorIndex) in list)
        {
            var preset = BotCatalog.Find(definition);

            Bots.Add(new BotRow(definition, BotCatalog.Describe(definition), CreateBrush(colorIndex),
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
                var days = BotNetworks.Find(SelectedExchange, SelectedSymbol, SelectedGranularity)
                    .Where(x => used.Contains(Path.GetFileName(x.FilePath)))
                    .Select(x => BotNetworks.GetFirstUnseenDay(x.Info)).ToArray();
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
    private BotDefinition Edit(BotDefinition definition) => BotNetworks.Edit(Window.GetWindow(this), definition,
        SelectedExchange, SelectedSymbol, SelectedGranularity);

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
        if (!IsListEditable || GetRow(sender) is not { } row || Edit(row.Definition) is not { } edited)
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
            StatusLine.Show("✖ " + AddBotToolTip + ".", Brushes.Red);
            return;
        }

        if (Edit(row.Definition) is not { } copy)
            return;

        var entries = GetEntries();
        entries.Insert(Bots.IndexOf(row) + 1, new BotEntry(copy, NoColor));
        SetBots(entries);
    }

    /// <summary>
    /// "▶" click handler: starts a bot with the parameters of the one of the list in the Trade Simulator.
    /// </summary>
    private void StartBot_OnClick(object sender, RoutedEventArgs e)
    {
        if (GetRow(sender) is not { } row)
            return;

        if (SymbolInput.GetProblem(SymbolBox.Text, SelectedSymbol) is { } problem)
        {
            StatusLine.Show("✖ " + problem, Brushes.Red);
            return;
        }

        var fee = NumericTextBoxBehavior.Parse(FeeBox.Text) ?? _settings.FeePercent;
        var window = new StartBotWindow(BotController.Instance, _client, row.Definition, SelectedExchange,
            SelectedSymbol, SelectedGranularity, fee) { Owner = Window.GetWindow(this) };

        if (window.ShowDialog() == true)
            StatusLine.Show($"✔ {window.Bot.Name} is running on {window.Bot.Symbol} with an account of its own: " +
                            "see Tools → Trade Simulator.", Brushes.Green);
    }

    /// <summary>
    /// "X" click handler: removes a bot from the list.
    /// </summary>
    private void RemoveBot_OnClick(object sender, RoutedEventArgs e)
    {
        if (!IsListEditable || GetRow(sender) is not { CanRemove: true } row)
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

        if (!IsListEditable || AreSame(GetDefinitions(), defaults))
            return;

        if (Ask("Replace the list of bots by the five it starts with? The bots you have set up will be gone."))
            SetBots(defaults.Select(x => new BotEntry(x, NoColor)));
    }

    /// <summary>
    /// Asks the user the given question; returns "true" if the answer is "OK".
    /// </summary>
    private bool Ask(string question)
    {
        var owner = Window.GetWindow(this);

        return (owner != null
            ? MessageBox.Show(owner, question, "Backtester", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel)
            : MessageBox.Show(question, "Backtester", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel)) == MessageBoxResult.OK;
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

        if (SymbolInput.GetProblem(SymbolBox.Text, SelectedSymbol) is { } symbolProblem)
        {
            error = symbolProblem;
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
            GetDefinitions().Select(x => x.Clone()).ToArray(), BotNetworks.Folder);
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
            if (!IsOptimizing)
                _cancellation.Cancel();

            return;
        }

        await RunBacktestAsync();
    }

    /// <summary>
    /// Builds the request from what is entered and finds the exchange to ask; says what is wrong and returns
    /// "false" if there is something.
    /// </summary>
    private bool TryPrepare(out BacktestRequest request, out IClientCached client)
    {
        client = null;

        if (!TryCreateRequest(out request, out var error))
        {
            StatusLine.Show("✖ " + error, Brushes.Red);
            return false;
        }

        client = _client[SelectedExchange];

        if (client == null)
            StatusLine.Show($"✖ {SelectedExchange} is not available.", Brushes.Red);

        return client != null;
    }

    /// <summary>
    /// Makes the backtest of the bots of the list and shows it. Nothing else must be running.
    /// </summary>
    private async Task RunBacktestAsync()
    {
        if (!TryPrepare(out var request, out var client))
            return;

        // The colors of the curves are those the bots have in the list now, whatever is changed meanwhile.
        var colors = Bots.Select(x => x.ColorIndex).ToArray();

        var cancellation = _cancellation = new CancellationTokenSource();
        IsRunning = true;
        StatusLine.Show("Starting…");

        try
        {
            var store = Store.Value;
            var token = cancellation.Token;

            // The messages of a backtest that is over must not replace its result.
            var progress = new Progress<string>(x =>
            {
                if (_cancellation == cancellation)
                    StatusLine.Show(x);
            });

            var outcome = await Task.Run(() => BacktestRunner.RunAsync(store, client, request, DateTime.UtcNow,
                progress, token), token);

            _cancellation = null;
            Show(outcome, request, colors);
        }
        catch (OperationCanceledException)
        {
            _cancellation = null;
            StatusLine.Show("Cancelled.");
        }
        finally
        {
            _cancellation = null;
            cancellation.Dispose();
            IsRunning = false;
        }
    }

    /// <summary>
    /// Click handler of the button that starts an optimization, or cancels the one that is running.
    /// </summary>
    private async void Optimize_OnClick(object sender, RoutedEventArgs e)
    {
        if (_cancellation != null)
        {
            if (IsOptimizing)
                _cancellation.Cancel();

            return;
        }

        if (!TryPrepare(out var request, out var client))
            return;

        if (request.Options.CheckShare <= 0 &&
            !Ask("No part of the period is set aside for checking. The result will be fitted to the whole " +
                 "period, and nothing will show what it is worth. Optimize anyway?"))
            return;

        // What is found is for the bots of the list as it is now; it can't be changed until the search is over.
        var entries = GetEntries();
        OptimizationOutcome outcome = null;

        var cancellation = _cancellation = new CancellationTokenSource();
        IsOptimizing = true;
        StatusLine.Show("Starting…");

        try
        {
            var store = Store.Value;
            var token = cancellation.Token;

            // The messages of a search that is over must not replace what comes after it.
            var progress = new Progress<OptimizationProgress>(x =>
            {
                if (_cancellation == cancellation)
                    StatusLine.Show(x.Message);
            });

            outcome = await Task.Run(() => BotOptimizer.RunAsync(store, client, request, DateTime.UtcNow, null,
                progress, token), token);
        }
        catch (OperationCanceledException)
        {
            // A cancelled search changes nothing and shows no result.
            StatusLine.Show("Cancelled.");
        }
        finally
        {
            _cancellation = null;
            cancellation.Dispose();
            IsOptimizing = false;
        }

        if (outcome == null)
            return;

        if (outcome.Bots == null)
        {
            StatusLine.Show("✖ " + outcome.Problem, Brushes.Red);
            return;
        }

        if (ShowOptimization(outcome, request, entries))
            await RunBacktestAsync();
    }

    /// <summary>
    /// Shows what the given optimization of the given request has found and lets the user take it over.
    /// Returns "true" if the list of bots was changed.
    /// </summary>
    /// <param name="outcome">The outcome of the optimization.</param>
    /// <param name="request">The request.</param>
    /// <param name="entries">The bots of the request with their colors.</param>
    private bool ShowOptimization(OptimizationOutcome outcome, BacktestRequest request, List<BotEntry> entries)
    {
        var model = new OptimizationResultModel(outcome, BotCatalog.MaxBots);
        StatusLine.Show(model.FoundCount > 0
            ? $"✔ Optimized: other parameters were found for {model.FoundCount} of {outcome.Bots.Count} bots."
            : "✔ Optimized: no bot does better in the tuning part with other parameters.", Brushes.Green);

        // The Backtester may have been hidden meanwhile; the result is shown all the same.
        var owner = Window.GetWindow(this) is { IsVisible: true } window ? window : Application.Current?.MainWindow;
        new OptimizationResultWindow(model, $"{request.Symbol} on {request.Exchange}, " +
                                            $"{request.Granularity.Name} candles") { Owner = owner }.ShowDialog();

        if (!model.HasChanges)
            return false;

        // A bot that got other parameters keeps its place and its color; an added one gets a color of its own.
        SetBots(model.GetBots().Select(x => new BotEntry(x.Definition,
            x.IsAdded ? NoColor : entries[x.Source].ColorIndex)));
        return true;
    }

    /// <summary>
    /// Shows the given outcome of the given request.
    /// </summary>
    /// <param name="outcome">The outcome.</param>
    /// <param name="request">The request.</param>
    /// <param name="colors">The places in the palette of the colors of the bots of the request.</param>
    private void Show(BacktestOutcome outcome, BacktestRequest request, int[] colors)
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
            StatusLine.Show("✖ " + outcome.Problem, Brushes.Red);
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
            StatusLine.Show("⚠ " + string.Join(" ", leftOut.Select(x => $"{x.Name} was not tested. {x.Problem}")) +
                            (outcome.Warning != null ? " " + outcome.Warning : string.Empty), Brushes.OrangeRed);
        else if (outcome.Warning != null)
            StatusLine.Show("⚠ " + outcome.Warning, Brushes.OrangeRed);
        else
            StatusLine.Show(_report.FullDays < 2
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

                var colorIndex = i < _reportColors.Length ? _reportColors[i] : NoColor;
                var values = new[] { 0.0 }.Concat(result.Equity.Select(x => 100 * (x - 1))).ToArray();
                var line = plot.Add.ScatterLine(times, values, GetColor(colorIndex));
                line.LegendText = result.Name;
                line.LineWidth = colorIndex == NoColor ? 2 : 1.5f;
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

    #endregion
}
