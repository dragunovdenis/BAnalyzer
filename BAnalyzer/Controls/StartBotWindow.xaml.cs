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
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BAnalyzer.Controllers;
using BAnalyzer.DataStructures;
using BAnalyzer.Utils;
using BAnalyzerCore.Backtest;
using BAnalyzerCore.Bots;
using BAnalyzerCore.DataStructures;

namespace BAnalyzer.Controls;

/// <summary>
/// Interaction logic for StartBotWindow.xaml: asks for the market, the kind and the money of a bot
/// and starts it in the Trade Simulator.
/// </summary>
public partial class StartBotWindow : INotifyPropertyChanged
{
    /// <summary>
    /// The capital that is suggested.
    /// </summary>
    private const string DefaultCapital = "1000";

    /// <summary>
    /// The smallest candles offered, as in the Backtester.
    /// </summary>
    private const int MinGranularitySeconds = 15 * 60;

    /// <summary>
    /// The runner of the bots.
    /// </summary>
    private readonly BotController _controller;

    /// <summary>
    /// What the bot is going to be.
    /// </summary>
    private BotDefinition _definition;

    /// <summary>
    /// The bot that was started, or "null".
    /// </summary>
    public RunningBot Bot { get; private set; }

    /// <summary>
    /// What is going to happen.
    /// </summary>
    public string Introduction => "The bot trades by its rule with pretend money, in an account of its own, " +
                                  "while BAnalyzer is running.";

    /// <summary>
    /// What the bot does differently from its backtest.
    /// </summary>
    public string Differences => "It will not do exactly what its backtest did: it trades at the price a moment " +
                                 "after a candle has closed or a level was reached, and it stands still while " +
                                 "BAnalyzer is closed. What it misses is not made up for.";

    /// <summary>
    /// The name of the bot with the chosen parameters.
    /// </summary>
    public string BotName => BotCatalog.Describe(_definition);

    /// <summary>
    /// The explanation of the kind of bot.
    /// </summary>
    public HelpTopic PresetHelp => BotCatalog.Find(_definition) is { } preset
        ? BacktestHelp.ForPreset(preset) : BacktestHelp.UnknownBot;

    /// <summary>
    /// "True" if the kind of bot has parameters.
    /// </summary>
    public bool HasParameters => BotCatalog.Find(_definition) is { Parameters.Count: > 0 };

    /// <summary>
    /// "True" while the bot is not being started.
    /// </summary>
    public bool IsIdle { get; private set; } = true;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="controller">The runner of the bots.</param>
    /// <param name="client">The exchanges.</param>
    /// <param name="definition">What the bot is to be, or "null" to start with a simple one.</param>
    /// <param name="exchange">The exchange that is suggested.</param>
    /// <param name="symbol">The symbol that is suggested.</param>
    /// <param name="granularity">The size of the candles that is suggested.</param>
    /// <param name="feePercent">The fee that is suggested, in percent.</param>
    public StartBotWindow(BotController controller, IMultiExchange client, BotDefinition definition,
        ExchangeId exchange, string symbol, TimeGranularity granularity, decimal feePercent)
    {
        ArgumentNullException.ThrowIfNull(client);
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _definition = definition?.Clone() ?? new MovingAveragePreset().CreateDefinition();

        InitializeComponent();

        NumericTextBoxBehavior.Attach(CapitalBox, 8);
        NumericTextBoxBehavior.Attach(FeeBox, 4);
        CapitalBox.Text = DefaultCapital;
        FeeBox.Text = DataFormatter.FormatAmount(feePercent, 4);

        ExchangeBox.ItemsSource = client.Exchanges;
        ExchangeBox.SelectedItem = client.Exchanges.Contains(exchange) ? exchange : client.Exchanges.FirstOrDefault();
        SymbolBox.ItemsSource = client.Symbols;
        SymbolBox.SelectedItem = client.Symbols.Contains(symbol) ? symbol : client.Symbols.FirstOrDefault();

        var granularities = client.Granularities
            .Where(x => BacktestRunner.IsSupported(x) && x.Seconds >= MinGranularitySeconds).ToArray();
        GranularityBox.ItemsSource = granularities;
        GranularityBox.SelectedItem = granularities.Contains(granularity) ? granularity : granularities.LastOrDefault();

        PresetBox.ItemsSource = BotCatalog.Presets.Select(x => x.Name).ToArray();
        PresetBox.SelectedItem = BotCatalog.Find(_definition)?.Name;
    }

    /// <summary>
    /// Shows the bot as it is now.
    /// </summary>
    private void RefreshBot()
    {
        OnPropertyChanged(nameof(BotName));
        OnPropertyChanged(nameof(PresetHelp));
        OnPropertyChanged(nameof(HasParameters));
    }

    /// <summary>
    /// Handles the selection of another kind of bot, which begins with its default parameters.
    /// </summary>
    private void PresetBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var preset = BotCatalog.Presets.FirstOrDefault(x => x.Name == PresetBox.SelectedItem as string);

        if (preset != null && preset.Id != _definition.PresetId)
            _definition = preset.CreateDefinition();

        RefreshBot();
    }

    /// <summary>
    /// "Parameters" click handler.
    /// </summary>
    private void Parameters_OnClick(object sender, RoutedEventArgs e)
    {
        if (BotNetworks.Edit(this, _definition, (ExchangeId)ExchangeBox.SelectedItem, SymbolBox.SelectedItem as string,
                (TimeGranularity)GranularityBox.SelectedItem) is not { } edited)
            return;

        _definition = edited;
        ShowProblem(null);
        RefreshBot();
    }

    /// <summary>
    /// "Start" click handler.
    /// </summary>
    private async void Start_OnClick(object sender, RoutedEventArgs e)
    {
        if (!TryCreateRequest(out var request, out var problem))
        {
            ShowProblem(problem);
            return;
        }

        SetIdle(false);
        ShowProblem(null);

        try
        {
            (Bot, problem) = await _controller.Runner.StartAsync(request);
        }
        finally
        {
            SetIdle(true);
        }

        if (Bot == null)
            ShowProblem(problem);
        else
            DialogResult = true;
    }

    /// <summary>
    /// Builds the request from what is entered; returns "false" and the reason if something is missing.
    /// </summary>
    private bool TryCreateRequest(out BotStartRequest request, out string problem)
    {
        request = null;
        problem = null;
        // A text that matches no symbol leaves the symbol selected before, which is not what the box shows.
        var typed = SymbolBox.Text?.Trim();

        if (_controller.Runner == null)
            problem = _controller.Problem;
        else if (SymbolBox.SelectedItem is not string symbol ||
                 !string.Equals(typed, symbol, StringComparison.OrdinalIgnoreCase))
            problem = $"\"{typed}\" is not in the list of symbols: select one of them.";
        else if (NumericTextBoxBehavior.Parse(CapitalBox.Text) is not { } capital)
            problem = "Enter the capital in USDT.";
        else if (NumericTextBoxBehavior.Parse(FeeBox.Text) is not { } fee)
            problem = "Enter the fee in percent, e.g. 0.1.";
        else
        {
            request = new BotStartRequest(_definition, ExchangeBox.SelectedItem?.ToString(), symbol,
                (TimeGranularity)GranularityBox.SelectedItem, capital, fee / 100);
            problem = _controller.Runner.GetProblem(request);
        }

        return problem == null;
    }

    /// <summary>
    /// Shows what is wrong ("null" if nothing is).
    /// </summary>
    private void ShowProblem(string problem)
    {
        ProblemText.Text = "✖ " + problem;
        ProblemText.Visibility = problem != null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Enables or disables the inputs.
    /// </summary>
    private void SetIdle(bool isIdle)
    {
        IsIdle = isIdle;
        OnPropertyChanged(nameof(IsIdle));
    }

    /// <summary>
    /// The window can't be closed while the bot is being started: the outcome would not be seen.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel |= !IsIdle;
        base.OnClosing(e);
    }

    /// <summary>
    /// Moves the window.
    /// </summary>
    private void Header_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Raises the "property changed" event.
    /// </summary>
    private void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
