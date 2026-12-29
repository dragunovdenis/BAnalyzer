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
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BAnalyzer.Controllers;
using BAnalyzer.DataStructures;
using BAnalyzer.Utils;
using BAnalyzerCore.Bots;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.TradeSim;

namespace BAnalyzer.Controls;

/// <summary>
/// Interaction logic for BotsControl.xaml: the selector of the simulated account, the list of the bots
/// and what the selected bot has done.
/// </summary>
public partial class BotsControl : INotifyPropertyChanged
{
    /// <summary>
    /// An account in the selector.
    /// </summary>
    /// <param name="Account">The account.</param>
    /// <param name="Label">What the selector shows.</param>
    public sealed record AccountItem(ISimulatedAccount Account, string Label)
    {
        /// <inheritdoc/>
        public override string ToString() => Label;
    }

    /// <summary>
    /// A row of the journal.
    /// </summary>
    public sealed record JournalRow(string Time, string Text, Brush Brush);

    /// <summary>
    /// A bot in the list. The row stays the same while the figures in it change, so that it stays selected.
    /// </summary>
    public sealed class BotRow(RunningBot bot) : INotifyPropertyChanged
    {
        /// <summary>
        /// The bot.
        /// </summary>
        public RunningBot Bot { get; } = bot;

        /// <summary>
        /// The name of the bot.
        /// </summary>
        public string Name => Bot.Name;

        /// <summary>
        /// Where the bot trades.
        /// </summary>
        public string Market => $"{Bot.Symbol}, {Bot.Granularity.Name}, {Bot.Exchange}";

        /// <summary>
        /// Whether the bot trades, with a mark if something keeps it from deciding.
        /// </summary>
        public string State => (Problem != null ? "⚠ " : string.Empty) + Bot.Status;

        /// <summary>
        /// What is wrong at the moment, or "null".
        /// </summary>
        public string Problem => Bot.Problem ??
                                 (Bot.SaveError != null ? $"The bot could not be saved: {Bot.SaveError}" : null);

        /// <summary>
        /// The value of the account.
        /// </summary>
        public string Value => Bot.Value is { } value ? DataFormatter.FormatAmount(value, 2, true) : NoFigure;

        /// <summary>
        /// The return of the bot.
        /// </summary>
        public string Return => FormatPercent(Bot.Return);

        /// <summary>
        /// The return of holding the coin instead.
        /// </summary>
        public string Holding => FormatPercent(Bot.HoldingReturn);

        /// <summary>
        /// The number of trades.
        /// </summary>
        public string Trades => Bot.Simulator.Trades.Count.ToString("N0", CultureInfo.InvariantCulture);

        /// <summary>
        /// The last record of the journal.
        /// </summary>
        public string LastAction => Bot.Journal.Count > 0
            ? $"{FormatTime(Bot.Journal[^1].TimeUtc, "MM-dd HH:mm")}  {Bot.Journal[^1].Text}" : string.Empty;

        /// <inheritdoc/>
        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>
        /// Shows the figures as they are now.
        /// </summary>
        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    /// <summary>
    /// Shown instead of a figure that is not known.
    /// </summary>
    private const string NoFigure = "–";

    /// <summary>
    /// How often the prices the bots are valued at are updated.
    /// </summary>
    private static readonly TimeSpan PricePeriod = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Updates the prices the bots are valued at.
    /// </summary>
    private readonly DispatcherTimer _priceTimer;

    /// <summary>
    /// The runner of the bots.
    /// </summary>
    private BotController _controller;

    /// <summary>
    /// The exchanges.
    /// </summary>
    private IMultiExchange _client;

    /// <summary>
    /// The preferences of the Trade Simulator.
    /// </summary>
    private TradeSimSettings _settings;

    /// <summary>
    /// The runner whose bots are shown.
    /// </summary>
    private BotRunner _runner;

    /// <summary>
    /// "True" while the prices are being updated.
    /// </summary>
    private bool _isUpdatingPrices;

    /// <summary>
    /// The last record of the journal that is shown, which tells whether it has to be shown anew.
    /// </summary>
    private BotJournalEntry _shownEntry;

    /// <summary>
    /// Constructor.
    /// </summary>
    public BotsControl()
    {
        InitializeComponent();

        _priceTimer = new DispatcherTimer { Interval = PricePeriod };
        _priceTimer.Tick += (_, _) => _ = UpdatePricesAsync();
    }

    /// <summary>
    /// Raised after another account has been selected.
    /// </summary>
    public event EventHandler<ISimulatedAccount> AccountSelected;

    #region Bindable properties

    /// <summary>
    /// The accounts to choose from: that of the user and those of the bots.
    /// </summary>
    public ObservableCollection<AccountItem> Accounts { get; } = new();

    /// <summary>
    /// The bots.
    /// </summary>
    public ObservableCollection<BotRow> Bots { get; } = new();

    /// <summary>
    /// The journal of the selected bot, the newest first.
    /// </summary>
    public ObservableCollection<JournalRow> Journal { get; } = new();

    private AccountItem _selectedAccount;

    /// <summary>
    /// The account that is shown.
    /// </summary>
    public AccountItem SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            // The selector reports "null" while its list changes; an account is always shown.
            if (value == null || !SetField(ref _selectedAccount, value))
                return;

            OnPropertyChanged(nameof(SelectedBot));
            OnPropertyChanged(nameof(IsBotSelected));
            _shownEntry = null;
            Journal.Clear();
            SetBotStatus(null, null);
            RefreshSelectedBot();
            AccountSelected?.Invoke(this, value.Account);
        }
    }

    /// <summary>
    /// The bot whose account is shown, or "null" if it is the account of the user.
    /// </summary>
    public BotRow SelectedBot
    {
        get => Bots.FirstOrDefault(x => x.Bot == Bot);
        set
        {
            if (value != null)
                SelectedAccount = Accounts.FirstOrDefault(x => x.Account.Bot == value.Bot);
        }
    }

    /// <summary>
    /// "True" if the account of a bot is shown.
    /// </summary>
    public bool IsBotSelected => Bot != null;

    /// <summary>
    /// "True" if there are bots.
    /// </summary>
    public bool HasBots => Bots.Count > 0;

    /// <summary>
    /// "True" if this instance of the application runs the bots.
    /// </summary>
    public bool CanRunBots => _runner != null;

    /// <summary>
    /// Tool-tip of the button that starts a bot.
    /// </summary>
    public string StartToolTip => CanRunBots
        ? "Let a bot trade by its rule, with pretend money in an account of its own" : _controller?.Problem;

    private string _notice;

    /// <summary>
    /// What is wrong with the bots as a whole, or "null".
    /// </summary>
    public string Notice
    {
        get => _notice;
        private set
        {
            if (SetField(ref _notice, value))
                OnPropertyChanged(nameof(HasNotice));
        }
    }

    /// <summary>
    /// "True" if there is a <see cref="Notice"/>.
    /// </summary>
    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    private string _description;

    /// <summary>
    /// What the selected bot is and what it is waiting for.
    /// </summary>
    public string Description
    {
        get => _description;
        private set => SetField(ref _description, value);
    }

    private string _botStatusText;

    /// <summary>
    /// The outcome of the last command, or what keeps the selected bot from deciding.
    /// </summary>
    public string BotStatusText
    {
        get => _botStatusText;
        private set => SetField(ref _botStatusText, value);
    }

    private Brush _botStatusBrush;

    /// <summary>
    /// Color of <see cref="BotStatusText"/>.
    /// </summary>
    public Brush BotStatusBrush
    {
        get => _botStatusBrush;
        private set => SetField(ref _botStatusBrush, value);
    }

    /// <summary>
    /// "True" if the selected bot can be paused.
    /// </summary>
    public bool CanPause => Bot?.Status == BotRunStatus.Running;

    /// <summary>
    /// "True" if the selected bot can be resumed.
    /// </summary>
    public bool CanResume => Bot?.Status == BotRunStatus.Paused;

    /// <summary>
    /// "True" if the selected bot can be stopped.
    /// </summary>
    public bool CanStop => Bot != null && Bot.Status != BotRunStatus.Stopped;

    #endregion

    /// <summary>
    /// The selected bot, or "null".
    /// </summary>
    private RunningBot Bot => SelectedAccount?.Account.Bot;

    /// <summary>
    /// Binds the control to the accounts; must be called once, before the control is activated.
    /// </summary>
    /// <param name="own">The account of the user.</param>
    /// <param name="controller">The runner of the bots.</param>
    /// <param name="client">The exchanges.</param>
    /// <param name="settings">The preferences of the Trade Simulator.</param>
    public void Initialize(ISimulatedAccount own, BotController controller, IMultiExchange client,
        TradeSimSettings settings)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        Accounts.Add(new AccountItem(own ?? throw new ArgumentNullException(nameof(own)), "My account"));
        SelectedAccount = Accounts[0];
        controller.RunnerChanged += Controller_RunnerChanged;
        TakeRunner();
    }

    /// <summary>
    /// Starts updating the prices the bots are valued at.
    /// </summary>
    public void Activate()
    {
        TakeRunner();
        _ = UpdatePricesAsync();
        _priceTimer.Start();
    }

    /// <summary>
    /// Stops updating the prices.
    /// </summary>
    public void Deactivate() => _priceTimer.Stop();

    /// <summary>
    /// Forgets the bots; must be called when the control is not going to be shown again.
    /// </summary>
    public void Release()
    {
        Deactivate();
        _controller.RunnerChanged -= Controller_RunnerChanged;

        if (_runner != null)
            _runner.ListChanged -= Runner_ListChanged;

        foreach (var row in Bots)
            row.Bot.Changed -= Bot_Changed;

        foreach (var account in Accounts)
            (account.Account as BotAccount)?.Dispose();
    }

    #region List

    /// <summary>
    /// Handles the appearance of the runner.
    /// </summary>
    private void Controller_RunnerChanged(object sender, EventArgs e) => TakeRunner();

    /// <summary>
    /// Shows the bots of the runner, or why there is none.
    /// </summary>
    private void TakeRunner()
    {
        if (_runner == null && _controller.Runner is { } runner)
        {
            _runner = runner;
            _runner.ListChanged += Runner_ListChanged;
            RefreshList();
        }

        Notice = _runner == null ? "⚠ " + _controller.Problem :
            _runner.LoadProblems.Count > 0 ? "⚠ " + string.Join(Environment.NewLine, _runner.LoadProblems) : null;
        OnPropertyChanged(nameof(CanRunBots));
        OnPropertyChanged(nameof(StartToolTip));
    }

    /// <summary>
    /// Handles a new or a removed bot.
    /// </summary>
    private void Runner_ListChanged(object sender, EventArgs e) => RefreshList();

    /// <summary>
    /// Brings the list and the selector in line with the bots of the runner.
    /// </summary>
    private void RefreshList()
    {
        var bots = _runner.Bots;

        // The account that is shown must not disappear from under the selector.
        if (Bot != null && !bots.Contains(Bot))
            SelectedAccount = Accounts[0];

        foreach (var row in Bots.Where(x => !bots.Contains(x.Bot)).ToArray())
        {
            row.Bot.Changed -= Bot_Changed;
            Bots.Remove(row);
            var item = Accounts.First(x => x.Account.Bot == row.Bot);
            Accounts.Remove(item);
            (item.Account as BotAccount)?.Dispose();
        }

        foreach (var bot in bots.Where(x => Bots.All(y => y.Bot != x)).ToArray())
        {
            bot.Changed += Bot_Changed;
            Bots.Add(new BotRow(bot));
            // The time tells two bots of the same kind on the same coin apart.
            Accounts.Add(new AccountItem(new BotAccount(bot),
                $"{bot.Name} · {bot.Symbol} · {FormatTime(bot.CreatedUtc, "MM-dd HH:mm")}"));
        }

        OnPropertyChanged(nameof(HasBots));
    }

    /// <summary>
    /// Handles a change of a bot.
    /// </summary>
    private void Bot_Changed(object sender, EventArgs e)
    {
        Bots.FirstOrDefault(x => x.Bot == sender)?.Refresh();

        if (sender == Bot)
            RefreshSelectedBot();
    }

    /// <summary>
    /// Updates the prices the bots are valued at.
    /// </summary>
    private async Task UpdatePricesAsync()
    {
        if (_runner == null || _isUpdatingPrices)
            return;

        _isUpdatingPrices = true;

        try
        {
            await _runner.RefreshPricesAsync();
        }
        finally
        {
            _isUpdatingPrices = false;
        }
    }

    #endregion

    #region Selected bot

    /// <summary>
    /// Shows the selected bot as it is now.
    /// </summary>
    private void RefreshSelectedBot()
    {
        OnPropertyChanged(nameof(CanPause));
        OnPropertyChanged(nameof(CanResume));
        OnPropertyChanged(nameof(CanStop));

        if (Bot is not { } bot)
            return;

        Description = $"{bot.Symbol} on {bot.Exchange}, {bot.Granularity.Name} candles · started " +
                      $"{FormatTime(bot.CreatedUtc)} with {DataFormatter.FormatAmount(bot.Capital, 8, true)} " +
                      $"{TradeSimulator.QuoteAsset} · {DescribeWait(bot)}";

        if (SelectedBot?.Problem is { } problem)
            SetBotStatus("⚠ " + problem, Brushes.OrangeRed);
        else if (BotStatusText?.StartsWith('⚠') == true)
            SetBotStatus(null, null);

        var last = bot.Journal.LastOrDefault();

        if (last == _shownEntry)
            return;

        _shownEntry = last;
        Journal.Clear();

        foreach (var entry in bot.Journal.Reverse())
            Journal.Add(new JournalRow(FormatTime(entry.TimeUtc, "yyyy-MM-dd HH:mm:ss"), entry.Text, entry.Kind switch
            {
                BotJournalKind.Bought => Brushes.Green,
                BotJournalKind.Sold => Brushes.Red,
                BotJournalKind.Refused or BotJournalKind.Gap => Brushes.OrangeRed,
                _ => DefaultBrush,
            }));
    }

    /// <summary>
    /// Describes what the given bot is waiting for.
    /// </summary>
    private static string DescribeWait(RunningBot bot)
    {
        if (bot.Status != BotRunStatus.Running)
            return bot.Status == BotRunStatus.Paused ? "paused" : "stopped";

        if (bot.TradesAtLevel != false)
            return bot.TradesAtLevel == true ? "looks at the price every few seconds" : "getting ready";

        var next = FormatTime(bot.LastCandleUtc + 2 * bot.Granularity.Span);
        return bot.HasDecided ? $"decides next after {next}" : $"makes its first decision after {next}";
    }

    /// <summary>
    /// "Start a bot" click handler.
    /// </summary>
    private void Start_OnClick(object sender, RoutedEventArgs e)
    {
        var granularity = _client.Granularities.FirstOrDefault(x => x.Seconds == 3600);
        var window = new StartBotWindow(_controller, _client, null, _settings.Exchange, _settings.Symbol, granularity,
            0.1m) { Owner = Window.GetWindow(this) };

        if (window.ShowDialog() == true)
            SelectedBot = Bots.FirstOrDefault(x => x.Bot == window.Bot);
    }

    /// <summary>
    /// "Pause" click handler.
    /// </summary>
    private void Pause_OnClick(object sender, RoutedEventArgs e)
    {
        if (CanPause)
            _runner.Pause(Bot);
    }

    /// <summary>
    /// "Resume" click handler.
    /// </summary>
    private void Resume_OnClick(object sender, RoutedEventArgs e)
    {
        if (CanResume)
            ShowOutcome(Bot, _runner.Resume(Bot));
    }

    /// <summary>
    /// "Stop" click handler.
    /// </summary>
    private async void Stop_OnClick(object sender, RoutedEventArgs e)
    {
        if (!CanStop)
            return;

        var bot = Bot;
        bool? sell;

        // The bot goes on while the question is open: what was asked must still be what there is to decide.
        do
        {
            var coins = bot.Simulator.GetBalance(bot.Asset);
            sell = AskHowToStop(bot, coins);

            if (sell == null || !_runner.Bots.Contains(bot))
                return;

            if (bot.Simulator.GetBalance(bot.Asset) > 0 == coins > 0)
                break;
        } while (true);

        ShowOutcome(bot, await _runner.StopAsync(bot, sell.Value));
    }

    /// <summary>
    /// Asks whether to stop the given bot and to sell the given coins it holds. Returns whether to sell them,
    /// or "null" if the bot is not to be stopped.
    /// </summary>
    private bool? AskHowToStop(RunningBot bot, decimal coins)
    {
        var question = $"Stop {bot.Name} for good? It can't be resumed; its account and its journal stay.";

        if (coins == 0)
            return MessageBox.Show(Window.GetWindow(this), question, "Trade Sim", MessageBoxButton.OKCancel,
                MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK ? false : null;

        return MessageBox.Show(Window.GetWindow(this), question + Environment.NewLine + Environment.NewLine +
                $"The bot holds {DataFormatter.FormatAmount(coins, 8, true)} {bot.Asset}. Sell them now?" +
                Environment.NewLine + "Yes: sell them at the current price, so that the result of the bot is final." +
                Environment.NewLine + "No: keep them; the value of the account goes on following the price.",
                "Trade Sim", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) switch
            {
                MessageBoxResult.Yes => true,
                MessageBoxResult.No => false,
                _ => null,
            };
    }

    /// <summary>
    /// "Delete" click handler.
    /// </summary>
    private void Delete_OnClick(object sender, RoutedEventArgs e)
    {
        if (Bot is not { } bot)
            return;

        var answer = MessageBox.Show(Window.GetWindow(this),
            $"Delete {bot.Name} on {bot.Symbol}? Its account, its trades and its journal will be gone. " +
            "This cannot be undone.", "Trade Sim", MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer == MessageBoxResult.Yes && _runner.Bots.Contains(bot))
            ShowOutcome(bot, _runner.Delete(bot));
    }

    /// <summary>
    /// Says why a command could not be carried out ("null" if it was), if the bot is still the selected one.
    /// </summary>
    private void ShowOutcome(RunningBot bot, string problem)
    {
        if (bot == Bot)
            SetBotStatus(problem != null ? "✖ " + problem : null, Brushes.Red);
    }

    /// <summary>
    /// Shows the given message about the selected bot ("null" brush means the default color).
    /// </summary>
    private void SetBotStatus(string text, Brush brush)
    {
        BotStatusText = text;
        BotStatusBrush = brush ?? DefaultBrush;
    }

    #endregion

    #region Formatting

    /// <summary>
    /// The default text color.
    /// </summary>
    private Brush DefaultBrush => TryFindResource("ForegroundColor") as Brush ?? Brushes.Gray;

    /// <summary>
    /// Formats the given time (UTC) as local time.
    /// </summary>
    private static string FormatTime(DateTime timeUtc, string format = "yyyy-MM-dd HH:mm") =>
        timeUtc.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats the given fraction as percent with its sign; a missing one gives a dash.
    /// </summary>
    private static string FormatPercent(decimal? fraction) => fraction is { } value
        ? (value * 100).ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + " %" : NoFigure;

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
